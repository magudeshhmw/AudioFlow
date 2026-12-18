using System.Runtime.InteropServices;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Engine;

/// <summary>
/// Plays a short sine tone (with fades) directly into one endpoint. Used by the "Identify" button and
/// the hardware self-test. Independent of the routing engine.
/// </summary>
public static class TestTone
{
    public static Task PlayAsync(DeviceDiscovery discovery, string deviceId, double frequency = 660, float amplitude = 0.1f,
        TimeSpan? duration = null, CancellationToken ct = default)
    {
        var d = duration ?? TimeSpan.FromMilliseconds(900);
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        discovery.ComThread.TryPost(() =>
        {
            var dev = discovery.GetDevice(deviceId);
            if (dev == null) { tcs.SetException(new InvalidOperationException("Device not found")); return; }
            var t = new Thread(() =>
            {
                try { Run(dev, frequency, amplitude, d, ct); tcs.TrySetResult(); }
                catch (Exception ex) { Log.Warn("Test tone failed: " + ex.Message); tcs.TrySetException(ex); }
                finally { Com.Release(dev); }
            }) { IsBackground = true, Name = "AudioFlow test tone" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        });
        return tcs.Task;
    }

    private static void Run(IMMDevice dev, double freq, float amp, TimeSpan duration, CancellationToken ct)
    {
        IAudioClient? client = null; IAudioRenderClient? render = null; IntPtr fmtPtr = IntPtr.Zero;
        using var evt = new AutoResetEventHandle();
        try
        {
            client = AudioClientFactory.Activate(dev);
            (var fmt, fmtPtr) = AudioClientFactory.GetMixFormat(client);
            uint flags = AudClnt.StreamFlagsEventCallback | AudClnt.StreamFlagsNoPersist;
            if (!fmt.IsSupportedByWriter)
            {
                Marshal.FreeCoTaskMem(fmtPtr);
                fmt = AudioFormat.Float32(fmt.SampleRate, fmt.Channels) with { ChannelMask = fmt.ChannelMask };
                fmtPtr = fmt.ToCoTaskMem();
                flags |= AudClnt.StreamFlagsAutoConvertPcm | AudClnt.StreamFlagsSrcDefaultQuality;
            }
            Hr.Check(client.Initialize(AudClnt.ShareModeShared, flags, 50 * AudioClientFactory.HnsPerMs, 0, fmtPtr, IntPtr.Zero), "Initialize tone");
            Hr.Check(client.SetEventHandle(evt.Handle), "SetEventHandle");
            Hr.Check(client.GetBufferSize(out uint bufFrames), "GetBufferSize");
            render = AudioClientFactory.GetService<IAudioRenderClient>(client, Iids.IAudioRenderClient);
            var scratch = new float[bufFrames * fmt.Channels];
            long total = (long)(duration.TotalSeconds * fmt.SampleRate);
            long fade = fmt.SampleRate / 50; // 20 ms
            long n = 0;
            double phase = 0, inc = 2 * Math.PI * freq / fmt.SampleRate;
            Hr.Check(client.Start(), "Start tone");
            while (n < total + bufFrames && !ct.IsCancellationRequested)
            {
                evt.Wait(200);
                Hr.Check(client.GetCurrentPadding(out uint pad), "padding");
                uint avail = bufFrames - pad;
                if (avail == 0) continue;
                for (int f = 0; f < avail; f++, n++)
                {
                    float env = n >= total ? 0 : Math.Min(1f, Math.Min((float)n / fade, (float)(total - n) / fade));
                    float s = (float)Math.Sin(phase) * amp * env;
                    phase += inc; if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
                    for (int c = 0; c < fmt.Channels; c++) scratch[f * fmt.Channels + c] = s;
                }
                Hr.Check(render.GetBuffer(avail, out var buf), "GetBuffer");
                SampleConverter.FromFloat(scratch.AsSpan(0, (int)avail * fmt.Channels), buf, fmt);
                Hr.Check(render.ReleaseBuffer(avail, 0), "ReleaseBuffer");
            }
            Thread.Sleep(60);
        }
        finally
        {
            try { client?.Stop(); } catch { }
            Com.Release(render); Com.Release(client);
            if (fmtPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fmtPtr);
        }
    }
}
