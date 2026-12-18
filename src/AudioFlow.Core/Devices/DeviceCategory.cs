namespace AudioFlow.Core.Devices;

/// <summary>What kind of product a device is (drives the illustration and wording). Shared with the mobile schema.</summary>
public enum DeviceCategory
{
    OverEarHeadphones, OnEarHeadphones, TwsEarbuds, BluetoothSpeaker, SmartSpeaker, Soundbar,
    WiredHeadphones, UsbHeadset, UsbSpeaker, HdmiAudio, BuiltInSpeaker, Other
}

/// <summary>
/// Infers a category from facts Windows reports (bus, form factor) plus generic product words in the
/// name ("buds", "soundbar"…). It never matches specific brands or models. The result is a best guess,
/// so the UI marks it as such and lets the user change it (the override is stored in settings).
/// </summary>
public static class DeviceCategoryInference
{
    private static readonly string[] EarbudWords = ["bud", "pods", "tws", "earbud", "in-ear", "inear", "earphone", "earfree"];
    private static readonly string[] SoundbarWords = ["soundbar", "sound bar", "home theater", "home theatre"];
    private static readonly string[] SmartSpeakerWords = ["echo", "nest", "smart speaker", "assistant"];
    private static readonly string[] SpeakerWords = ["speaker", "boombox", "party", "sound box", "soundbox"];
    private static readonly string[] HeadsetWords = ["headset", "gaming"];
    private static readonly string[] HeadphoneWords = ["headphone", "over-ear", "overear"];
    private static readonly string[] OnEarWords = ["on-ear", "onear"];

    public static DeviceCategory Infer(DeviceKind kind, FormFactor formFactor, string name)
    {
        string n = (name ?? "").ToLowerInvariant();
        bool Has(string[] words) => words.Any(n.Contains);

        switch (kind)
        {
            case DeviceKind.Hdmi:
            case DeviceKind.Digital:
                return Has(SoundbarWords) ? DeviceCategory.Soundbar : DeviceCategory.HdmiAudio;
            case DeviceKind.BuiltIn:
                return DeviceCategory.BuiltInSpeaker;
            case DeviceKind.Wired:
                return formFactor is FormFactor.Speakers or FormFactor.LineLevel ? DeviceCategory.Other : DeviceCategory.WiredHeadphones;
            case DeviceKind.Usb:
                if (Has(SoundbarWords)) return DeviceCategory.Soundbar;
                if (formFactor == FormFactor.Speakers || Has(SpeakerWords)) return DeviceCategory.UsbSpeaker;
                return DeviceCategory.UsbHeadset;
        }

        if (kind is DeviceKind.Bluetooth or DeviceKind.BluetoothLE or DeviceKind.BluetoothHandsFree)
        {
            if (Has(SoundbarWords)) return DeviceCategory.Soundbar;
            if (Has(SmartSpeakerWords)) return DeviceCategory.SmartSpeaker;
            if (Has(EarbudWords)) return DeviceCategory.TwsEarbuds;
            if (Has(SpeakerWords) || formFactor == FormFactor.Speakers) return DeviceCategory.BluetoothSpeaker;
            if (Has(OnEarWords)) return DeviceCategory.OnEarHeadphones;
            if (Has(HeadsetWords) || Has(HeadphoneWords) || formFactor is FormFactor.Headphones or FormFactor.Headset)
                return DeviceCategory.OverEarHeadphones;
            return DeviceCategory.Other;
        }
        return formFactor switch
        {
            FormFactor.Headphones or FormFactor.Headset => DeviceCategory.WiredHeadphones,
            FormFactor.Speakers => DeviceCategory.UsbSpeaker,
            _ => DeviceCategory.Other
        };
    }

    public static string Label(DeviceCategory c) => c switch
    {
        DeviceCategory.OverEarHeadphones => "Headphones",
        DeviceCategory.OnEarHeadphones => "On-ear headphones",
        DeviceCategory.TwsEarbuds => "Earbuds",
        DeviceCategory.BluetoothSpeaker => "Speaker",
        DeviceCategory.SmartSpeaker => "Smart speaker",
        DeviceCategory.Soundbar => "Soundbar",
        DeviceCategory.WiredHeadphones => "Wired headphones",
        DeviceCategory.UsbHeadset => "USB headset",
        DeviceCategory.UsbSpeaker => "USB speaker",
        DeviceCategory.HdmiAudio => "TV / monitor (HDMI)",
        DeviceCategory.BuiltInSpeaker => "Built-in speakers",
        _ => "Audio device"
    };
}
