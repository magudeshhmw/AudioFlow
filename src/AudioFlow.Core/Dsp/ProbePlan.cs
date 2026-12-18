namespace AudioFlow.Core.Dsp;

/// <summary>
/// Measurement probes for one output: a mono signal mixed in at exact positions of the shared source
/// stream, so every device receives its probe at a known point of the same programme. Added after the
/// device's volume (the measurement works at any volume). Programme audio can be silenced on this
/// output for a window around the probes so music doesn't drown them out. Immutable; swap the whole
/// plan to change it.
/// </summary>
public sealed class ProbePlan
{
    private readonly long _lo, _hi;

    public ProbePlan(long[] starts, float[] signal, float amplitude, long muteFrom, long muteTo)
    {
        Starts = starts;
        Signal = signal;
        Amplitude = amplitude;
        MuteFrom = muteFrom;
        MuteTo = muteTo;
        long first = starts.Length > 0 ? starts.Min() : long.MaxValue;
        long last = starts.Length > 0 ? starts.Max() + signal.Length : long.MinValue;
        _lo = Math.Min(first, muteFrom);
        _hi = Math.Max(last, muteTo);
    }

    /// <summary>Source-stream frame positions where the probe starts.</summary>
    public long[] Starts { get; }
    /// <summary>Probe signal at the source sample rate.</summary>
    public float[] Signal { get; }
    public float Amplitude { get; }
    public long MuteFrom { get; }
    public long MuteTo { get; }

    /// <summary>
    /// Mixes the probe into <paramref name="buf"/>. Frame f of the block was read from source position
    /// <paramref name="pos0"/> + f × <paramref name="step"/>.
    /// </summary>
    public void Apply(Span<float> buf, int frames, int channels, double pos0, double step)
    {
        if (frames <= 0) return;
        double posEnd = pos0 + frames * step;
        if (posEnd < _lo || pos0 >= _hi) return;
        int len = Signal.Length;
        for (int f = 0; f < frames; f++)
        {
            double p = pos0 + f * step;
            var frame = buf.Slice(f * channels, channels);
            if (p >= MuteFrom && p < MuteTo) frame.Clear();
            float s = 0;
            foreach (long start in Starts)
            {
                double k = p - start;
                if (k < 0 || k >= len - 1) continue;
                int i = (int)k;
                float t = (float)(k - i);
                s += Signal[i] + (Signal[i + 1] - Signal[i]) * t;
            }
            if (s != 0)
            {
                s *= Amplitude;
                for (int c = 0; c < channels; c++) frame[c] += s;
            }
        }
    }
}
