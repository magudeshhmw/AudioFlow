using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Engine;

namespace AudioFlow.Core.Calibration;

public sealed record CalibrationTarget(string Id, string Name, int CurrentDelayMs);
public sealed record CalibrationOutcome(CalibrationTarget Target, MeasuredDevice? Measured, int? NewDelayMs);
public sealed record CalibrationResult(bool Ok, string Message, string Microphone, IReadOnlyList<CalibrationOutcome> Devices);

/// <summary>
/// "Measure with microphone": plays a short chirp on each playing device in turn (two rounds), records
/// the microphone, and works out how much later each device sounds than the others. The probes ride the
/// same shared source stream as the music, so the result covers each device's whole path, including the
/// Bluetooth delay that Windows can't report. Music on these devices is silenced for those few seconds.
/// </summary>
public static class LatencyCalibrator
{
    public const int Rounds = 2;
    public const float ProbeAmplitude = 0.3f;

    public static async Task<CalibrationResult> RunAsync(RoutingEngine engine, IReadOnlyList<CalibrationTarget> targets, int baseLatencyMs, CancellationToken ct)
    {
        if (targets.Count < 2) return new(false, "Play on at least two devices first.", "", []);
        if (engine.SourceRing is not { } ring) return new(false, "Press Play first, so the devices are playing.", "", []);

        int n = targets.Count, slots = n * Rounds;
        int rate = ring.SampleRate;
        long slotFrames = (long)Math.Round(LatencyAnalysis.SlotSeconds * rate);
        double maxDelay = (baseLatencyMs + targets.Max(t => t.CurrentDelayMs)) / 1000.0;
        // lead-in + all slots + the slowest device's delay + Bluetooth (up to ~0.5 s) + tail
        var duration = TimeSpan.FromSeconds(0.4 + slots * LatencyAnalysis.SlotSeconds + maxDelay + 0.8 + 0.4);

        var mic = new MicRecorder();
        Task<(float[] Samples, int Rate)> recording;
        try { recording = await mic.StartAsync(duration, ct); }
        catch (MicrophoneException ex) { return new(false, ex.Message, "", []); }

        var chirp = Chirp.Generate(rate);
        long start0 = ring.WritePos + (long)(0.3 * rate);
        long muteFrom = start0 - (long)(0.2 * rate);
        long muteTo = start0 + slots * slotFrames + (long)(0.3 * rate);
        try
        {
            for (int d = 0; d < n; d++)
            {
                var starts = Enumerable.Range(0, Rounds).Select(r => start0 + (r * n + d) * slotFrames).ToArray();
                if (!engine.SetProbe(targets[d].Id, new ProbePlan(starts, chirp, ProbeAmplitude, muteFrom, muteTo)))
                    return new(false, $"{targets[d].Name} isn't playing. Make sure every device is playing, then try again.", mic.DeviceName, []);
            }
            var (samples, micRate) = await recording;
            var a = LatencyAnalysis.Analyze(samples, micRate, n, Rounds);
            Log.Info($"Latency measurement: {a.Message} " + string.Join("; ", a.Devices.Select(x => $"{targets[x.Index].Name} +{x.RelativeMs:0.0} ms (spread {x.SpreadMs:0.0}, snr {x.Snr:0})")));

            var rel = targets.Select((t, i) => a.Devices.FirstOrDefault(x => x.Index == i) is { Heard: true } m ? (double?)m.RelativeMs : null).ToList();
            var newDelays = a.Ok ? LatencyAnalysis.AlignedDelays(targets.Select(t => t.CurrentDelayMs).ToList(), rel) : new int?[n];
            var outcomes = targets.Select((t, i) => new CalibrationOutcome(t, a.Devices.FirstOrDefault(x => x.Index == i), newDelays[i])).ToList();
            return new(a.Ok, a.Message, mic.DeviceName, outcomes);
        }
        catch (MicrophoneException ex) { return new(false, ex.Message, mic.DeviceName, []); }
        finally { engine.ClearProbes(); }
    }
}
