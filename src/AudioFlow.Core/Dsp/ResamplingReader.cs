namespace AudioFlow.Core.Dsp;

/// <summary>
/// Per-output DSP: reads the shared source ring with its own fractional cursor, resamples with a
/// 4-point Hermite interpolator at a ratio steered by <see cref="DriftController"/>, maps channels,
/// applies the gain ramp and measures the peak. Contains no WASAPI code so it is fully unit-testable.
/// Only the owning output thread may call <see cref="Render"/>.
/// </summary>
public sealed class ResamplingReader
{
    private readonly SourceRingBuffer _ring;
    private readonly ChannelMatrix _matrix;
    private readonly double _nominalStep;
    private readonly float[] _srcFrame;
    private GainRamp _gain;
    private bool _needResync = true;
    private bool _resyncCounted;
    private bool _started;

    public DriftController Controller { get; } = new();
    public int DestinationRate { get; }
    public int DestinationChannels { get; }

    /// <summary>Hard resync if the raw delay error exceeds this.</summary>
    public double HardResyncSeconds { get; set; } = 0.12;
    /// <summary>Hard resync if the smoothed delay error exceeds this.</summary>
    public double SoftResyncSeconds { get; set; } = 0.06;

    public double ReadPos { get; private set; }
    public long Underruns { get; private set; }
    public long Resyncs { get; private set; }
    public double LastDelaySeconds { get; private set; }
    public double LastQueueSeconds { get; private set; }
    public float LastPeak { get; private set; }
    /// <summary>Latency-measurement probes (null normally). Set from any thread; read by the output thread.</summary>
    public volatile ProbePlan? Probe;

    /// <summary>Left / Right / Center / Stereo for this device. Set from any thread; applied on the next block.</summary>
    public Engine.ChannelRole Role { get => (Engine.ChannelRole)_role; set => _role = (int)value; }
    private volatile int _role;
    private Engine.ChannelRole _builtRole = Engine.ChannelRole.Stereo;
    private float[]? _roleWeights;
    private readonly uint _srcMask;
    private readonly bool[] _dstIsLfe;

    public ResamplingReader(SourceRingBuffer ring, int dstRate, int dstChannels, uint dstMask, uint srcMask)
    {
        _ring = ring;
        DestinationRate = dstRate;
        DestinationChannels = dstChannels;
        _matrix = new ChannelMatrix(ring.Channels, srcMask, dstChannels, dstMask);
        _nominalStep = (double)ring.SampleRate / dstRate;
        _srcFrame = new float[ring.Channels];
        _srcMask = srcMask;
        var dpos = ChannelMatrix.Positions(dstChannels, dstMask);
        _dstIsLfe = dpos.Select(p => p == ChannelMatrix.LFE).ToArray();
    }

    public ChannelMatrix Matrix => _matrix;

    /// <summary>Forces a resync on the next block (e.g. after the delay offset was changed by a large amount).</summary>
    public void RequestResync() => _needResync = true;

    /// <param name="dst">Interleaved destination buffer, at least frames × DestinationChannels.</param>
    /// <param name="frames">Destination frames to produce.</param>
    /// <param name="deviceBufferedSeconds">Audio already queued in the device buffer (padding / rate).</param>
    /// <param name="targetDelaySeconds">Desired total delay from capture to the device buffer tail.</param>
    /// <param name="targetGain">Effective linear gain from <see cref="GainModel"/>.</param>
    /// <param name="dtSeconds">Time since the previous call (for the controller).</param>
    /// <returns>Frames produced from real source data (the rest is silence on underrun).</returns>
    public int Render(Span<float> dst, int frames, double deviceBufferedSeconds, double targetDelaySeconds, float targetGain, double dtSeconds)
    {
        int ch = _ring.Channels;
        int dch = DestinationChannels;
        double srcRate = _ring.SampleRate;
        long w = _ring.WritePos;
        var out_ = dst.Slice(0, frames * dch);

        if (w < 8) { out_.Clear(); LastPeak = 0; return 0; } // source not running yet

        double queue = (w - ReadPos) / srcRate;
        double delay = queue + deviceBufferedSeconds;
        double err = delay - targetDelaySeconds;
        long oldest = _ring.OldestReadable(w);

        if (_needResync || ReadPos < oldest || Math.Abs(err) > HardResyncSeconds ||
            (Math.Abs(Controller.FilteredErrorSeconds) > SoftResyncSeconds))
        {
            _needResync = true;
            if (_started && !_resyncCounted) { Resyncs++; _resyncCounted = true; }
            double wantQueue = Math.Max(0.002, targetDelaySeconds - deviceBufferedSeconds);
            double wantPos = w - wantQueue * srcRate;
            // The cursor never moves backwards (that would replay audio already heard). If the target
            // needs more history than exists — at start-up, after an underrun/stall, or when the delay
            // offset was increased — output silence until enough fresh audio has accumulated.
            double floor = _started && ReadPos >= oldest ? ReadPos : oldest;
            if (wantPos < floor)
            {
                out_.Clear();
                _gain.Current = 0f;
                LastPeak = 0;
                LastQueueSeconds = Math.Max(0, (w - Math.Max(ReadPos, oldest)) / srcRate);
                LastDelaySeconds = deviceBufferedSeconds + LastQueueSeconds;
                return 0;
            }
            ReadPos = Math.Clamp(wantPos, oldest, w - 4);
            Controller.Reset(keepIntegral: true);
            _started = true;
            _needResync = false;
            _resyncCounted = false;
            _gain.Current = 0f; // fade in after any discontinuity
            queue = (w - ReadPos) / srcRate;
            delay = queue + deviceBufferedSeconds;
            err = delay - targetDelaySeconds;
        }

        LastQueueSeconds = queue;
        LastDelaySeconds = delay;
        double ratio = Controller.Update(err, dtSeconds);
        double step = _nominalStep * ratio;

        float[] data = _ring.RawData;
        long mask = _ring.Mask;
        var role = Role;
        if (role != _builtRole) { _roleWeights = ChannelMatrix.RoleWeights(role, _ring.Channels, _srcMask); _builtRole = role; }
        var weights = _roleWeights;
        double pos = ReadPos;
        double pos0 = pos;
        int produced = 0;
        Span<float> dFrame = stackalloc float[dch];

        for (int f = 0; f < frames; f++)
        {
            long i = (long)pos;
            if (i + 2 >= w)
            {
                // Underrun: source has not produced enough data. Output silence and resync next time.
                out_.Slice(f * dch).Clear();
                Underruns++;
                _needResync = true;
                break;
            }
            float t = (float)(pos - i);
            long im1 = i > 0 ? i - 1 : 0;
            long b0 = (im1 & mask) * ch, b1 = (i & mask) * ch, b2 = ((i + 1) & mask) * ch, b3 = ((i + 2) & mask) * ch;
            for (int c = 0; c < ch; c++)
            {
                float ym1 = data[b0 + c], y0 = data[b1 + c], y1 = data[b2 + c], y2 = data[b3 + c];
                float c1 = 0.5f * (y1 - ym1);
                float c2 = ym1 - 2.5f * y0 + 2f * y1 - 0.5f * y2;
                float c3 = 0.5f * (y2 - ym1) + 1.5f * (y0 - y1);
                _srcFrame[c] = ((c3 * t + c2) * t + c1) * t + y0;
            }
            if (weights == null) _matrix.Apply(_srcFrame, dFrame);
            else
            {
                // one side of the music on every speaker of this device
                float m = 0;
                for (int c = 0; c < ch; c++) m += weights[c] * _srcFrame[c];
                for (int d = 0; d < dch; d++) dFrame[d] = _dstIsLfe[d] ? 0f : m;
            }
            dFrame.CopyTo(out_.Slice(f * dch, dch));
            pos += step;
            produced++;
        }
        ReadPos = pos;

        _gain.Apply(out_.Slice(0, produced * dch), dch, targetGain);
        if (produced < frames) _gain.Current = 0f;
        Probe?.Apply(out_, produced, dch, pos0, step);

        float peak = 0;
        var o = out_.Slice(0, produced * dch);
        for (int k = 0; k < o.Length; k++) { float a = Math.Abs(o[k]); if (a > peak) peak = a; }
        LastPeak = peak;
        return produced;
    }
}
