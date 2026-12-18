using AudioFlow.Core.Devices;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Engine;
using AudioFlow.Core.Interop;
using AudioFlow.Core.Settings;

namespace AudioFlow.Tests;

[TestClass]
public class RingBufferTests
{
    [TestMethod]
    public void WriteWrapsAndPreservesData()
    {
        var ring = new SourceRingBuffer(1000, 2, seconds: 1); // capacity 1024
        Assert.AreEqual(1024, ring.CapacityFrames);
        var block = new float[300 * 2];
        long frame = 0;
        for (int b = 0; b < 10; b++)
        {
            for (int i = 0; i < 300; i++) { block[i * 2] = frame + i; block[i * 2 + 1] = -(frame + i); }
            ring.Write(block);
            frame += 300;
        }
        Assert.AreEqual(3000, ring.WritePos);
        for (long f = ring.WritePos - 900; f < ring.WritePos; f++)
        {
            Assert.AreEqual(f, ring[f, 0]);
            Assert.AreEqual(-f, ring[f, 1]);
        }
    }

    [TestMethod]
    public void OldestReadableRespectsGuard()
    {
        var ring = new SourceRingBuffer(48000, 2);
        Assert.AreEqual(0, ring.OldestReadable(1000));
        long w = ring.CapacityFrames * 3L;
        Assert.AreEqual(w - ring.CapacityFrames + ring.GuardFrames, ring.OldestReadable(w));
    }
}

[TestClass]
public class ChannelMatrixTests
{
    [TestMethod]
    public void StereoToStereoIsIdentity()
    {
        var m = new ChannelMatrix(2, 0x3, 2, 0x3);
        Assert.IsTrue(m.IsIdentity);
    }

    [TestMethod]
    public void StereoToMonoAverages()
    {
        var m = new ChannelMatrix(2, 0x3, 1, 0x4);
        var dst = new float[1];
        m.Apply(new[] { 1f, 0f }, dst);
        Assert.AreEqual(0.5f, dst[0], 1e-6);
    }

    [TestMethod]
    public void MonoToStereoDuplicates()
    {
        var m = new ChannelMatrix(1, 0x4, 2, 0x3);
        var dst = new float[2];
        m.Apply(new[] { 0.7f }, dst);
        CollectionAssert.AreEqual(new[] { 0.7f, 0.7f }, dst);
    }

    [TestMethod]
    public void StereoTo51GoesToFrontPairOnly()
    {
        var m = new ChannelMatrix(2, 0x3, 6, 0x3F);
        var dst = new float[6];
        m.Apply(new[] { 0.25f, -0.5f }, dst);
        CollectionAssert.AreEqual(new[] { 0.25f, -0.5f, 0, 0, 0, 0 }, dst);
    }

    [TestMethod]
    public void FivePointOneDownmixFoldsCentreAndSurrounds()
    {
        var m = new ChannelMatrix(6, 0x3F, 2, 0x3);
        var dst = new float[2];
        m.Apply(new[] { 0f, 0f, 1f, 0f, 0f, 0f }, dst); // centre only
        Assert.AreEqual(dst[0], dst[1], 1e-6);
        Assert.IsTrue(dst[0] > 0.4f && dst[0] < 0.75f, $"centre coefficient {dst[0]}");
        m.Apply(new[] { 0f, 0f, 0f, 1f, 0f, 0f }, dst); // LFE dropped
        Assert.AreEqual(0f, dst[0]);
        m.Apply(new[] { 0f, 0f, 0f, 0f, 1f, 0f }, dst); // back-left → left only
        Assert.IsTrue(dst[0] > 0 && dst[1] == 0);
    }

    [TestMethod]
    public void MissingMaskFallsBackToStandardOrder()
    {
        var p = ChannelMatrix.Positions(2, 0);
        CollectionAssert.AreEqual(new[] { ChannelMatrix.FL, ChannelMatrix.FR }, p);
    }
}

[TestClass]
public class GainTests
{
    [TestMethod]
    public void MasterAndDeviceAreIndependentAndMultiply()
    {
        Assert.AreEqual(1f, GainModel.Effective(1f, false, 1f, false));
        Assert.AreEqual(0.25f, GainModel.Effective(0.5f, false, 1f, false), 1e-6);
        Assert.AreEqual(0.0625f, GainModel.Effective(0.5f, false, 0.5f, false), 1e-6);
        Assert.AreEqual(0f, GainModel.Effective(1f, true, 1f, false));
        Assert.AreEqual(0f, GainModel.Effective(1f, false, 1f, true));
        Assert.AreEqual(0f, GainModel.Effective(1f, false, 1f, false, enabled: false));
        Assert.AreEqual(1f, GainModel.Effective(2f, false, 1f, false), "never boosts above unity");
    }

    [TestMethod]
    public void RampHasNoLargeSteps()
    {
        var buf = Enumerable.Repeat(1f, 480 * 2).ToArray();
        var ramp = new GainRamp { Current = 0f };
        ramp.Apply(buf, 2, 1f);
        float maxStep = 0;
        for (int i = 2; i < buf.Length; i += 2) maxStep = Math.Max(maxStep, Math.Abs(buf[i] - buf[i - 2]));
        Assert.IsTrue(maxStep <= 1f / 480 + 1e-6, $"step {maxStep}");
        Assert.AreEqual(1f, buf[^1], 1e-5);
        Assert.AreEqual(1f, ramp.Current);
    }
}

[TestClass]
public class SampleConverterTests
{
    private static unsafe float[] RoundTrip(AudioFormat fmt, float[] input)
    {
        var bytes = new byte[input.Length * fmt.BytesPerSample];
        var output = new float[input.Length];
        fixed (byte* p = bytes)
        {
            SampleConverter.FromFloat(input, (IntPtr)p, fmt);
            SampleConverter.ToFloat((IntPtr)p, fmt, input.Length / fmt.Channels, output);
        }
        return output;
    }

    [TestMethod]
    [DataRow(16, 1e-4)]
    [DataRow(24, 1e-6)]
    [DataRow(32, 1e-7)]
    public void PcmRoundTripAndClip(int bits, double tol)
    {
        var fmt = new AudioFormat(48000, 2, bits, bits, 2 * bits / 8, 3, SampleType.Pcm);
        var input = new[] { 0f, 0.5f, -0.5f, 0.999f, 1.5f, -1.5f };
        var output = RoundTrip(fmt, input);
        for (int i = 0; i < 4; i++) Assert.AreEqual(input[i], output[i], tol * 2 + 1e-4);
        Assert.IsTrue(output[4] <= 1f && output[4] > 0.99f);
        Assert.IsTrue(output[5] >= -1.0001f && output[5] < -0.99f);
    }

    [TestMethod]
    public void FloatClips()
    {
        var output = RoundTrip(AudioFormat.Float32(48000, 2), new[] { 2f, -2f });
        CollectionAssert.AreEqual(new[] { 1f, -1f }, output);
    }
}

[TestClass]
public class ResamplerTests
{
    private static SourceRingBuffer SineRing(int rate, double hz, double seconds, int channels = 2)
    {
        var ring = new SourceRingBuffer(rate, channels);
        int n = (int)(rate * seconds);
        var buf = new float[n * channels];
        for (int i = 0; i < n; i++)
            for (int c = 0; c < channels; c++) buf[i * channels + c] = (float)(0.5 * Math.Sin(2 * Math.PI * hz * i / rate));
        ring.Write(buf);
        return ring;
    }

    private static double Frequency(float[] interleaved, int channels, int rate)
    {
        int crossings = 0; int frames = interleaved.Length / channels;
        for (int i = 1; i < frames; i++)
            if ((interleaved[(i - 1) * channels] < 0) != (interleaved[i * channels] < 0)) crossings++;
        return crossings / 2.0 / ((double)frames / rate);
    }

    [TestMethod]
    [DataRow(48000, 48000)]
    [DataRow(48000, 44100)]
    [DataRow(44100, 48000)]
    [DataRow(48000, 96000)]
    [DataRow(48000, 16000)]
    public void PreservesPitchAcrossRates(int srcRate, int dstRate)
    {
        var ring = SineRing(srcRate, 1000, 2.5);
        var reader = new ResamplingReader(ring, dstRate, 2, 0x3, 0x3);
        int frames = dstRate / 2;
        var dst = new float[frames * 2];
        // Target delay = 1 s of buffered source; gain 1; first call resyncs then ramps in.
        reader.Render(dst, frames, 0, 1.0, 1f, 0.01);
        reader.Render(dst, frames, 0, 1.0 - 0.5, 1f, 0.01);
        Assert.AreEqual(1000, Frequency(dst, 2, dstRate), 2.0);
        Assert.IsTrue(dst.All(float.IsFinite));
        float peak = dst.Max(Math.Abs);
        Assert.AreEqual(0.5f, peak, 0.02f);
    }

    [TestMethod]
    public void UnderrunProducesSilenceAndCounts()
    {
        var ring = SineRing(48000, 440, 0.05);
        var reader = new ResamplingReader(ring, 48000, 2, 0x3, 0x3);
        var dst = new float[48000 * 2];
        int produced = reader.Render(dst, 48000, 0, 0.02, 1f, 0.01);
        Assert.IsTrue(produced < 48000);
        Assert.AreEqual(1, reader.Underruns);
        Assert.IsTrue(dst.Skip(produced * 2).All(v => v == 0f));
    }
}

[TestClass]
public class DriftLoopTests
{
    /// <summary>
    /// Simulates a source clock and a destination clock running at a different true rate (drift),
    /// with realistic packet granularity (10 ms capture packets, 10 ms render periods, 40 ms device buffer).
    /// The controller must lock the delay to target without hard resyncs and estimate the drift.
    /// </summary>
    [TestMethod]
    [DataRow(300.0)]
    [DataRow(-300.0)]
    [DataRow(1000.0)]
    [DataRow(0.0)]
    public void LocksToTargetUnderClockDrift(double ppm)
    {
        const int srcRate = 48000, dstRate = 44100;
        double target = 0.080;
        var ring = new SourceRingBuffer(srcRate, 2);
        var reader = new ResamplingReader(ring, dstRate, 2, 0x3, 0x3);
        double dstTrueRate = dstRate * (1 + ppm * 1e-6); // device consumes faster/slower than nominal
        var packet = new float[480 * 2];
        int bufferFrames = dstRate * 40 / 1000;
        var dst = new float[bufferFrames * 2];
        double deviceFill = 0;      // frames in device buffer
        double t = 0, nextCapture = 0, nextRender = 0;
        int sampleIdx = 0;
        var errors = new List<double>();
        for (int step = 0; step < 120_000; step++) // 120 s at 1 ms steps
        {
            t = step / 1000.0;
            while (t >= nextCapture)
            {
                for (int i = 0; i < 480; i++) { float v = (float)Math.Sin(sampleIdx++ * 0.05); packet[2 * i] = v; packet[2 * i + 1] = v; }
                ring.Write(packet);
                nextCapture += 0.010;
            }
            deviceFill = Math.Max(0, deviceFill - dstTrueRate / 1000.0); // device drains continuously
            if (t >= nextRender)
            {
                int avail = bufferFrames - (int)deviceFill;
                if (avail > 0)
                {
                    reader.Render(dst, avail, deviceFill / dstRate, target, 1f, 0.010);
                    deviceFill += avail;
                }
                nextRender += 0.010;
                if (t > 60) errors.Add(reader.LastDelaySeconds - target);
            }
        }
        long resyncs = reader.Resyncs;
        double meanErrMs = errors.Average() * 1000;
        Console.WriteLine($"ppm {ppm}: resyncs {resyncs}, underruns {reader.Underruns}, mean err {meanErrMs:0.00} ms, est drift {reader.Controller.DriftPpm:0} ppm");
        Assert.AreEqual(0, reader.Underruns, "no underruns after start");
        Assert.AreEqual(0, resyncs, "no hard resyncs needed for drift");
        Assert.AreEqual(0, meanErrMs, 5.0, "delay locked to target ±5 ms");
        // DriftPpm is the source clock relative to the device: a device that runs fast reads as negative.
        Assert.AreEqual(-ppm, reader.Controller.DriftPpm, Math.Max(60, Math.Abs(ppm) * 0.2), "drift estimate");
    }
}

[TestClass]
public class RecoveryTests
{
    [TestMethod]
    public void RecoversAfterSourceStall()
    {
        const int rate = 48000;
        var ring = new SourceRingBuffer(rate, 2);
        var reader = new ResamplingReader(ring, rate, 2, 0x3, 0x3);
        var packet = new float[480 * 2];
        Array.Fill(packet, 0.1f);
        var dst = new float[480 * 2];
        int afterStallProduced = 0;
        for (int ms = 0; ms < 20_000; ms += 10)
        {
            bool stalled = ms is >= 8000 and < 8300;     // capture delivers nothing for 300 ms
            if (!stalled) ring.Write(packet);
            int p = reader.Render(dst, 480, 0.02, 0.08, 1f, 0.01);
            if (ms > 9000) afterStallProduced += p;
        }
        Console.WriteLine($"underruns {reader.Underruns}, resyncs {reader.Resyncs}");
        Assert.IsTrue(reader.Underruns >= 1, "stall must be detected");
        Assert.IsTrue(reader.Resyncs <= 3, $"bounded recovery, got {reader.Resyncs}");
        Assert.AreEqual((20_000 - 9010) / 10 * 480, afterStallProduced, "steady output after recovery");
    }
}

[TestClass]
public class ClassifierTests
{
    [TestMethod]
    public void ClassifiesRealPaths()
    {
        Assert.AreEqual(DeviceKind.Bluetooth, DeviceClassifier.Classify(
            @"{2}.\\?\bthenum#{0000110b-0000-1000-8000-00805f9b34fb}_vid&000105d6_pid&000a#7&c9ffd10&0&6e3653882aab_c00000000#{6994ad04-93ef-11d0-a3cc-00a0c9223196}\src",
            "Rockerz 421", "Headphones (Rockerz 421)", FormFactor.Headphones));
        Assert.AreEqual(DeviceKind.BluetoothHandsFree, DeviceClassifier.Classify(@"{2}.\\?\bthhfenum#bthhfpaudio#...", "X", "Headset (X Hands-Free)", FormFactor.Headset));
        Assert.AreEqual(DeviceKind.BuiltIn, DeviceClassifier.Classify(
            @"{2}.\\?\intelaudio#func_01&ven_10ec&dev_0245#{6994ad04}\rearlineouttoposst", "Realtek(R) Audio", "Speaker (Realtek(R) Audio)", FormFactor.Speakers));
        Assert.AreEqual(DeviceKind.Wired, DeviceClassifier.Classify(
            @"{2}.\\?\intelaudio#func_01&ven_10ec#x\rearlineouttoposst3", "Realtek(R) Audio", "Headphone (Realtek(R) Audio)", FormFactor.Headphones));
        Assert.AreEqual(DeviceKind.Hdmi, DeviceClassifier.Classify(@"{2}.\\?\hdaudio#func_01&ven_10de&dev_009f#x", "NVIDIA High Definition Audio", "LG TV (NVIDIA High Definition Audio)", FormFactor.DigitalAudioDisplayDevice));
        Assert.AreEqual(DeviceKind.Usb, DeviceClassifier.Classify(@"{2}.\\?\usb#vid_046d&pid_0a44&mi_00#x", "Logitech USB Headset", "Speakers (Logitech USB Headset)", FormFactor.Headset));
        Assert.AreEqual(DeviceKind.BluetoothLE, DeviceClassifier.Classify(@"{2}.\\?\bthledevice#{...}", "Buds", "Headphones (Buds)", FormFactor.Headphones));
    }
}

[TestClass]
public class SettingsTests
{
    [TestMethod]
    public void RoundTripAndCorruptRecovery()
    {
        string dir = Path.Combine(Path.GetTempPath(), "aftest-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "settings.json");
        var s = new AppSettings { Theme = "Dark", BaseLatencyMs = 120, SourceMode = SourceMode.SpecificDevice, SourceDeviceId = "abc" };
        s.Outputs.Add(new OutputSetting { Id = "id1", Name = "Speaker", Volume = 0.3f, DelayMs = 150, Muted = true });
        SettingsStore.Save(s, path);
        var r = SettingsStore.Load(path);
        Assert.AreEqual("Dark", r.Theme);
        Assert.AreEqual(SourceMode.SpecificDevice, r.SourceMode);
        Assert.AreEqual(0.3f, r.Outputs[0].Volume);
        Assert.AreEqual(150, r.Outputs[0].DelayMs);
        Assert.IsTrue(r.Outputs[0].Muted);

        File.WriteAllText(path, "{ not json");
        var d = SettingsStore.Load(path);
        Assert.AreEqual("Light", d.Theme);
        Assert.IsTrue(File.Exists(path + ".corrupt"));
        Assert.AreEqual(new AppSettings().BaseLatencyMs, SettingsStore.Load(Path.Combine(dir, "missing.json")).BaseLatencyMs);
        Directory.Delete(dir, true);
    }
}

[TestClass]
public class OutputControlTests
{
    [TestMethod]
    public void ClampsValues()
    {
        var c = new OutputControl { DeviceId = "x" };
        c.Volume = 3; Assert.AreEqual(1f, c.Volume);
        c.Volume = -1; Assert.AreEqual(0f, c.Volume);
        c.DelayMs = 99999; Assert.AreEqual(1500, c.DelayMs);
        var p = new EngineParameters { BaseLatencyMs = 5 };
        Assert.AreEqual(30, p.BaseLatencyMs);
    }
}
