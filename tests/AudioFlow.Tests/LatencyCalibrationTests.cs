using AudioFlow.Core.Calibration;
using AudioFlow.Core.Dsp;

namespace AudioFlow.Tests;

[TestClass]
public sealed class LatencyCalibrationTests
{
    private const int Rate = 48000;

    /// <summary>A fake microphone recording: each device's chirps land at T + slot·S + its latency, with room noise and an echo.</summary>
    private static float[] Recording(double[] latencyMs, int rounds, double noise, double[] gains, int seed = 1)
    {
        var rnd = new Random(seed);
        var chirp = Chirp.Generate(Rate);
        int n = latencyMs.Length, slots = n * rounds;
        var mic = new float[(int)((0.4 + slots * LatencyAnalysis.SlotSeconds + 1.2) * Rate)];
        for (int i = 0; i < mic.Length; i++) mic[i] = (float)((rnd.NextDouble() * 2 - 1) * noise);
        double t0 = 0.37;
        for (int k = 0; k < slots; k++)
        {
            int d = k % n;
            int at = (int)Math.Round((t0 + k * LatencyAnalysis.SlotSeconds + latencyMs[d] / 1000) * Rate);
            for (int i = 0; i < chirp.Length; i++)
            {
                mic[at + i] += (float)(chirp[i] * gains[d]);
                int echo = at + i + (int)(0.011 * Rate); // a wall reflection 11 ms later, weaker
                if (echo < mic.Length) mic[echo] += (float)(chirp[i] * gains[d] * 0.35);
            }
        }
        return mic;
    }

    [TestMethod]
    public void FindsEachDevicesOffset_ToWithinAFractionOfAMillisecond()
    {
        double[] lat = [40, 230, 185.5];   // wired, Bluetooth, Bluetooth
        var mic = Recording(lat, 2, 0.02, [0.5, 0.2, 0.3]);
        var r = LatencyAnalysis.Analyze(mic, Rate, 3, 2);
        Assert.IsTrue(r.Ok, r.Message);
        Assert.AreEqual(0, r.Devices[0].RelativeMs, 0.2);
        Assert.AreEqual(190, r.Devices[1].RelativeMs, 0.2);
        Assert.AreEqual(145.5, r.Devices[2].RelativeMs, 0.2);
        Assert.IsTrue(r.Devices.All(d => d.Heard && d.SpreadMs < 0.1));
    }

    [TestMethod]
    public void DeviceTheMicCantHear_IsReported_AndOthersStillMeasured()
    {
        var mic = Recording([10, 200, 90], 2, 0.05, [0.5, 0.0, 0.4]);
        var r = LatencyAnalysis.Analyze(mic, Rate, 3, 2);
        Assert.IsTrue(r.Ok, r.Message);
        Assert.IsFalse(r.Devices[1].Heard);
        Assert.AreEqual(80, r.Devices[2].RelativeMs - r.Devices[0].RelativeMs, 0.2);
        StringAssert.Contains(r.Message, "2 of 3");
    }

    [TestMethod]
    public void SilentRoom_FailsHonestly()
    {
        var mic = Recording([10, 200], 2, 0.05, [0, 0]);
        var r = LatencyAnalysis.Analyze(mic, Rate, 2, 2);
        Assert.IsFalse(r.Ok);
    }

    [TestMethod]
    public void AlignedDelays_DelayTheEarlyDevices_AndKeepTheLatestAtItsDelay()
    {
        // device 0 sounds 190 ms before device 1 and 145 ms before device 2 (all at delay 0)
        var d = LatencyAnalysis.AlignedDelays([0, 0, 0], [0, 190, 45]);
        CollectionAssert.AreEqual(new int?[] { 190, 0, 145 }, d);
        // measuring again after applying: everything arrives together, delays stay
        CollectionAssert.AreEqual(new int?[] { 190, 0, 145 }, LatencyAnalysis.AlignedDelays([190, 0, 145], [0, 0.3, 0]));
        // a device that wasn't heard keeps no new value
        Assert.IsNull(LatencyAnalysis.AlignedDelays([0, 50], [0, null])[1]);
    }

    [TestMethod]
    public void ProbeLandsAtTheSameSourcePosition_WhateverTheReadRate()
    {
        var sig = new float[100];
        for (int i = 0; i < sig.Length; i++) sig[i] = 1;
        var plan = new ProbePlan([1000], sig, 0.5f, 900, 1200);
        foreach (double step in new[] { 1.0, 0.9998, 1.0002 })
        {
            var buf = new float[2 * 400];
            for (int i = 0; i < buf.Length; i++) buf[i] = 0.25f;   // music
            plan.Apply(buf, 400, 2, 850, step);                     // frames cover source 850 … ~1250
            int firstProbe = Array.FindIndex(buf, v => v > 0.4f) / 2;
            Assert.AreEqual(1000, 850 + firstProbe * step, 1.01, $"step {step}");
            Assert.AreEqual(0.25f, buf[0]);                          // before the mute window: music untouched
            Assert.AreEqual(0f, buf[2 * (int)((950 - 850) / step)]); // muted, no probe yet
        }
    }
}
