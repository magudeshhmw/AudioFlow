using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Engine;

public enum StreamStatus { Starting, Playing, DeviceLost, Stalled, Faulted, Stopped }

/// <summary>
/// One WASAPI shared-mode, event-driven render stream fed from the shared source ring through its own
/// <see cref="ResamplingReader"/>. Runs on a dedicated MMCSS thread. Parameters are read lock-free from
/// <see cref="OutputControl"/> once per block, so UI changes apply within one device period (~10 ms).
/// </summary>
public sealed class OutputStream : IDisposable
{
    private readonly IMMDevice _device;
    private readonly SourceRingBuffer _ring;
    private readonly uint _srcMask;
    private readonly OutputControl _control;
    private readonly EngineParameters _params;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private volatile bool _stop;
    private Exception? _startError;

    public string DeviceId { get; }
    public string DeviceName { get; }
    public volatile StreamStatus Status = StreamStatus.Starting;
    public string Message { get; private set; } = "";
    public AudioFormat? Format { get; private set; }
    public bool WindowsConvertsFormat { get; private set; }
    public double StreamLatencyMs { get; private set; }
    public double BufferMs { get; private set; }
    public DateTime StartedUtc { get; private set; }

    // Live stats (single writer: render thread).
    public ResamplingReader? Reader { get; private set; }
    public long FramesWritten;
    public long Stalls;

    internal OutputStream(IMMDevice device, string id, string name, SourceRingBuffer ring, uint srcMask, OutputControl control, EngineParameters p)
    {
        _device = device;
        DeviceId = id;
        DeviceName = name;
        _ring = ring;
        _srcMask = srcMask;
        _control = control;
        _params = p;
        _thread = new Thread(Run) { IsBackground = true, Name = "AudioFlow out: " + name, Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    public void Start(TimeSpan timeout)
    {
        _thread.Start();
        if (!_ready.Wait(timeout)) throw new TimeoutException($"{DeviceName} did not start in time");
        if (_startError != null) throw _startError;
    }

    private void Run()
    {
        IAudioClient? client = null;
        IAudioRenderClient? render = null;
        IntPtr fmtPtr = IntPtr.Zero;
        bool ownsCustomFormat = false;
        AutoResetEventHandle? evt = null;
        using var mmcss = new MmcssScope("Pro Audio");
        try
        {
            client = AudioClientFactory.Activate(_device);
            (var fmt, fmtPtr) = AudioClientFactory.GetMixFormat(client);
            uint flags = AudClnt.StreamFlagsEventCallback | AudClnt.StreamFlagsNoPersist;
            if (!fmt.IsSupportedByWriter)
            {
                // Unusual mix format: ask Windows to convert from float32 for us.
                Marshal.FreeCoTaskMem(fmtPtr);
                fmt = AudioFormat.Float32(fmt.SampleRate, fmt.Channels) with { ChannelMask = fmt.ChannelMask };
                fmtPtr = fmt.ToCoTaskMem();
                ownsCustomFormat = true;
                flags |= AudClnt.StreamFlagsAutoConvertPcm | AudClnt.StreamFlagsSrcDefaultQuality;
                WindowsConvertsFormat = true;
            }
            Format = fmt;

            long bufferHns = Math.Clamp(_params.DeviceBufferMs, 10, 500) * AudioClientFactory.HnsPerMs;
            Hr.Check(client.Initialize(AudClnt.ShareModeShared, flags, bufferHns, 0, fmtPtr, IntPtr.Zero), "Initialize render");
            evt = new AutoResetEventHandle();
            Hr.Check(client.SetEventHandle(evt.Handle), "SetEventHandle");
            Hr.Check(client.GetBufferSize(out uint bufferFrames), "GetBufferSize");
            client.GetStreamLatency(out long latHns);
            StreamLatencyMs = latHns / 10_000.0;
            BufferMs = bufferFrames * 1000.0 / fmt.SampleRate;
            render = AudioClientFactory.GetService<IAudioRenderClient>(client, Iids.IAudioRenderClient);

            var reader = new ResamplingReader(_ring, fmt.SampleRate, fmt.Channels, fmt.ChannelMask, _srcMask);
            var eq = new EqualizerProcessor(fmt.SampleRate, fmt.Channels);
            Reader = reader;
            var scratch = new float[bufferFrames * fmt.Channels];

            // Prefill with silence so the first period does not glitch.
            Hr.Check(render.GetBuffer(bufferFrames, out _), "prefill GetBuffer");
            Hr.Check(render.ReleaseBuffer(bufferFrames, AudClnt.BufferFlagsSilent), "prefill ReleaseBuffer");
            Hr.Check(client.Start(), "Start render");

            Status = StreamStatus.Playing;
            StartedUtc = DateTime.UtcNow;
            Message = "";
            Log.Info($"Output started: {DeviceName} ({fmt}{(WindowsConvertsFormat ? ", Windows converts" : "")}, buffer {BufferMs:0.#} ms, stream latency {StreamLatencyMs:0.#} ms)");
            _ready.Set();

            var clock = Stopwatch.StartNew();
            double last = 0;
            int consecutiveTimeouts = 0;
            while (!_stop)
            {
                if (!evt.Wait(500))
                {
                    // No buffer event: device stalled (e.g. Bluetooth link dropping). Give it up to 2 s.
                    if (++consecutiveTimeouts >= 4) { Stalls++; throw new TimeoutException("Device stopped requesting audio"); }
                    Hr.Check(client.GetCurrentPadding(out _), "GetCurrentPadding"); // surfaces DEVICE_INVALIDATED
                    continue;
                }
                consecutiveTimeouts = 0;
                Hr.Check(client.GetCurrentPadding(out uint padding), "GetCurrentPadding");
                uint avail = bufferFrames - padding;
                if (avail == 0) continue;

                double now = clock.Elapsed.TotalSeconds;
                double dt = last == 0 ? 0.01 : now - last;
                last = now;

                float gain = GainModel.Effective(_control.Volume, _control.Muted, _params.MasterVolume, _params.MasterMuted);
                double target = (_params.BaseLatencyMs + _control.DelayMs) / 1000.0;
                double deviceBuffered = (double)padding / fmt.SampleRate;

                Hr.Check(render.GetBuffer(avail, out var buf), "GetBuffer");
                var span = scratch.AsSpan(0, (int)avail * fmt.Channels);
                reader.Role = _control.Role;
                reader.Render(span, (int)avail, deviceBuffered, target, gain, dt);
                eq.Process(span, _params.Equalizer);
                SampleConverter.FromFloat(span, buf, fmt);
                Hr.Check(render.ReleaseBuffer(avail, 0), "ReleaseBuffer");
                FramesWritten += avail;
            }
            Status = StreamStatus.Stopped;
        }
        catch (Exception ex)
        {
            bool lost = ex is AudioException ae && ae.IsDeviceInvalidated;
            Status = lost ? StreamStatus.DeviceLost : ex is TimeoutException ? StreamStatus.Stalled : StreamStatus.Faulted;
            Message = lost ? "Disconnected" : ex is AudioException ae2 && ae2.HResult32 == Hr.AUDCLNT_E_DEVICE_IN_USE
                ? "In use by another app (exclusive mode)" : ex.Message;
            if (lost) Log.Warn($"Output lost: {DeviceName}");
            else Log.Error($"Output {DeviceName} failed", ex);
            if (!_ready.IsSet) { _startError = ex; _ready.Set(); }
        }
        finally
        {
            try { client?.Stop(); } catch { }
            Com.Release(render);
            Com.Release(client);
            if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
            _ = ownsCustomFormat;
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
