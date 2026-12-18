namespace AudioFlow.Core.Calibration;

/// <summary>What the microphone heard from one device.</summary>
public sealed record MeasuredDevice(int Index, double RelativeMs, double SpreadMs, double Snr, bool Heard);

public sealed record AnalysisResult(bool Ok, string Message, IReadOnlyList<MeasuredDevice> Devices);

/// <summary>
/// Finds when each device's chirp reached the microphone. Probes were scheduled in slots m = 0 … M−1,
/// <see cref="SlotSeconds"/> apart in the source stream; slot m belongs to device m mod N. The arrival of
/// slot m is T + m·S + L(device), where T is unknown and common to all, so L can be compared between
/// devices without knowing any absolute delay (the microphone's own delay cancels out).
/// Pure function of its inputs: unit-tested with synthetic recordings.
/// </summary>
public static class LatencyAnalysis
{
    public const double SlotSeconds = 1.0;
    /// <summary>Search half-width around each expected slot: devices may differ by up to this much.</summary>
    public const double WindowSeconds = 0.45;
    /// <summary>A chirp counts as heard if its correlation peak is this many times the background.</summary>
    public const double MinSnr = 8;
    /// <summary>Two rounds of one device must agree this closely, or the result is marked unsteady.</summary>
    public const double MaxSpreadMs = 4;

    public static AnalysisResult Analyze(float[] mic, int micRate, int devices, int rounds)
    {
        var chirp = Chirp.Generate(micRate);
        int m = devices * rounds;
        if (devices < 1 || mic.Length < chirp.Length * 2) return new(false, "The recording was too short.", []);
        var r = Fft.CrossCorrelate(mic, chirp);
        var env = new double[r.Length];
        for (int i = 0; i < r.Length; i++) env[i] = Math.Abs(r[i]);
        double floor = Median(env);
        if (floor <= 0) floor = 1e-12;

        int slot = (int)Math.Round(SlotSeconds * micRate), win = (int)Math.Round(WindowSeconds * micRate);
        int best = ArgMax(env, 0, env.Length);
        // Which slot is the strongest peak? Try each; the right one keeps every window inside the recording
        // and finds the most energy.
        double bestScore = double.NegativeInfinity;
        int[]? bestIdx = null;
        for (int h = 0; h < m; h++)
        {
            long t0 = best - (long)h * slot;
            var idx = new int[m];
            double score = 0;
            bool fits = true;
            for (int k = 0; k < m; k++)
            {
                long c = t0 + (long)k * slot;
                if (c < 0 || c >= env.Length) { fits = false; break; }
                idx[k] = ArgMax(env, (int)Math.Max(0, c - win), (int)Math.Min(env.Length, c + win));
                score += Math.Log(env[idx[k]] / floor);
            }
            if (fits && score > bestScore) { bestScore = score; bestIdx = idx; }
        }
        if (bestIdx == null) return new(false, "Couldn't find the test sounds in the recording. Make sure the microphone can hear the devices.", []);

        var result = new List<MeasuredDevice>();
        var rel = new double[devices];
        for (int d = 0; d < devices; d++)
        {
            var times = new List<double>();
            double snr = double.MaxValue;
            for (int k = d; k < m; k += devices)
            {
                times.Add((bestIdx[k] - (double)k * slot) * 1000.0 / micRate);
                snr = Math.Min(snr, env[bestIdx[k]] / floor);
            }
            rel[d] = times.Average();
            result.Add(new MeasuredDevice(d, rel[d], times.Max() - times.Min(), snr, snr >= MinSnr));
        }
        var heard = result.Where(x => x.Heard).ToList();
        if (heard.Count == 0) return new(false, "The microphone didn't hear any of the devices clearly. Turn them up or move closer, and keep the room quiet.", result);
        double min = heard.Min(x => x.RelativeMs);
        result = result.Select(x => x with { RelativeMs = x.RelativeMs - min }).ToList();
        string msg = heard.Count == devices ? "Measured all devices." : $"Measured {heard.Count} of {devices} devices.";
        return new(heard.Count >= 2, heard.Count >= 2 ? msg : "Only one device was heard, so there is nothing to line up.", result);
    }

    /// <summary>
    /// New per-device delays (ms) so every device plays together. <paramref name="relativeMs"/> are measured
    /// arrival offsets including each device's current delay; null = not heard (delay left unchanged).
    /// The earliest device ends with the smallest delay, so no more latency is added than needed.
    /// </summary>
    public static int?[] AlignedDelays(IReadOnlyList<int> currentDelaysMs, IReadOnlyList<double?> relativeMs, int maxDelayMs = 600)
    {
        int n = currentDelaysMs.Count;
        var target = new double?[n];
        double latest = relativeMs.Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(0).Max();
        for (int i = 0; i < n; i++)
            if (relativeMs[i] is double r) target[i] = currentDelaysMs[i] + (latest - r);
        double lowest = target.Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(0).Min();
        var result = new int?[n];
        for (int i = 0; i < n; i++)
            if (target[i] is double t) result[i] = (int)Math.Clamp(Math.Round(t - lowest), 0, maxDelayMs);
        return result;
    }

    private static int ArgMax(double[] a, int from, int to)
    {
        int bi = from; double bv = double.MinValue;
        for (int i = from; i < to; i++) if (a[i] > bv) { bv = a[i]; bi = i; }
        return bi;
    }

    private static double Median(double[] a)
    {
        int step = Math.Max(1, a.Length / 20000);
        var s = new List<double>(a.Length / step + 1);
        for (int i = 0; i < a.Length; i += step) s.Add(a[i]);
        s.Sort();
        return s.Count == 0 ? 0 : s[s.Count / 2];
    }
}
