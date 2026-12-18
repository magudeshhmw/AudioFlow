using AudioFlow.Core.Devices;
using AudioFlow.Core.Dsp;

namespace AudioFlow.Tests;

[TestClass]
public class EqualizerTests
{
    private static float[] Sine(double f, int fs, int frames, int ch = 2, float amp = 0.5f)
    {
        var x = new float[frames * ch];
        for (int i = 0; i < frames; i++)
            for (int c = 0; c < ch; c++) x[i * ch + c] = (float)(amp * Math.Sin(2 * Math.PI * f * i / fs));
        return x;
    }

    private static double RmsDb(float[] x, int skip)
    {
        double s = 0; int n = 0;
        for (int i = skip; i < x.Length; i++) { s += x[i] * x[i]; n++; }
        return 10 * Math.Log10(s / n);
    }

    private static double GainAt(EqualizerSettings eq, double f, int fs = 48000)
    {
        var p = new EqualizerProcessor(fs, 2);
        var x = Sine(f, fs, fs / 2);
        double before = RmsDb(x, x.Length / 2);
        p.Process(x, eq);
        return RmsDb(x, x.Length / 2) - before;
    }

    [TestMethod]
    public void FlatOrDisabledIsBitExact()
    {
        var x = Sine(1000, 48000, 4800);
        var y = (float[])x.Clone();
        new EqualizerProcessor(48000, 2).Process(y, EqualizerSettings.Flat);
        CollectionAssert.AreEqual(x, y);
        var disabled = EqualizerSettings.FromPreset("Rock") with { Enabled = false };
        new EqualizerProcessor(48000, 2).Process(y, disabled);
        CollectionAssert.AreEqual(x, y);
    }

    [TestMethod]
    public void BoostedBandIsLouderThanOthersAndNeverAboveUnity()
    {
        var gains = new float[10]; gains[4] = 9; // +9 dB at 1 kHz
        var eq = new EqualizerSettings { Enabled = true, GainsDb = gains };
        double at1k = GainAt(eq, 1000), at60 = GainAt(eq, 60), at12k = GainAt(eq, 12000);
        Assert.IsTrue(at1k - at60 > 7.5, $"1 kHz should be ~9 dB above 60 Hz (got {at1k - at60:0.0})");
        Assert.IsTrue(at1k - at12k > 7.5, $"1 kHz should be ~9 dB above 12 kHz (got {at1k - at12k:0.0})");
        Assert.IsTrue(at1k <= 0.3, $"auto pre-gain must prevent boost above unity (got {at1k:0.0} dB)");
    }

    [TestMethod]
    public void CutBandIsAttenuated()
    {
        var gains = new float[10]; gains[5] = -12; // −12 dB at 3 kHz
        double g = GainAt(new EqualizerSettings { Enabled = true, GainsDb = gains }, 3000);
        Assert.IsTrue(g < -10, $"expected about −12 dB, got {g:0.0}");
    }

    [TestMethod]
    public void BassBoostLiftsLowsNotHighs()
    {
        var eq = new EqualizerSettings { Enabled = true, BassBoostDb = 6 };
        Assert.IsTrue(GainAt(eq, 50) - GainAt(eq, 5000) > 4.5);
    }

    [TestMethod]
    public void StereoWidthKeepsMonoContentCentred()
    {
        var x = Sine(440, 48000, 4800); // identical L/R = pure mid
        new EqualizerProcessor(48000, 2).Process(x, new EqualizerSettings { Enabled = true, StereoWidth = 1.5f });
        for (int i = 0; i < x.Length; i += 2) Assert.AreEqual(x[i], x[i + 1], 1e-6f);
    }

    [TestMethod]
    public void WorksAt44100AndMono()
    {
        var gains = new float[10]; gains[9] = 6; // 16 kHz band below 0.45·fs at 44.1 kHz
        var p = new EqualizerProcessor(44100, 1);
        var x = Sine(16000, 44100, 22050, ch: 1);
        p.Process(x, new EqualizerSettings { Enabled = true, GainsDb = gains });
        Assert.IsTrue(x.All(float.IsFinite));
    }

    [TestMethod]
    public void AllPresetsHaveTenBandsWithinRange()
    {
        foreach (var (name, g) in EqualizerSettings.Presets)
        {
            Assert.AreEqual(10, g.Length, name);
            Assert.IsTrue(g.All(v => Math.Abs(v) <= EqualizerSettings.MaxGainDb), name);
        }
    }
}

[TestClass]
public class CategoryTests
{
    [TestMethod]
    [DataRow(DeviceKind.Bluetooth, FormFactor.Headphones, "Noise Buds VS102 Pro", DeviceCategory.TwsEarbuds)]
    [DataRow(DeviceKind.Bluetooth, FormFactor.Headphones, "OPPO Enco Buds2", DeviceCategory.TwsEarbuds)]
    [DataRow(DeviceKind.Bluetooth, FormFactor.Headphones, "TWS", DeviceCategory.TwsEarbuds)]
    [DataRow(DeviceKind.Bluetooth, FormFactor.Headphones, "Rockerz 421", DeviceCategory.OverEarHeadphones)]
    [DataRow(DeviceKind.Bluetooth, FormFactor.Speakers, "Anything", DeviceCategory.BluetoothSpeaker)]
    [DataRow(DeviceKind.Bluetooth, FormFactor.Headphones, "Party Speaker X", DeviceCategory.BluetoothSpeaker)]
    [DataRow(DeviceKind.Bluetooth, FormFactor.Speakers, "Living room Soundbar", DeviceCategory.Soundbar)]
    [DataRow(DeviceKind.BuiltIn, FormFactor.Speakers, "Speaker (Realtek(R) Audio)", DeviceCategory.BuiltInSpeaker)]
    [DataRow(DeviceKind.Wired, FormFactor.Headphones, "Headphone (Realtek(R) Audio)", DeviceCategory.WiredHeadphones)]
    [DataRow(DeviceKind.Usb, FormFactor.Headset, "USB Audio", DeviceCategory.UsbHeadset)]
    [DataRow(DeviceKind.Usb, FormFactor.Speakers, "USB Audio", DeviceCategory.UsbSpeaker)]
    [DataRow(DeviceKind.Hdmi, FormFactor.DigitalAudioDisplayDevice, "LG TV", DeviceCategory.HdmiAudio)]
    public void InfersCategory(DeviceKind kind, FormFactor ff, string name, DeviceCategory expected)
        => Assert.AreEqual(expected, DeviceCategoryInference.Infer(kind, ff, name));
}
