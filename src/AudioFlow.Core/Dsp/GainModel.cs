namespace AudioFlow.Core.Dsp;

/// <summary>
/// AudioFlow gain model. Slider values (0..1) are stored independently for each device and for master;
/// master never overwrites device values. effective = taper(device) · taper(master), or 0 when muted/disabled.
/// taper(v) = v² approximates perceived loudness (50 % ≈ -12 dB). 100 % is unity: AudioFlow never boosts.
/// </summary>
public static class GainModel
{
    public static float Taper(float v) { v = Math.Clamp(v, 0f, 1f); return v * v; }

    public static float Effective(float device, bool deviceMuted, float master, bool masterMuted, bool enabled = true) =>
        !enabled || deviceMuted || masterMuted ? 0f : Taper(device) * Taper(master);

    public static double ToDb(float linear) => linear <= 0 ? double.NegativeInfinity : 20 * Math.Log10(linear);
}

/// <summary>Linear per-block gain ramp to avoid zipper noise and clicks.</summary>
public struct GainRamp
{
    public float Current;

    /// <summary>Multiplies interleaved <paramref name="buffer"/> in place, ramping from Current to <paramref name="target"/>.</summary>
    public void Apply(Span<float> buffer, int channels, float target)
    {
        int frames = buffer.Length / channels;
        if (frames == 0) { Current = target; return; }
        float start = Current;
        if (start == target)
        {
            if (target == 1f) return;
            if (target == 0f) { buffer.Clear(); return; }
            for (int i = 0; i < buffer.Length; i++) buffer[i] *= target;
            return;
        }
        float step = (target - start) / frames;
        float g = start;
        for (int f = 0; f < frames; f++)
        {
            g += step;
            int o = f * channels;
            for (int c = 0; c < channels; c++) buffer[o + c] *= g;
        }
        Current = target;
    }
}
