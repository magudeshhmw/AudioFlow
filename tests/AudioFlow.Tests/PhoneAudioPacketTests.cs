using AudioFlow.Core.Network;

namespace AudioFlow.Tests;

[TestClass]
public sealed class PhoneAudioPacketTests
{
    /// <summary>The exact bytes the Android app builds (mobile PcFinderTest.audioPacketLayout).</summary>
    private static readonly byte[] FromPhone =
    [
        (byte)'A', (byte)'F', (byte)'A', (byte)'1', 7, 0, 0, 0, 0x80, 0xBB, 0, 0, 2, 1, 0, 0,
        1, 0, 0xFE, 0xFF, 0x2C, 0x01, 0, 0,
    ];

    [TestMethod]
    public void ReadsWhatThePhoneSends()
    {
        Assert.IsTrue(PhoneAudioPacket.TryParse(FromPhone, out var p));
        Assert.AreEqual(7u, p.Sequence);
        Assert.AreEqual(48000, p.SampleRate);
        Assert.AreEqual(2, p.Channels);
        Assert.AreEqual(2, p.Frames);
        CollectionAssert.AreEqual(FromPhone, PhoneAudioPacket.Build(7, 48000, 2, [1, -2, 300, 0]));
    }

    [TestMethod]
    public void RejectsBrokenPackets()
    {
        Assert.IsFalse(PhoneAudioPacket.TryParse(FromPhone[..15], out _));               // short header
        Assert.IsFalse(PhoneAudioPacket.TryParse(FromPhone[..19], out _));               // half a frame
        var bad = (byte[])FromPhone.Clone(); bad[0] = (byte)'X';
        Assert.IsFalse(PhoneAudioPacket.TryParse(bad, out _));
        bad = (byte[])FromPhone.Clone(); bad[13] = 2;                                      // unknown format
        Assert.IsFalse(PhoneAudioPacket.TryParse(bad, out _));
        bad = (byte[])FromPhone.Clone(); bad[12] = 6;                                      // too many channels
        Assert.IsFalse(PhoneAudioPacket.TryParse(bad, out _));
    }
}
