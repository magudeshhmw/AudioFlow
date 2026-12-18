using System.Runtime.InteropServices;

namespace AudioFlow.Core.Interop;

public enum SampleType { Float, Pcm }

/// <summary>Managed description of a WAVEFORMATEX / WAVEFORMATEXTENSIBLE.</summary>
public sealed record AudioFormat(int SampleRate, int Channels, int BitsPerSample, int ValidBitsPerSample,
    int BlockAlign, uint ChannelMask, SampleType SampleType)
{
    private const ushort WAVE_FORMAT_PCM = 1, WAVE_FORMAT_IEEE_FLOAT = 3, WAVE_FORMAT_EXTENSIBLE = 0xFFFE;
    private static readonly Guid SubtypePcm = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid SubtypeFloat = new("00000003-0000-0010-8000-00aa00389b71");

    public int BytesPerSample => BitsPerSample / 8;

    public bool IsSupportedByWriter =>
        (SampleType == SampleType.Float && BitsPerSample == 32) ||
        (SampleType == SampleType.Pcm && BitsPerSample is 16 or 24 or 32);

    public override string ToString() =>
        $"{SampleRate} Hz, {Channels} ch, {(SampleType == SampleType.Float ? "float" : "PCM")}{BitsPerSample}" +
        (ValidBitsPerSample != BitsPerSample ? $"({ValidBitsPerSample} valid)" : "") + $", mask 0x{ChannelMask:X}";

    public static uint DefaultMask(int channels) => channels switch
    {
        1 => 0x4,      // FC
        2 => 0x3,      // FL FR
        3 => 0x7,
        4 => 0x33,     // FL FR BL BR
        5 => 0x37,
        6 => 0x3F,     // 5.1
        8 => 0x63F,    // 7.1 (FL FR FC LFE BL BR SL SR)
        _ => 0
    };

    public static AudioFormat FromPointer(IntPtr p)
    {
        ushort tag = (ushort)Marshal.ReadInt16(p, 0);
        int ch = (ushort)Marshal.ReadInt16(p, 2);
        int rate = Marshal.ReadInt32(p, 4);
        int blockAlign = (ushort)Marshal.ReadInt16(p, 12);
        int bits = (ushort)Marshal.ReadInt16(p, 14);
        int cbSize = (ushort)Marshal.ReadInt16(p, 16);
        int valid = bits;
        uint mask = DefaultMask(ch);
        SampleType type;
        if (tag == WAVE_FORMAT_EXTENSIBLE && cbSize >= 22)
        {
            valid = (ushort)Marshal.ReadInt16(p, 18);
            mask = (uint)Marshal.ReadInt32(p, 20);
            var sub = Marshal.PtrToStructure<Guid>(p + 24);
            type = sub == SubtypeFloat ? SampleType.Float : sub == SubtypePcm ? SampleType.Pcm
                : throw new NotSupportedException($"Unsupported sub-format {sub}");
            if (valid == 0) valid = bits;
        }
        else if (tag == WAVE_FORMAT_IEEE_FLOAT) type = SampleType.Float;
        else if (tag == WAVE_FORMAT_PCM) type = SampleType.Pcm;
        else throw new NotSupportedException($"Unsupported wave format tag 0x{tag:X}");
        return new AudioFormat(rate, ch, bits, valid, blockAlign, mask, type);
    }

    public static AudioFormat FromBytes(byte[] b)
    {
        var h = GCHandle.Alloc(b, GCHandleType.Pinned);
        try { return FromPointer(h.AddrOfPinnedObject()); } finally { h.Free(); }
    }

    /// <summary>Allocates a WAVEFORMATEXTENSIBLE with CoTaskMemAlloc. Caller frees with Marshal.FreeCoTaskMem.</summary>
    public IntPtr ToCoTaskMem()
    {
        IntPtr p = Marshal.AllocCoTaskMem(40);
        Marshal.WriteInt16(p, 0, unchecked((short)WAVE_FORMAT_EXTENSIBLE));
        Marshal.WriteInt16(p, 2, (short)Channels);
        Marshal.WriteInt32(p, 4, SampleRate);
        Marshal.WriteInt32(p, 8, SampleRate * BlockAlign);
        Marshal.WriteInt16(p, 12, (short)BlockAlign);
        Marshal.WriteInt16(p, 14, (short)BitsPerSample);
        Marshal.WriteInt16(p, 16, 22);
        Marshal.WriteInt16(p, 18, (short)ValidBitsPerSample);
        Marshal.WriteInt32(p, 20, (int)ChannelMask);
        Marshal.StructureToPtr(SampleType == SampleType.Float ? SubtypeFloat : SubtypePcm, p + 24, false);
        return p;
    }

    public static AudioFormat Float32(int rate, int channels) =>
        new(rate, channels, 32, 32, channels * 4, DefaultMask(channels), SampleType.Float);
}
