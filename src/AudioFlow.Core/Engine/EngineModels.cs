using AudioFlow.Core.Dsp;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Engine;

/// <summary>Live, lock-free per-output parameters shared between UI/engine and the render thread.</summary>
public sealed class OutputControl
{
    private volatile float _volume = 0.8f;
    private volatile bool _muted;
    private volatile bool _enabled = true;
    private volatile int _delayMs;

    public required string DeviceId { get; init; }
    public string Name { get; set; } = "";
    public float Volume { get => _volume; set => _volume = Math.Clamp(value, 0f, 1f); }
    public bool Muted { get => _muted; set => _muted = value; }
    public bool Enabled { get => _enabled; set => _enabled = value; }
    /// <summary>Extra delay for alignment, 0–1500 ms.</summary>
    public int DelayMs { get => _delayMs; set => _delayMs = Math.Clamp(value, 0, 1500); }
    private volatile int _role;
    /// <summary>Which side of the music this device plays: the whole stereo image, or one side on all its speakers.</summary>
    public ChannelRole Role { get => (ChannelRole)_role; set => _role = (int)value; }
}

/// <summary>
/// Stereo = normal. Left / Right = this whole device plays only that side of the music, on every one of its
/// own speakers (a soundbar set to Left plays the left channel from both its drivers). Center = left and
/// right mixed together (mono), for a device in the middle.
/// </summary>
public enum ChannelRole { Stereo = 0, Left = 1, Right = 2, Center = 3 }

/// <summary>Global engine parameters, read by audio threads once per block.</summary>
public sealed class EngineParameters
{
    private volatile float _master = 1f;
    private volatile bool _masterMuted;
    private volatile int _baseLatencyMs = 80;
    private volatile int _deviceBufferMs = 40;

    private EqualizerSettings _eq = EqualizerSettings.Flat;
    /// <summary>Equalizer for every AudioFlow output. Replaced atomically; render threads pick it up on the next block.</summary>
    public EqualizerSettings Equalizer { get => Volatile.Read(ref _eq); set => Volatile.Write(ref _eq, value ?? EqualizerSettings.Flat); }

    public float MasterVolume { get => _master; set => _master = Math.Clamp(value, 0f, 1f); }
    public bool MasterMuted { get => _masterMuted; set => _masterMuted = value; }
    /// <summary>Target capture→device delay before per-device offsets (jitter headroom). 30–500 ms.</summary>
    public int BaseLatencyMs { get => _baseLatencyMs; set => _baseLatencyMs = Math.Clamp(value, 30, 500); }
    /// <summary>WASAPI buffer size requested for each output (applies on next stream start). 10–200 ms.</summary>
    public int DeviceBufferMs { get => _deviceBufferMs; set => _deviceBufferMs = Math.Clamp(value, 10, 200); }
}

public enum SourceMode { FollowDefault, SpecificDevice }

public enum EngineState { Stopped, Starting, Running, WaitingForSource, Faulted }

public enum OutputStatus { Stopped, Disabled, WaitingForDevice, Starting, Playing, Reconnecting, DeviceLost, Faulted, Excluded }

public sealed record OutputSnapshot(
    string DeviceId, string Name, OutputStatus Status, string Message,
    float Peak, double QueueMs, double LatencyMs, double StreamLatencyMs, double DriftPpm,
    long Underruns, long Resyncs, long FramesWritten, AudioFormat? Format, TimeSpan Uptime);

public sealed record SourceSnapshot(string DeviceId, string Name, AudioFormat Format, float Peak,
    long FramesCaptured, long Discontinuities, bool EventDriven);

public sealed record EngineSnapshot(EngineState State, string Message, SourceSnapshot? Source, IReadOnlyList<OutputSnapshot> Outputs)
{
    public static readonly EngineSnapshot Empty = new(EngineState.Stopped, "", null, Array.Empty<OutputSnapshot>());
}
