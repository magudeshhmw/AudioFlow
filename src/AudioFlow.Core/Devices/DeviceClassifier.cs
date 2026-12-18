namespace AudioFlow.Core.Devices;

/// <summary>
/// Maps endpoint metadata to a bus/kind. Pure function so it can be unit tested.
/// Primary signal: the device-interface path of the KS filter the endpoint connects to
/// (e.g. "{2}.\\?\bthenum#...", "{2}.\\?\usb#vid_...", "{2}.\\?\hdaudio#func_01&ven_10de...").
/// Secondary: adapter/endpoint names and the form factor.
/// </summary>
public static class DeviceClassifier
{
    public static DeviceKind Classify(string topologyPath, string adapterName, string friendlyName, FormFactor formFactor, string enumeratorName = "")
    {
        string path = (topologyPath ?? "").ToLowerInvariant();
        string names = $"{adapterName} {friendlyName}".ToLowerInvariant();
        string en = (enumeratorName ?? "").ToLowerInvariant();

        if (path.Contains("bthhfenum") || names.Contains("hands-free") || names.Contains("handsfree"))
            return DeviceKind.BluetoothHandsFree;
        if (path.Contains("bthledevice") || path.Contains("bthle#") || names.Contains("le audio"))
            return DeviceKind.BluetoothLE;
        if (path.Contains("bthenum") || en.Contains("bth") || path.Contains("bluetooth") || path.Contains("#bt_") || path.Contains("btha2dp"))
            return DeviceKind.Bluetooth;
        if (path.Contains("\\usb#") || path.Contains("usb#vid") || en == "usb")
            return DeviceKind.Usb;
        if (formFactor == FormFactor.DigitalAudioDisplayDevice)
            return DeviceKind.Hdmi;
        if (formFactor == FormFactor.Spdif)
            return DeviceKind.Digital;
        if (path.Contains("hdaudio") || path.Contains("intelaudio") || path.Contains("acpi") || path.Contains("sst") || path.Contains("pci#"))
        {
            if (names.Contains("hdmi") || names.Contains("displayport") || names.Contains("nvidia") && formFactor != FormFactor.Speakers)
                return DeviceKind.Hdmi;
            return formFactor is FormFactor.Headphones or FormFactor.Headset or FormFactor.LineLevel ? DeviceKind.Wired : DeviceKind.BuiltIn;
        }
        if (names.Contains("bluetooth")) return DeviceKind.Bluetooth;
        if (names.Contains("virtual") || names.Contains("cable") || path.Contains("root#") || path.Contains("swd#"))
            return DeviceKind.Virtual;
        if (names.Contains("hdmi") || names.Contains("displayport")) return DeviceKind.Hdmi;
        if (names.Contains("usb")) return DeviceKind.Usb;
        return formFactor is FormFactor.Headphones or FormFactor.Headset ? DeviceKind.Wired : DeviceKind.Other;
    }
}
