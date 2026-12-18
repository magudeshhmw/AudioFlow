using System.Buffers.Binary;

namespace AudioFlow.Core.Network;

/// <summary>
/// One packet of phone audio (protocol/AUDIO.md): 16-byte header, then interleaved 16-bit little-endian PCM.
/// Header: "AFA1" | sequence u32 | sample rate u32 | channels u8 | format u8 (1 = s16le) | reserved u16.
/// </summary>
public readonly record struct PhoneAudioPacket(uint Sequence, int SampleRate, int Channels, ReadOnlyMemory<byte> Pcm)
{
    public const int HeaderBytes = 16;
    public int Frames => Pcm.Length / (2 * Channels);

    public static bool TryParse(ReadOnlyMemory<byte> data, out PhoneAudioPacket p)
    {
        p = default;
        var s = data.Span;
        if (s.Length < HeaderBytes || s[0] != 'A' || s[1] != 'F' || s[2] != 'A' || s[3] != '1') return false;
        uint seq = BinaryPrimitives.ReadUInt32LittleEndian(s[4..]);
        uint rate = BinaryPrimitives.ReadUInt32LittleEndian(s[8..]);
        int ch = s[12], fmt = s[13];
        if (fmt != 1 || ch is < 1 or > 2 || rate is < 8000 or > 192000) return false;
        int pcm = s.Length - HeaderBytes;
        if (pcm <= 0 || pcm % (2 * ch) != 0) return false;
        p = new PhoneAudioPacket(seq, (int)rate, ch, data[HeaderBytes..]);
        return true;
    }

    public static byte[] Build(uint seq, int rate, int channels, ReadOnlySpan<short> samples)
    {
        var b = new byte[HeaderBytes + samples.Length * 2];
        b[0] = (byte)'A'; b[1] = (byte)'F'; b[2] = (byte)'A'; b[3] = (byte)'1';
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), seq);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), (uint)rate);
        b[12] = (byte)channels; b[13] = 1;
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(HeaderBytes + i * 2), samples[i]);
        return b;
    }
}
