using System.Runtime.InteropServices;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Engine;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Calibration;

public sealed class MicrophoneException(string message) : Exception(message);

/// <summary>
/// Records the default Windows microphone for a fixed time, in memory only (nothing is saved), and returns
/// mono samples. Used only while the user runs "Measure with microphone".
/// </summary>
public sealed class MicRecorder
{
    private readonly ManualResetEventSlim _started = new();
    private float[] _samples = [];
    private int _rate;
    private Exception? _error;
    public string DeviceName { get; private set; } = "";

    /// <summary>Starts recording on a background thread; completes when recording has begun.</summary>
    public Task<Task<(float[] Samples, int Rate)>> StartAsync(TimeSpan duration, CancellationToken ct)
    {
        var done = new TaskCompletionSource<(float[], int)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var t = new Thread(() =>
        {
            try { Run(duration, ct); done.TrySetResult((_samples, _rate)); }
            catch (Exception ex) { _error = ex; done.TrySetException(ex); }
            finally { _started.Set(); }
        }) { IsBackground = true, Name = "AudioFlow microphone" };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        return WaitStartedAsync(done.Task);
    }

    private async Task<Task<(float[] Samples, int Rate)>> WaitStartedAsync(Task<(float[], int)> done)
    {
        await Task.Run(() => _started.Wait(TimeSpan.FromSeconds(5)));
        if (_error != null) throw _error;
        return done;
    }

    private void Run(TimeSpan duration, CancellationToken ct)
    {
        IMMDeviceEnumerator? en = null; IMMDevice? dev = null; IAudioClient? client = null; IAudioCaptureClient? cap = null;
        IntPtr fmtPtr = IntPtr.Zero;
        try
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eConsole, out dev) < 0 || dev == null)
                throw new MicrophoneException("No microphone found. Connect or turn on a microphone, then try again.");
            DeviceName = DeviceDiscovery.Describe(dev, null, null)?.FriendlyName ?? "Microphone";
            client = AudioClientFactory.Activate(dev);
            (var fmt, fmtPtr) = AudioClientFactory.GetMixFormat(client);
            int hr = client.Initialize(AudClnt.ShareModeShared, 0, 200 * AudioClientFactory.HnsPerMs, 0, fmtPtr, IntPtr.Zero);
            if (hr == unchecked((int)0x80070005))
                throw new MicrophoneException("Windows is blocking the microphone. Turn on Settings › Privacy & security › Microphone › \"Let desktop apps access your microphone\".");
            Hr.Check(hr, "Initialize microphone");
            cap = AudioClientFactory.GetService<IAudioCaptureClient>(client, Iids.IAudioCaptureClient);
            _rate = fmt.SampleRate;
            int total = (int)(duration.TotalSeconds * fmt.SampleRate);
            var mono = new float[total];
            int got = 0;
            var scratch = new float[fmt.SampleRate * fmt.Channels];
            Hr.Check(client.Start(), "Start microphone");
            Log.Info($"Measuring with microphone {DeviceName} ({fmt})");
            _started.Set();
            while (got < total)
            {
                ct.ThrowIfCancellationRequested();
                Thread.Sleep(5);
                while (got < total)
                {
                    Hr.Check(cap.GetNextPacketSize(out uint next), "GetNextPacketSize");
                    if (next == 0) break;
                    Hr.Check(cap.GetBuffer(out var data, out uint frames, out uint flags, out _, out _), "microphone GetBuffer");
                    try
                    {
                        int n = (int)frames * fmt.Channels;
                        if (n > scratch.Length) scratch = new float[n];
                        var span = scratch.AsSpan(0, n);
                        if ((flags & AudClnt.BufferFlagsSilent) != 0) span.Clear();
                        else SampleConverter.ToFloat(data, fmt, (int)frames, span);
                        for (int f = 0; f < frames && got < total; f++)
                        {
                            float s = 0;
                            for (int c = 0; c < fmt.Channels; c++) s += span[f * fmt.Channels + c];
                            mono[got++] = s / fmt.Channels;
                        }
                    }
                    finally { cap.ReleaseBuffer(frames); }
                }
            }
            client.Stop();
            _samples = mono;
        }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x80070005))
        {
            throw new MicrophoneException("Windows is blocking the microphone. Turn on Settings › Privacy & security › Microphone › \"Let desktop apps access your microphone\".");
        }
        finally
        {
            if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
            Com.Release(cap); Com.Release(client); Com.Release(dev); Com.Release(en);
        }
    }
}
