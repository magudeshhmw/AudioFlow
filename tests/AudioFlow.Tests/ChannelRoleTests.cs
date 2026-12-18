using AudioFlow.Core.Dsp;
using AudioFlow.Core.Engine;

namespace AudioFlow.Tests;

[TestClass]
public sealed class ChannelRoleTests
{
    /// <summary>Music with a different tone on each side: left 0.4, right −0.2 (DC so the values are easy to check).</summary>
    private static SourceRingBuffer LeftRightRing(int channels = 2, uint mask = 0x3)
    {
        var ring = new SourceRingBuffer(48000, channels);
        var buf = new float[48000 * 2 * channels];
        var pos = ChannelMatrix.Positions(channels, mask);
        for (int i = 0; i < buf.Length; i++)
        {
            uint p = pos[i % channels];
            buf[i] = p == ChannelMatrix.FL ? 0.4f : p == ChannelMatrix.FR ? -0.2f : 0f;
        }
        ring.Write(buf);
        return ring;
    }

    private static float[] Play(ChannelRole role, int dstChannels, uint dstMask)
    {
        var reader = new ResamplingReader(LeftRightRing(), 48000, dstChannels, dstMask, 0x3) { Role = role };
        var dst = new float[4800 * dstChannels];
        reader.Render(dst, 4800, 0, 1.0, 1f, 0.01);
        reader.Render(dst, 4800, 0, 0.9, 1f, 0.01); // after the fade-in
        return dst;
    }

    [TestMethod]
    [DataRow(ChannelRole.Left, 0.4f, 0.4f)]   // a soundbar set to Left: both its speakers play the left side
    [DataRow(ChannelRole.Right, -0.2f, -0.2f)]
    [DataRow(ChannelRole.Center, 0.1f, 0.1f)] // (0.4 + −0.2) / 2
    [DataRow(ChannelRole.Stereo, 0.4f, -0.2f)]
    public void StereoDevice_PlaysTheChosenSideOnBothSpeakers(ChannelRole role, float left, float right)
    {
        var d = Play(role, 2, 0x3);
        Assert.AreEqual(left, d[^2], 0.001f);
        Assert.AreEqual(right, d[^1], 0.001f);
    }

    [TestMethod]
    public void SurroundDevice_SetToRight_PlaysRightEverywhereExceptSubwoofer()
    {
        var d = Play(ChannelRole.Right, 6, 0x3F); // 5.1: FL FR FC LFE BL BR
        var last = d.AsSpan(d.Length - 6);
        Assert.AreEqual(-0.2f, last[0], 0.001f);
        Assert.AreEqual(-0.2f, last[1], 0.001f);
        Assert.AreEqual(-0.2f, last[2], 0.001f);
        Assert.AreEqual(0f, last[3], 0.001f);
        Assert.AreEqual(-0.2f, last[5], 0.001f);
    }

    [TestMethod]
    public void RoleCanChangeWhilePlaying()
    {
        var reader = new ResamplingReader(LeftRightRing(), 48000, 2, 0x3, 0x3);
        var dst = new float[4800 * 2];
        reader.Render(dst, 4800, 0, 1.0, 1f, 0.01);
        reader.Render(dst, 4800, 0, 0.9, 1f, 0.01);
        Assert.AreEqual(-0.2f, dst[^1], 0.001f);
        reader.Role = ChannelRole.Left;
        reader.Render(dst, 4800, 0, 0.8, 1f, 0.01);
        Assert.AreEqual(0.4f, dst[^1], 0.001f);
    }
}
