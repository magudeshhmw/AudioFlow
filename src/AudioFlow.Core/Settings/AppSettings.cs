using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Engine;

namespace AudioFlow.Core.Settings;

public sealed class OutputSetting
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public float Volume { get; set; } = 0.8f;
    public bool Muted { get; set; }
    public bool Enabled { get; set; } = true;
    public int DelayMs { get; set; }
    /// <summary>Starred devices stay in the list when switched off. Devices saved before stars existed
    /// were all added on purpose, so they load as starred (missing in JSON → true).</summary>
    public bool Starred { get; set; } = true;
    /// <summary>Last known connection kind ("Bluetooth", "Usb", ...), so a device that is missing at launch
    /// can be told apart: a forgotten Bluetooth device vs an unplugged USB one.</summary>
    public string? Kind { get; set; }
    /// <summary>Stereo (default), Left, Right or Center.</summary>
    public string? Role { get; set; }
}

/// <summary>A saved setup: which devices play, at what volume, plus EQ and latency. Applied with one click.</summary>
public sealed class SceneSetting
{
    public string Name { get; set; } = "";
    /// <summary>False until the user saves their setup into it; then applying restores exactly that.</summary>
    public bool IsSaved { get; set; }
    public List<OutputSetting> Outputs { get; set; } = new();
    public float MasterVolume { get; set; } = 1f;
    public bool MasterMuted { get; set; }
    public string EqPreset { get; set; } = "Flat";
    public bool EqEnabled { get; set; }
    public int? BaseLatencyMs { get; set; }
    public DateTime? SavedAt { get; set; }
}

public sealed class AppSettings
{
    public string Theme { get; set; } = "Light";
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool RememberDevices { get; set; } = true;
    public bool AutoReconnect { get; set; } = true;
    /// <summary>Ask Bluetooth devices of the saved group to connect when playback starts.</summary>
    public bool ConnectBluetoothOnStart { get; set; } = true;
    /// <summary>When AudioFlow opens, reconnect the Bluetooth devices of the saved group.</summary>
    public bool ReconnectOnLaunch { get; set; } = true;
    public bool ResumePlaybackOnLaunch { get; set; } = true;
    public float DefaultVolume { get; set; } = 0.8f;
    public float MasterVolume { get; set; } = 1f;
    public bool MasterMuted { get; set; }
    public int BaseLatencyMs { get; set; } = 80;
    public int DeviceBufferMs { get; set; } = 40;
    public bool ShowHandsFree { get; set; }
    public SourceMode SourceMode { get; set; } = SourceMode.FollowDefault;
    public string? SourceDeviceId { get; set; }
    public bool WasPlaying { get; set; }
    public List<OutputSetting> Outputs { get; set; } = new();
    public EqualizerSettings Equalizer { get; set; } = EqualizerSettings.Flat;
    public List<SceneSetting> Scenes { get; set; } = new();
    public string? ActiveScene { get; set; }
    /// <summary>User corrections of the guessed device category, by endpoint id.</summary>
    public Dictionary<string, DeviceCategory> CategoryOverrides { get; set; } = new();
    /// <summary>Show the first-run welcome tips.</summary>
    public bool ShowWelcome { get; set; } = true;

    /// <summary>
    /// This PC's id in the AudioFlow protocol (owner_id of its devices). Random, generated once; not derived
    /// from hardware, the machine name or the user name.
    /// </summary>
    public string NodeId { get; set; } = "";
    /// <summary>"Speakers in the same room": use the delays measured with the microphone. Off = normal (no extra delay).</summary>
    public bool SameRoomSync { get; set; }
    /// <summary>Last microphone-measured delay per device id (ms), re-applied when Same room is switched on.</summary>
    public Dictionary<string, int> SameRoomDelays { get; set; } = new();
    /// <summary>The delays the user had before switching Same room on; given back when it's switched off.</summary>
    public Dictionary<string, int> NormalDelays { get; set; } = new();

    /// <summary>Creates <see cref="NodeId"/> if it is missing or invalid. Returns true when it changed (save the settings).</summary>
    public bool EnsureNodeId()
    {
        if (AudioFlow.Protocol.ProtocolCodec.IsValidId(NodeId) && NodeId.StartsWith("pc-", StringComparison.Ordinal)) return false;
        NodeId = "pc-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        return true;
    }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioFlow", "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Log.Warn($"Settings file unreadable ({ex.Message}); using defaults. A copy was kept as .corrupt");
            try { File.Copy(path, path + ".corrupt", true); } catch { }
            return new AppSettings();
        }
    }

    public static void Save(AppSettings s, string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
        File.Move(tmp, path, true); // atomic replace
    }
}
