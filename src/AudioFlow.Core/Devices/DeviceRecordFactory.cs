using System.Security.Cryptography;
using System.Text;
using AudioFlow.Protocol;
using P = AudioFlow.Protocol;

namespace AudioFlow.Core.Devices;

/// <summary>
/// Builds protocol device records (protocol/PROTOCOL.md §4) from what Windows reports. Nothing is guessed:
/// a value or capability is included only when AudioFlow can actually read or control it on this PC.
/// </summary>
public static class DeviceRecordFactory
{
    /// <param name="device">A render endpoint from <see cref="DeviceDiscovery"/>.</param>
    /// <param name="ownerId">This PC's node id (<c>AppSettings.NodeId</c>).</param>
    /// <param name="batteryPercent">From <see cref="BatteryReader"/>; used only while the device is connected (otherwise it is a stale value).</param>
    /// <param name="volume">From <see cref="EndpointVolume.GetAsync"/>; null when it could not be read.</param>
    /// <param name="readAt">When these values were read.</param>
    /// <param name="categoryOverride">The user's choice on Device Details, if any.</param>
    public static DeviceRecord Create(
        AudioDeviceInfo device,
        string ownerId,
        int? batteryPercent,
        (float Level, bool Muted)? volume,
        DateTimeOffset readAt,
        DeviceCategory? categoryOverride = null)
    {
        bool connected = device.IsConnected;
        var caps = new List<Capability> { Capability.AudioOutput };

        int? vol = null;
        bool? muted = null;
        if (connected && volume is { } v)
        {
            vol = (int)Math.Round(Math.Clamp(v.Level, 0f, 1f) * 100f);
            muted = v.Muted;
            caps.Add(Capability.VolumeControl);
            caps.Add(Capability.MuteControl);
        }

        int? battery = connected && batteryPercent is >= 0 and <= 100 ? batteryPercent : null;
        if (battery is not null) caps.Add(Capability.BatteryStatus);

        // Classic Bluetooth audio can be asked to connect/disconnect (BluetoothConnectionManager); LE Audio cannot yet.
        if (device.Kind is DeviceKind.Bluetooth or DeviceKind.BluetoothHandsFree) caps.Add(Capability.ConnectionControl);

        var (compat, note) = Compatibility(device);
        // AudioFlow can send this PC's audio to the device. Network sync (synchronized_rendering) is not claimed
        // until it has been measured (Phase 8).
        if (compat != CompatibilityStatus.Unsupported) caps.Add(Capability.CrossDeviceRouting);

        return new DeviceRecord(
            DeviceId: DeviceIdFor(ownerId, device.Id),
            OwnerId: ownerId,
            Platform: P.Platform.Windows,
            DisplayName: Clip(string.IsNullOrWhiteSpace(device.DisplayName) ? "Audio device" : device.DisplayName.Trim(), 128),
            Manufacturer: null, // Windows audio endpoints don't report it reliably; never guessed
            Model: null,
            Category: Map(categoryOverride ?? device.Category),
            ConnectionType: ConnectionTypeFor(device.Kind),
            ConnectionStatus: device.State switch
            {
                EndpointState.Active => ConnectionStatus.Connected,
                EndpointState.Unplugged => ConnectionStatus.Disconnected,
                _ => ConnectionStatus.Unavailable,
            },
            BatteryLevel: battery,
            Volume: vol,
            Muted: muted,
            Capabilities: Wire.Canonical(caps),
            LastUpdated: readAt.ToUnixTimeMilliseconds(),
            Compatibility: compat,
            CompatibilityNote: note);
    }

    /// <summary><c>owner/endpoint-id</c>; endpoint ids that don't fit the id alphabet are hashed instead.</summary>
    public static string DeviceIdFor(string ownerId, string endpointId)
    {
        string id = $"{ownerId}/{endpointId}";
        if (ProtocolCodec.IsValidId(id)) return id;
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpointId)))[..32].ToLowerInvariant();
        return $"{ownerId}/h-{hash}";
    }

    public static P.DeviceCategory Map(DeviceCategory c) =>
        Enum.TryParse<P.DeviceCategory>(c.ToString(), out var p) ? p : P.DeviceCategory.Other;

    public static ConnectionType ConnectionTypeFor(DeviceKind k) => k switch
    {
        DeviceKind.Bluetooth or DeviceKind.BluetoothHandsFree or DeviceKind.BluetoothLE => ConnectionType.Bluetooth,
        DeviceKind.Usb => ConnectionType.Usb,
        DeviceKind.Hdmi => ConnectionType.Hdmi,
        DeviceKind.BuiltIn => ConnectionType.BuiltIn,
        DeviceKind.Wired => ConnectionType.Wired,
        _ => ConnectionType.Other, // S/PDIF, virtual and unknown
    };

    private static (CompatibilityStatus, string?) Compatibility(AudioDeviceInfo d) => d switch
    {
        { State: EndpointState.Disabled } => (CompatibilityStatus.Unsupported, "Turned off in Windows sound settings."),
        { State: EndpointState.NotPresent } => (CompatibilityStatus.Unsupported, "Not present."),
        { Kind: DeviceKind.BluetoothHandsFree } => (CompatibilityStatus.Limited, "Hands-free (call) mode: low audio quality."),
        { Kind: DeviceKind.Virtual } => (CompatibilityStatus.Limited, "Virtual device: it may send audio back into AudioFlow."),
        _ => (CompatibilityStatus.Supported, null),
    };

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];
}
