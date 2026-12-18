using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Dsp;

/// <summary>Conversion between device sample formats and internal float32.</summary>
public static unsafe class SampleConverter
{
    /// <summary>Reads <paramref name="frames"/> device frames at <paramref name="src"/> into interleaved float.</summary>
    public static void ToFloat(IntPtr src, AudioFormat fmt, int frames, Span<float> dst)
    {
        int n = frames * fmt.Channels;
        byte* p = (byte*)src;
        if (fmt.SampleType == SampleType.Float && fmt.BitsPerSample == 32)
        {
            new ReadOnlySpan<float>(p, n).CopyTo(dst);
            return;
        }
        switch (fmt.BitsPerSample)
        {
            case 16:
                { short* s = (short*)p; for (int i = 0; i < n; i++) dst[i] = s[i] * (1f / 32768f); break; }
            case 24:
                for (int i = 0; i < n; i++)
                {
                    int v = p[i * 3] | (p[i * 3 + 1] << 8) | ((sbyte)p[i * 3 + 2] << 16);
                    dst[i] = v * (1f / 8388608f);
                }
                break;
            case 32:
                { int* s = (int*)p; for (int i = 0; i < n; i++) dst[i] = s[i] * (1f / 2147483648f); break; }
            default:
                throw new NotSupportedException("Unsupported capture format " + fmt);
        }
    }

    /// <summary>Writes interleaved float (already in destination channel layout) into a device buffer.</summary>
    public static void FromFloat(ReadOnlySpan<float> src, IntPtr dst, AudioFormat fmt)
    {
        int n = src.Length;
        byte* p = (byte*)dst;
        if (fmt.SampleType == SampleType.Float && fmt.BitsPerSample == 32)
        {
            var d = new Span<float>(p, n);
            for (int i = 0; i < n; i++)
            {
                float v = src[i];
                d[i] = v > 1f ? 1f : v < -1f ? -1f : v;
            }
            return;
        }
        switch (fmt.BitsPerSample)
        {
            case 16:
                {
                    short* d = (short*)p;
                    for (int i = 0; i < n; i++) d[i] = (short)Math.Clamp((int)MathF.Round(src[i] * 32767f), -32768, 32767);
                    break;
                }
            case 24:
                for (int i = 0; i < n; i++)
                {
                    int v = Math.Clamp((int)MathF.Round(src[i] * 8388607f), -8388608, 8388607);
                    p[i * 3] = (byte)v; p[i * 3 + 1] = (byte)(v >> 8); p[i * 3 + 2] = (byte)(v >> 16);
                }
                break;
            case 32:
                {
                    int* d = (int*)p;
                    for (int i = 0; i < n; i++)
                    {
                        double v = Math.Clamp((double)src[i], -1.0, 1.0) * 2147483647.0;
                        d[i] = (int)Math.Round(v);
                    }
                    break;
                }
            default:
                throw new NotSupportedException("Unsupported render format " + fmt);
        }
    }
}
