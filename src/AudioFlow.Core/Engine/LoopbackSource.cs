using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Engine;

public enum SourceStatus { Starting, Running, DeviceLost, Faulted, Stopped }

/// <summary>
/// Captures the mix of a render endpoint via WASAPI loopback into a <see cref="SourceRingBuffer"/>.
/// A silent keep-alive render stream is played into the same endpoint so loopback packets keep flowing
/// during silence (loopback otherwise delivers nothing while no app plays), giving a continuous timeline.
/// </summary>
public sealed class LoopbackSource : IDisposable
{
    private readonly IMMDevice _device;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private volatile bool _stop;
    private Exception? _startError;

    public string DeviceId { get; }
    public string DeviceName { get; }
    public AudioFormat Format { get; private set; } = AudioFormat.Float32(48000, 2);
    public SourceRingBuffer Ring { get; private set; } = null!;
    public volatile SourceStatus Status = SourceStatus.Starting;
    public string Message { get; private set; } = "";
    public bool EventDriven { get; private set; }

    // Stats (written by capture thread).
    private float _peak;
    public float Peak => Volatile.Read(ref _peak);
    public long FramesCaptured;
    public long Discontinuities;
    public long SilentPackets;

    internal LoopbackSource(IMMDevice device, string id, string name)
    {
        _device = device;
        DeviceId = id;
        DeviceName = name;
        _thread = new Thread(Run) { IsBackground = true, Name = "AudioFlow capture", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>Starts the capture thread and waits until the stream is running (or fails).</summary>
    public void Start(TimeSpan timeout)
    {
        _thread.Start();
        if (!_ready.Wait(timeout)) throw new TimeoutException("Loopback capture did not start in time");
        if (_startError != null) throw _startError;
    }

    private void Run()
    {
        IAudioClient? cap = null, keep = null;
        IAudioCaptureClient? capClient = null;
        IAudioRenderClient? keepClient = null;
        IntPtr fmtPtr = IntPtr.Zero;
        AutoResetEventHandle? evt = null;
        using var mmcss = new MmcssScope("Pro Audio");
        try
        {
            cap = AudioClientFactory.Activate(_device);
            (var fmt, fmtPtr) = AudioClientFactory.GetMixFormat(cap);
            if (!(fmt.SampleType == SampleType.Float && fmt.BitsPerSample == 32) && !(fmt.SampleType == SampleType.Pcm && fmt.BitsPerSample is 16 or 24 or 32))
                throw new NotSupportedException("Unsupported source mix format " + fmt);
            Format = fmt;
            Ring = new SourceRingBuffer(fmt.SampleRate, fmt.Channels);

            long bufferHns = 200 * AudioClientFactory.HnsPerMs;
            evt = new AutoResetEventHandle();
            int hr = cap.Initialize(AudClnt.ShareModeShared, AudClnt.StreamFlagsLoopback | AudClnt.StreamFlagsEventCallback, bufferHns, 0, fmtPtr, IntPtr.Zero);
            if (hr >= 0 && cap.SetEventHandle(evt.Handle) >= 0) EventDriven = true;
            else
            {
                // Older behaviour: event-driven loopback unsupported → re-create and poll.
                Com.Release(cap);
                cap = AudioClientFactory.Activate(_device);
                Hr.Check(cap.Initialize(AudClnt.ShareModeShared, AudClnt.StreamFlagsLoopback, bufferHns, 0, fmtPtr, IntPtr.Zero), "Initialize loopback");
                EventDriven = false;
            }
            capClient = AudioClientFactory.GetService<IAudioCaptureClient>(cap, Iids.IAudioCaptureClient);

            // Silent keep-alive stream on the same endpoint.
            keep = AudioClientFactory.Activate(_device);
            Hr.Check(keep.Initialize(AudClnt.ShareModeShared, AudClnt.StreamFlagsNoPersist, bufferHns, 0, fmtPtr, IntPtr.Zero), "Initialize keep-alive");
            Hr.Check(keep.GetBufferSize(out uint keepFrames), "GetBufferSize keep-alive");
            keepClient = AudioClientFactory.GetService<IAudioRenderClient>(keep, Iids.IAudioRenderClient);
            Hr.Check(keepClient.GetBuffer(keepFrames, out _), "keep-alive prefill");
            Hr.Check(keepClient.ReleaseBuffer(keepFrames, AudClnt.BufferFlagsSilent), "keep-alive prefill release");

            Hr.Check(keep.Start(), "keep-alive Start");
            Hr.Check(cap.Start(), "loopback Start");
            Status = SourceStatus.Running;
            Message = $"Capturing {DeviceName} ({fmt}, {(EventDriven ? "event" : "polled")})";
            Log.Info(Message);
            _ready.Set();

            var scratch = new float[Format.SampleRate * Format.Channels]; // 1 s, more than any packet
            var lastKeepAlive = Stopwatch.StartNew();
            while (!_stop)
            {
                if (EventDriven) evt.Wait(10); else Thread.Sleep(5);

                // Keep-alive top-up (cheap; at most once every ~20 ms).
                if (lastKeepAlive.ElapsedMilliseconds >= 20)
                {
                    lastKeepAlive.Restart();
                    Hr.Check(keep.GetCurrentPadding(out uint pad), "keep-alive padding");
                    uint free = keepFrames - pad;
                    if (free > 0 && keepClient.GetBuffer(free, out _) >= 0)
                        keepClient.ReleaseBuffer(free, AudClnt.BufferFlagsSilent);
                }

                // Drain every available loopback packet.
                while (true)
                {
                    Hr.Check(capClient.GetNextPacketSize(out uint next), "GetNextPacketSize");
                    if (next == 0) break;
                    Hr.Check(capClient.GetBuffer(out var data, out uint frames, out uint flags, out _, out _), "capture GetBuffer");
                    try
                    {
                        int n = (int)frames * Format.Channels;
                        if (n > scratch.Length) scratch = new float[n];
                        var span = scratch.AsSpan(0, n);
                        if ((flags & AudClnt.BufferFlagsSilent) != 0) { span.Clear(); SilentPackets++; }
                        else SampleConverter.ToFloat(data, Format, (int)frames, span);
                        if ((flags & AudClnt.BufferFlagsDataDiscontinuity) != 0 && FramesCaptured > 0)
                        {
                            Discontinuities++;
                            if (Discontinuities <= 5 || Discontinuities % 100 == 0) Log.Debug($"Loopback discontinuity #{Discontinuities}");
                        }
                        float pk = 0;
                        for (int i = 0; i < span.Length; i++) { float a = Math.Abs(span[i]); if (a > pk) pk = a; }
                        Volatile.Write(ref _peak, Math.Max(pk, Peak * 0.85f));
                        Ring.Write(span);
                        FramesCaptured += frames;
                    }
                    finally { capClient.ReleaseBuffer(frames); }
                }
            }
            Status = SourceStatus.Stopped;
        }
        catch (Exception ex)
        {
            bool lost = ex is AudioException ae && ae.IsDeviceInvalidated;
            Status = lost ? SourceStatus.DeviceLost : SourceStatus.Faulted;
            Message = lost ? $"{DeviceName} was disconnected" : ex.Message;
            if (lost) Log.Warn("Source lost: " + DeviceName); else Log.Error("Source capture failed on " + DeviceName, ex);
            if (!_ready.IsSet) { _startError = ex; _ready.Set(); }
        }
        finally
        {
            try { cap?.Stop(); } catch { }
            try { keep?.Stop(); } catch { }
            Com.Release(capClient); Com.Release(keepClient); Com.Release(cap); Com.Release(keep);
            if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
            evt?.Dispose();
        }
    }

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive && Thread.CurrentThread != _thread) _thread.Join(2000);
        Com.Release(_device);
        _ready.Dispose();
    }
}
