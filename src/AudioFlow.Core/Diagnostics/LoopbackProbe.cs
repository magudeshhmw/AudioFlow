using System.Diagnostics;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Engine;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Diagnostics;

public sealed record LoopbackProbeResult(
    string DeviceName, AudioFormat Format, bool EventDriven, double ElapsedSeconds, long FramesCaptured,
    double CaptureRateRatio, double RmsDbfs, double PeakDbfs, double DominantFrequencyHz, long Discontinuities)
{
    public override string ToString() =>
        $"{DeviceName}: {Format}, {(EventDriven ? "event-driven" : "polled")}, captured {FramesCaptured} frames in {ElapsedSeconds:0.00} s " +
        $"(rate ratio {CaptureRateRatio:0.0000}), RMS {RmsDbfs:0.0} dBFS, peak {PeakDbfs:0.0} dBFS, f≈{DominantFrequencyHz:0.0} Hz, discontinuities {Discontinuities}";
}

/// <summary>Hardware self-test of the loopback path: captures an endpoint while <c>during</c> runs and analyses the result.</summary>
public static class LoopbackProbe
{
    public static async Task<LoopbackProbeResult> RunAsync(DeviceDiscovery discovery, string deviceId, Func<Task> during, double analyseSeconds = 0.5)
    {
        var info = discovery.Find(deviceId) ?? throw new InvalidOperationException("Device not found");
        LoopbackSource src = await discovery.ComThread.InvokeAsync(() =>
        {
            var dev = discovery.GetDevice(deviceId) ?? throw new InvalidOperationException("Device not found");
            var s = new LoopbackSource(dev, deviceId, info.DisplayName);
            s.Start(TimeSpan.FromSeconds(5));
            return s;
        });
        try
        {
            var sw = Stopwatch.StartNew();
            long startFrames = src.FramesCaptured;
            await during();
            double elapsed = sw.Elapsed.TotalSeconds;
            long frames = src.FramesCaptured - startFrames;
            var ring = src.Ring;
            int rate = src.Format.SampleRate;
            long end = ring.WritePos - rate / 5; // skip the fade-out tail (200 ms)
            int n = (int)Math.Min(rate * analyseSeconds, Math.Max(0, end));
            double sumSq = 0, peak = 0; int crossings = 0; float prev = 0;
            for (long i = end - n; i < end; i++)
            {
                float s = ring[i, 0];
                sumSq += s * s;
                peak = Math.Max(peak, Math.Abs(s));
                if (i > end - n && (prev < 0) != (s < 0)) crossings++;
                prev = s;
            }
            double rms = n > 0 ? Math.Sqrt(sumSq / n) : 0;
            double freq = n > 0 ? crossings / 2.0 / ((double)n / rate) : 0;
            return new LoopbackProbeResult(info.DisplayName, src.Format, src.EventDriven, elapsed, frames,
                frames / (elapsed * rate), ToDb(rms), ToDb(peak), freq, src.Discontinuities);
        }
        finally
        {
            await discovery.ComThread.InvokeAsync(src.Dispose);
        }
    }

    private static double ToDb(double v) => v <= 1e-9 ? -180 : 20 * Math.Log10(v);
}
