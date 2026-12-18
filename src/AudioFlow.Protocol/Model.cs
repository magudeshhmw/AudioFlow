namespace AudioFlow.Protocol;

// Wire values are the snake_case form of each member name (see Wire.cs). Declaration order is the
// canonical order from protocol/PROTOCOL.md §4 — do not reorder members.

public enum Platform { Windows, Android, Other }

public enum DeviceCategory
{
    OverEarHeadphones, OnEarHeadphones, TwsEarbuds, BluetoothSpeaker, SmartSpeaker, Soundbar,
    WiredHeadphones, UsbHeadset, UsbSpeaker, HdmiAudio, BuiltInSpeaker, Other,
}

public enum ConnectionType { Bluetooth, Usb, Wired, Hdmi, BuiltIn, Network, Other }
public enum ConnectionStatus { Connected, Connecting, Disconnected, Unavailable, Unknown }
public enum CompatibilityStatus { Supported, Limited, Unsupported, Unknown }

public enum Capability
{
    VolumeControl, MuteControl, BatteryStatus, ConnectionControl, MediaControl,
    AudioCapture, AudioOutput, CrossDeviceRouting, SynchronizedRendering,
}

public enum Feature { MediaControl, RemoteVolume, NetworkAudioSend, NetworkAudioReceive, SynchronizedRendering }

public enum CommandAction
{
    SetVolume, SetMute, Connect, Disconnect, PlayTestTone,
    MediaPlay, MediaPause, MediaToggle, MediaNext, MediaPrevious, MediaSeek, RefreshInventory,
    // AudioFlow group controls (added 2026-12-18; older peers answer unsupported_action)
    SetEnabled, SetMasterVolume, SetMasterMute, PlaybackStart, PlaybackStop, AppShutdown,
}

public enum AckStatus { Accepted, Completed, Rejected, Failed }

public enum ReasonCode
{
    UnsupportedAction, UnknownTarget, NotSupportedByDevice, DeviceUnavailable, PermissionDenied,
    InvalidArgs, Busy, Timeout, Internal, Other,
}

public enum EventKind { DeviceChanged, DeviceRemoved, MediaSessionChanged, MediaSessionRemoved, StreamState, AppState, Unknown }
public enum MediaState { Playing, Paused, Stopped, Changing, Unknown }
public enum StreamState { Starting, Streaming, Stalled, Stopped, Failed, Unknown }
public enum Audible { Unverified, ConfirmedByUser, ReportedSilent }

public enum ErrorCode
{
    UnsupportedVersion, UnknownType, InvalidMessage, TooLarge, UnsupportedAction, Unauthorized, Internal, Other,
}

public enum MessageType { Hello, Inventory, Command, Ack, Event, Heartbeat, Error }

/// <summary>An audio output or input owned by one node. Null means "not available", never "zero".</summary>
public sealed record DeviceRecord(
    string DeviceId,
    string OwnerId,
    Platform Platform,
    string DisplayName,
    string? Manufacturer,
    string? Model,
    DeviceCategory Category,
    ConnectionType ConnectionType,
    ConnectionStatus ConnectionStatus,
    int? BatteryLevel,
    int? Volume,
    bool? Muted,
    IReadOnlyList<Capability> Capabilities,
    long LastUpdated,
    CompatibilityStatus Compatibility,
    string? CompatibilityNote)
{
    public bool Has(Capability c) => Capabilities.Contains(c);
}

public sealed record MediaSession(
    string SessionId,
    string AppName,
    string Title,
    string Artist,
    string Album,
    MediaState State,
    long? PositionMs,
    long? DurationMs,
    bool CanPlay,
    bool CanPause,
    bool CanNext,
    bool CanPrevious,
    bool CanSeek);

public sealed record StreamInfo(
    string StreamId,
    string DeviceId,
    StreamState State,
    long DeliveredFrames,
    long Underruns,
    long? LatencyMs,
    Audible Audible);

public abstract record MessageBody
{
    public abstract MessageType Type { get; }
}

public sealed record Hello(
    string NodeName, Platform Platform, string AppVersion,
    IReadOnlyList<int> ProtocolVersions, IReadOnlyList<Feature> Features) : MessageBody
{
    public override MessageType Type => MessageType.Hello;
}

public sealed record Inventory(
    long Revision, bool Complete, IReadOnlyList<DeviceRecord> Devices, IReadOnlyList<string> Removed) : MessageBody
{
    public override MessageType Type => MessageType.Inventory;
}

/// <summary>Exactly one of <see cref="DeviceId"/> / <see cref="SessionId"/>, or neither, as the action requires.</summary>
public sealed record CommandTarget(string? DeviceId = null, string? SessionId = null)
{
    public static CommandTarget None { get; } = new();
    public static CommandTarget Device(string id) => new(DeviceId: id);
    public static CommandTarget Session(string id) => new(SessionId: id);
}

/// <summary>Arguments are flattened: <see cref="Level"/> for set_volume, <see cref="Muted"/> for set_mute, <see cref="PositionMs"/> for media_seek.</summary>
public sealed record Command(
    string CommandId, CommandAction Action, CommandTarget Target,
    int? Level = null, bool? Muted = null, long? PositionMs = null,
    bool? Enabled = null, bool? DisconnectBluetooth = null) : MessageBody
{
    public override MessageType Type => MessageType.Command;
}

public sealed record Ack(
    string CommandId, AckStatus Status, ReasonCode? ReasonCode, string? Message,
    DeviceRecord? Device = null, MediaSession? Session = null) : MessageBody
{
    public override MessageType Type => MessageType.Ack;
}

public sealed record Event(
    EventKind Kind, DeviceRecord? Device = null, string? DeviceId = null,
    MediaSession? Session = null, string? SessionId = null, StreamInfo? Stream = null, AppGroupState? App = null) : MessageBody
{
    public override MessageType Type => MessageType.Event;
}

/// <summary>AudioFlow's playback group on a node: what the phone's remote control shows.</summary>
public sealed record AppGroupState(bool Playing, int MasterVolume, bool MasterMuted, IReadOnlyList<GroupOutput> Outputs);

/// <summary>One device in the group. <see cref="IsMain"/> = Windows plays to it directly (its volume is the master).</summary>
public sealed record GroupOutput(string DeviceId, string Name, bool Enabled, bool Playing, bool IsMain, int? Volume, bool Muted);

public sealed record Heartbeat(long Seq, long UptimeMs) : MessageBody
{
    public override MessageType Type => MessageType.Heartbeat;
}

public sealed record ErrorBody(ErrorCode Code, string? Message, string? RefId) : MessageBody
{
    public override MessageType Type => MessageType.Error;
}

/// <summary>One protocol message. <see cref="Type"/> follows from <see cref="Body"/>.</summary>
public sealed record Envelope(int Version, string Id, long Ts, string From, MessageBody Body)
{
    public MessageType Type => Body.Type;
}
