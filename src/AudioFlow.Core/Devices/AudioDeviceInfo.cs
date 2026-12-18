using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Devices;

public enum DeviceKind { Bluetooth, BluetoothHandsFree, BluetoothLE, Usb, Hdmi, BuiltIn, Wired, Digital, Virtual, Other }

public enum EndpointState { Active, Unplugged, Disabled, NotPresent }

public enum FormFactor
{
    RemoteNetworkDevice = 0, Speakers = 1, LineLevel = 2, Headphones = 3, Microphone = 4, Headset = 5,
    Handset = 6, UnknownDigitalPassthrough = 7, Spdif = 8, DigitalAudioDisplayDevice = 9, Unknown = 10
}

/// <summary>Immutable snapshot of one Windows render endpoint.</summary>
public sealed record AudioDeviceInfo
{
    public required string Id { get; init; }
    /// <summary>Windows friendly name, e.g. "Headphones (Rockerz 421)".</summary>
    public required string FriendlyName { get; init; }
    /// <summary>Endpoint description, e.g. "Headphones" / "Speaker".</summary>
    public string Description { get; init; } = "";
    /// <summary>Device/adapter name, e.g. "Rockerz 421" / "Realtek(R) Audio".</summary>
    public string AdapterName { get; init; } = "";
    public DeviceKind Kind { get; init; }
    public FormFactor FormFactor { get; init; } = FormFactor.Unknown;
    public EndpointState State { get; init; }
    public bool IsDefault { get; init; }
    public bool IsDefaultCommunications { get; init; }
    public Guid? ContainerId { get; init; }
    public AudioFormat? MixFormat { get; init; }
    /// <summary>Device-interface path of the KS filter the endpoint is connected to (used for bus detection and Bluetooth control).</summary>
    public string TopologyPath { get; init; } = "";

    /// <summary>Best-guess product category (see <see cref="DeviceCategoryInference"/>).</summary>
    public DeviceCategory Category => DeviceCategoryInference.Infer(Kind, FormFactor, $"{AdapterName} {FriendlyName}");

    public bool IsBluetooth => Kind is DeviceKind.Bluetooth or DeviceKind.BluetoothHandsFree or DeviceKind.BluetoothLE;
    public bool IsConnected => State == EndpointState.Active;

    /// <summary>The name people recognise: the product name for Bluetooth/USB, otherwise the Windows friendly name.</summary>
    public string DisplayName =>
        (IsBluetooth || Kind == DeviceKind.Usb) && !string.IsNullOrWhiteSpace(AdapterName) ? AdapterName : FriendlyName;

    public string KindLabel => Kind switch
    {
        DeviceKind.Bluetooth => "Bluetooth",
        DeviceKind.BluetoothHandsFree => "Bluetooth · Hands-free (call quality)",
        DeviceKind.BluetoothLE => "Bluetooth LE Audio",
        DeviceKind.Usb => "USB",
        DeviceKind.Hdmi => "HDMI / DisplayPort",
        DeviceKind.BuiltIn => "Built-in",
        DeviceKind.Wired => "Wired",
        DeviceKind.Digital => "Digital (S/PDIF)",
        DeviceKind.Virtual => "Virtual",
        _ => "Audio device"
    };

    public string TypeLabel => FormFactor switch
    {
        FormFactor.Speakers => "Speaker",
        FormFactor.Headphones => "Headphones",
        FormFactor.Headset => "Headset",
        FormFactor.LineLevel => "Line out",
        FormFactor.DigitalAudioDisplayDevice => "Display audio",
        FormFactor.Spdif => "S/PDIF",
        FormFactor.Handset => "Handset",
        _ => string.IsNullOrWhiteSpace(Description) ? "Output" : Description
    };

    public string StateLabel => State switch
    {
        EndpointState.Active => "Connected",
        EndpointState.Unplugged => IsBluetooth ? "Paired · not connected" : "Unplugged",
        EndpointState.Disabled => "Disabled in Windows",
        _ => "Not present"
    };
}
