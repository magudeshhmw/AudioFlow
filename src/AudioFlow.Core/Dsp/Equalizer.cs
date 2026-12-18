namespace AudioFlow.Core.Dsp;

/// <summary>
/// Immutable equalizer settings. The engine swaps the whole object atomically, so the audio thread never sees a half-updated set.
/// Applies to the outputs AudioFlow renders (not to the source device, which plays directly through Windows).
/// </summary>
public sealed record EqualizerSettings
{
    /// <summary>Centre frequencies of the 10 bands (Hz).</summary>
    public static readonly int[] Bands = [60, 170, 310, 600, 1000, 3000, 6000, 12000, 14000, 16000];
    public const float MaxGainDb = 12f;

    public bool Enabled { get; init; }
    public string Preset { get; init; } = "Flat";
    /// <summary>Gain per band in dB, −12…+12.</summary>
    public float[] GainsDb { get; init; } = new float[10];
    /// <summary>Extra low-shelf boost below ~100 Hz, 0…+9 dB.</summary>
    public float BassBoostDb { get; init; }
    /// <summary>Gentle low + high lift for listening at low volume.</summary>
    public bool Loudness { get; init; }
    /// <summary>Stereo widening: 1 = normal, up to 1.6. (Stereo only; this is not surround sound.)</summary>
    public float StereoWidth { get; init; } = 1f;

    public static readonly EqualizerSettings Flat = new();

    public static readonly IReadOnlyDictionary<string, float[]> Presets = new Dictionary<string, float[]>
    {
        ["Flat"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["Rock"] = [5, 3, -3, -5, -2, 2, 5, 6, 6, 6],
        ["Pop"] = [-1, 3, 4, 5, 3, 0, -1, -1, -1, -1],
        ["Jazz"] = [3, 2, 0, 2, -2, -2, 0, 2, 3, 3],
        ["Classical"] = [0, 0, 0, 0, 0, 0, -4, -4, -4, -6],
        ["Vocal"] = [-3, -2, 0, 3, 5, 5, 3, 1, 0, -1],
        ["Bass"] = [7, 6, 4, 2, 0, -1, -2, -2, -2, -2],
        ["Movie"] = [4, 3, 0, -1, 1, 3, 3, 2, 1, 0],
        ["Gaming"] = [2, 1, -1, -1, 1, 4, 5, 3, 2, 1],
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsNeutral => !Enabled || (GainsDb.All(g => g == 0) && BassBoostDb == 0 && !Loudness && StereoWidth == 1f);

    public static EqualizerSettings FromPreset(string name, EqualizerSettings? basis = null)
    {
        var gains = Presets.TryGetValue(name, out var g) ? (float[])g.Clone() : new float[10];
        return (basis ?? new EqualizerSettings { Enabled = true }) with { Preset = name, GainsDb = gains };
    }
}

/// <summary>Second-order IIR section (RBJ cookbook), transposed direct form II, one state pair per channel.</summary>
public sealed class Biquad
{
    private readonly double _b0, _b1, _b2, _a1, _a2;
    private readonly double[] _z1, _z2;

    private Biquad(double b0, double b1, double b2, double a0, double a1, double a2, int channels)
    {
        _b0 = b0 / a0; _b1 = b1 / a0; _b2 = b2 / a0; _a1 = a1 / a0; _a2 = a2 / a0;
        _z1 = new double[channels]; _z2 = new double[channels];
    }

    public static Biquad Peaking(double fs, double f0, double q, double gainDb, int ch)
    {
        double a = Math.Pow(10, gainDb / 40), w = 2 * Math.PI * f0 / fs, alpha = Math.Sin(w) / (2 * q), c = Math.Cos(w);
        return new Biquad(1 + alpha * a, -2 * c, 1 - alpha * a, 1 + alpha / a, -2 * c, 1 - alpha / a, ch);
    }

    public static Biquad LowShelf(double fs, double f0, double gainDb, int ch) => Shelf(fs, f0, gainDb, ch, low: true);
    public static Biquad HighShelf(double fs, double f0, double gainDb, int ch) => Shelf(fs, f0, gainDb, ch, low: false);

    private static Biquad Shelf(double fs, double f0, double gainDb, int ch, bool low)
    {
        double a = Math.Pow(10, gainDb / 40), w = 2 * Math.PI * f0 / fs, c = Math.Cos(w), s = Math.Sin(w);
        double alpha = s / 2 * Math.Sqrt(2), sq = 2 * Math.Sqrt(a) * alpha;
        return low
            ? new Biquad(a * ((a + 1) - (a - 1) * c + sq), 2 * a * ((a - 1) - (a + 1) * c), a * ((a + 1) - (a - 1) * c - sq),
                         (a + 1) + (a - 1) * c + sq, -2 * ((a - 1) + (a + 1) * c), (a + 1) + (a - 1) * c - sq, ch)
            : new Biquad(a * ((a + 1) + (a - 1) * c + sq), -2 * a * ((a - 1) + (a + 1) * c), a * ((a + 1) + (a - 1) * c - sq),
                         (a + 1) - (a - 1) * c + sq, 2 * ((a - 1) - (a + 1) * c), (a + 1) - (a - 1) * c - sq, ch);
    }

    public void Process(Span<float> interleaved, int channels)
    {
        for (int c = 0; c < channels; c++)
        {
            double z1 = _z1[c], z2 = _z2[c];
            for (int i = c; i < interleaved.Length; i += channels)
            {
                double x = interleaved[i];
                double y = _b0 * x + z1;
                z1 = _b1 * x - _a1 * y + z2;
                z2 = _b2 * x - _a2 * y;
                interleaved[i] = (float)y;
            }
            // Flush denormals so silence never costs CPU.
            _z1[c] = Math.Abs(z1) < 1e-25 ? 0 : z1;
            _z2[c] = Math.Abs(z2) < 1e-25 ? 0 : z2;
        }
    }

    /// <summary>Magnitude response in dB at frequency f (used by tests and the UI curve).</summary>
    public double ResponseDb(double fs, double f)
    {
        double w = 2 * Math.PI * f / fs;
        var z1 = System.Numerics.Complex.FromPolarCoordinates(1, -w);
        var z2 = z1 * z1;
        var h = (_b0 + _b1 * z1 + _b2 * z2) / (1 + _a1 * z1 + _a2 * z2);
        return 20 * Math.Log10(h.Magnitude);
    }
}

/// <summary>
/// Per-output equalizer instance. Lives on the render thread; rebuilds its filters only when the settings object changes.
/// Adds automatic negative pre-gain equal to the largest boost, so boosting never clips.
/// </summary>
public sealed class EqualizerProcessor
{
    private readonly double _fs;
    private readonly int _channels;
    private EqualizerSettings? _current;
    private Biquad[] _filters = [];
    private float _preGain = 1f;

    public EqualizerProcessor(int sampleRate, int channels) { _fs = sampleRate; _channels = channels; }

    public void Process(Span<float> interleaved, EqualizerSettings settings)
    {
        if (!ReferenceEquals(settings, _current)) Rebuild(settings);
        if (_current!.IsNeutral) return;

        if (_preGain != 1f) for (int i = 0; i < interleaved.Length; i++) interleaved[i] *= _preGain;
        foreach (var f in _filters) f.Process(interleaved, _channels);

        float width = _current.StereoWidth;
        if (_channels == 2 && width != 1f)
        {
            float norm = 1f / (1f + (width - 1f) * 0.5f); // keep loudness roughly constant
            for (int i = 0; i + 1 < interleaved.Length; i += 2)
            {
                float m = (interleaved[i] + interleaved[i + 1]) * 0.5f, s = (interleaved[i] - interleaved[i + 1]) * 0.5f * width;
                interleaved[i] = (m + s) * norm;
                interleaved[i + 1] = (m - s) * norm;
            }
        }
    }

    private void Rebuild(EqualizerSettings s)
    {
        _current = s;
        var list = new List<Biquad>();
        if (s.Enabled)
        {
            double nyquistLimit = _fs * 0.45;
            for (int b = 0; b < EqualizerSettings.Bands.Length && b < s.GainsDb.Length; b++)
            {
                float g = Math.Clamp(s.GainsDb[b], -EqualizerSettings.MaxGainDb, EqualizerSettings.MaxGainDb);
                if (g != 0 && EqualizerSettings.Bands[b] < nyquistLimit) list.Add(Biquad.Peaking(_fs, EqualizerSettings.Bands[b], 1.1, g, _channels));
            }
            if (s.BassBoostDb > 0) list.Add(Biquad.LowShelf(_fs, 100, Math.Min(9, s.BassBoostDb), _channels));
            if (s.Loudness)
            {
                list.Add(Biquad.LowShelf(_fs, 80, 4, _channels));
                if (10000 < nyquistLimit) list.Add(Biquad.HighShelf(_fs, 10000, 2.5, _channels));
            }
        }
        _filters = list.ToArray();
        _preGain = 1f;
        if (_filters.Length > 0)
        {
            // Measure the actual combined peak boost across the audible range and pre-attenuate by it.
            double peak = 0;
            for (double f = 20; f < Math.Min(20000, _fs * 0.49); f *= 1.06)
                peak = Math.Max(peak, _filters.Sum(x => x.ResponseDb(_fs, f)));
            if (peak > 0) _preGain = (float)Math.Pow(10, -peak / 20);
        }
    }
}
