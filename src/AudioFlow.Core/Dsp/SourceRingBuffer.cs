namespace AudioFlow.Core.Dsp;

/// <summary>
/// Single-writer / multi-reader ring of interleaved float frames with a monotonically increasing
/// 64-bit write position. Readers keep their own cursors and must stay inside
/// [WritePos - Capacity + Guard, WritePos). Lock-free: the writer publishes WritePos after copying.
/// </summary>
public sealed class SourceRingBuffer
{
    private readonly float[] _data;
    private readonly long _mask;
    private long _writePos;

    public int Channels { get; }
    public int SampleRate { get; }
    public int CapacityFrames { get; }
    /// <summary>Frames that readers must keep away from the oldest data (covers one in-flight writer block).</summary>
    public int GuardFrames { get; }

    public SourceRingBuffer(int sampleRate, int channels, double seconds = 3.0)
    {
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        SampleRate = sampleRate;
        Channels = channels;
        int cap = 1;
        while (cap < sampleRate * seconds) cap <<= 1;
        CapacityFrames = cap;
        GuardFrames = Math.Max(sampleRate / 5, 4096); // 200 ms
        _mask = cap - 1;
        _data = new float[(long)cap * channels];
    }

    public long WritePos => Volatile.Read(ref _writePos);

    /// <summary>Oldest frame a reader may safely access.</summary>
    public long OldestReadable(long writePos) => Math.Max(0, writePos - CapacityFrames + GuardFrames);

    public void Write(ReadOnlySpan<float> interleaved)
    {
        int frames = interleaved.Length / Channels;
        long pos = _writePos;
        int offset = 0;
        while (offset < frames)
        {
            int idx = (int)((pos + offset) & _mask);
            int n = Math.Min(frames - offset, CapacityFrames - idx);
            interleaved.Slice(offset * Channels, n * Channels).CopyTo(_data.AsSpan(idx * Channels, n * Channels));
            offset += n;
        }
        Volatile.Write(ref _writePos, pos + frames);
    }

    public void WriteSilence(int frames)
    {
        long pos = _writePos;
        int offset = 0;
        while (offset < frames)
        {
            int idx = (int)((pos + offset) & _mask);
            int n = Math.Min(frames - offset, CapacityFrames - idx);
            _data.AsSpan(idx * Channels, n * Channels).Clear();
            offset += n;
        }
        Volatile.Write(ref _writePos, pos + frames);
    }

    /// <summary>Sample of frame <paramref name="frame"/> (absolute position), channel <paramref name="ch"/>.</summary>
    public float this[long frame, int ch]
    {
        get => _data[(frame & _mask) * Channels + ch];
    }

    /// <summary>Direct access for the resampler hot loop.</summary>
    internal float[] RawData => _data;
    internal long Mask => _mask;
}
