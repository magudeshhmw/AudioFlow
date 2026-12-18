using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AudioFlow.Core.Bluetooth;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Engine;

namespace AudioFlow.App.ViewModels;

/// <summary>One device in the active group (a card on the dashboard and a row on the routing page).</summary>
public sealed class OutputViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private double _volume;
    private bool _muted, _enabled = true, _busy;
    private int _delayMs;
    private string _name = "", _kindLabel = "", _typeLabel = "", _glyph = "\uE7F5", _statusText = "", _statusLevel = "Idle", _detail = "";
    private double _meter, _latencyMs, _driftPpm, _queueMs;
    private long _underruns, _resyncs, _lastResyncs;
    private DateTime _lastResyncChange = DateTime.MinValue;
    private OutputStatus _status;
    private AudioDeviceInfo? _info;
    private string _formatText = "", _busyText = "";

    public string Id { get; }

    public OutputViewModel(MainViewModel main, string id, string name, float volume, bool muted, bool enabled, int delayMs)
    {
        _main = main;
        Id = id;
        _name = name;
        _volume = Math.Round(volume * 100);
        _muted = muted;
        _enabled = enabled;
        _delayMs = delayMs;
        ConnectCommand = new AsyncCommand(() => _main.ConnectAsync(this), () => CanConnect && !IsBusy);
        DisconnectCommand = new AsyncCommand(() => _main.DisconnectAsync(this), () => CanDisconnect && !IsBusy);
        ReconnectCommand = new AsyncCommand(() => _main.ReconnectAsync(this), () => !IsBusy);
        IdentifyCommand = new AsyncCommand(() => _main.IdentifyAsync(this), () => IsConnected);
        ResetVolumeCommand = new RelayCommand(() => Volume = _main.DefaultVolume);
        RemoveCommand = new AsyncCommand(() => _main.RemoveOutputAsync(this));
        ToggleMuteCommand = new RelayCommand(() => Muted = !Muted);
        ToggleStarCommand = new RelayCommand(() => IsStarred = !IsStarred);
        NudgeDelayCommand = new RelayCommand(p => { if (int.TryParse(p as string, out var d)) DelayMs = Math.Clamp(DelayMs + d, 0, 600); });
    }

    // ───── ★ keep in my list ─────
    private bool _starred;
    public ICommand ToggleStarCommand { get; }
    public ICommand NudgeDelayCommand { get; }
    /// <summary>Starred: kept in the list (and saved) even when switched off. Not starred: leaves the list once it disconnects.</summary>
    public bool IsStarred
    {
        get => _starred;
        set { if (Set(ref _starred, value)) { OnPropertyChanged(nameof(StarTip)); AwaySince = null; _main.SaveSoon(); } }
    }
    public string StarTip => _starred ? "Kept in your list, even when it's off. Click to stop keeping it."
                                      : "Click the star to keep this device in your list when it's off.";
    /// <summary>"Bluetooth", "Usb", ... — remembered so a device missing at launch can be classified.</summary>
    public string? KnownKind { get; set; }
    /// <summary>Sets the star while loading, without saving.</summary>
    public void SetStarredSilently(bool v) { _starred = v; OnPropertyChanged(nameof(IsStarred)); OnPropertyChanged(nameof(StarTip)); }
    public bool WasBluetooth => KnownKind is nameof(DeviceKind.Bluetooth) or nameof(DeviceKind.BluetoothHandsFree) or nameof(DeviceKind.BluetoothLE);
    /// <summary>When this unstarred device was first seen not connected (cleared when it connects or is busy).</summary>
    public DateTime? AwaySince { get; set; }
    /// <summary>When this device's endpoint was first seen missing from Windows.</summary>
    public DateTime? MissingSince { get; set; }

    // ───── result of the last connect / reconnect, shown on the card for a few seconds ─────
    private string _resultText = "", _resultLevel = "Good";
    private System.Windows.Threading.DispatcherTimer? _resultTimer;
    public string ResultText { get => _resultText; private set { if (Set(ref _resultText, value)) OnPropertyChanged(nameof(HasResult)); } }
    /// <summary>Good / Bad.</summary>
    public string ResultLevel { get => _resultLevel; private set => Set(ref _resultLevel, value); }
    public bool HasResult => _resultText.Length > 0;
    public string BusyText => _busyText;

    public void ShowResult(string text, bool good)
    {
        ResultLevel = good ? "Good" : "Bad";
        ResultText = text;
        _resultTimer?.Stop();
        _resultTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(good ? 5 : 9) };
        _resultTimer.Tick += (_, _) => { _resultTimer?.Stop(); ResultText = ""; };
        _resultTimer.Start();
    }

    public ICommand ConnectCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand ReconnectCommand { get; }
    public ICommand IdentifyCommand { get; }
    public ICommand ResetVolumeCommand { get; }
    public ICommand RemoveCommand { get; }
    public ICommand ToggleMuteCommand { get; }

    public string Name { get => _name; private set => Set(ref _name, value); }
    public string KindLabel { get => _kindLabel; private set => Set(ref _kindLabel, value); }
    public string TypeLabel { get => _typeLabel; private set => Set(ref _typeLabel, value); }
    public string Glyph { get => _glyph; private set => Set(ref _glyph, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    /// <summary>Good / Busy / Warn / Bad / Idle — drives the status dot colour.</summary>
    public string StatusLevel { get => _statusLevel; private set => Set(ref _statusLevel, value); }
    public string Detail { get => _detail; private set => Set(ref _detail, value); }
    public string FormatText { get => _formatText; private set => Set(ref _formatText, value); }
    public double Meter { get => _meter; private set => Set(ref _meter, value); }
    public double LatencyMs { get => _latencyMs; private set => Set(ref _latencyMs, value); }
    public double DriftPpm { get => _driftPpm; private set => Set(ref _driftPpm, value); }
    public double QueueMs { get => _queueMs; private set => Set(ref _queueMs, value); }
    public long Underruns { get => _underruns; private set => Set(ref _underruns, value); }
    public long Resyncs { get => _resyncs; private set => Set(ref _resyncs, value); }
    public OutputStatus Status => _status;
    public bool IsPlaying => _status == OutputStatus.Playing;
    /// <summary>False when this device is the audio source (its level is the Windows volume, not AudioFlow's).</summary>
    public bool IsAdjustable => true; // the source device's slider sets its Windows volume
    /// <summary>
    /// This device is the audio source: Windows plays to it directly (also when its switch is off), so its
    /// volume is the Windows volume = Master, and its switch/mute work through Windows mute.
    /// </summary>
    public bool IsSource => _isSource;
    public bool IsNotSource => !_isSource;
    private bool _isSource;
    public void SetIsSource(bool value)
    {
        if (_isSource == value) return;
        _isSource = value;
        OnPropertyChanged(nameof(IsSource)); OnPropertyChanged(nameof(IsNotSource));
    }

    // ───── Left / Right / Center / Stereo ─────
    private ChannelRole _role;
    public ChannelRole Role
    {
        get => _role;
        set
        {
            if (_role == value) return;
            _role = value;
            _main.Engine.SetRole(Id, value);
            OnPropertyChanged(); OnPropertyChanged(nameof(IsStereo)); OnPropertyChanged(nameof(IsLeft));
            OnPropertyChanged(nameof(IsRight)); OnPropertyChanged(nameof(IsCenter)); OnPropertyChanged(nameof(RoleText));
            _main.SaveSoon();
        }
    }
    public void SetRoleSilently(ChannelRole r) { _role = r; _main.Engine.SetRole(Id, r); }
    public bool IsStereo { get => _role == ChannelRole.Stereo; set { if (value) Role = ChannelRole.Stereo; } }
    public bool IsLeft { get => _role == ChannelRole.Left; set { if (value) Role = ChannelRole.Left; } }
    public bool IsRight { get => _role == ChannelRole.Right; set { if (value) Role = ChannelRole.Right; } }
    public bool IsCenter { get => _role == ChannelRole.Center; set { if (value) Role = ChannelRole.Center; } }
    public string RoleText => _role switch
    {
        ChannelRole.Left => "Plays the left side of the music on all its speakers",
        ChannelRole.Right => "Plays the right side of the music on all its speakers",
        ChannelRole.Center => "Plays left + right mixed (for a device in the middle)",
        _ => "Normal stereo"
    };
    public AudioDeviceInfo? Info => _info;
    public bool IsBluetooth => _info?.IsBluetooth == true;
    public bool IsConnected => _info?.IsConnected == true;

    // ───── the slider is the device's real volume ─────
    private bool _usesWindowsVolume, _volFromWindows, _windowsMuted;
    /// <summary>When the volume was last set from AudioFlow (Windows needs a moment to report it back).</summary>
    public DateTime LastVolumeWriteUtc;
    public bool UsesWindowsVolume => _usesWindowsVolume;
    /// <summary>
    /// Shows the device's Windows volume on the slider. From then on the slider sets that volume and
    /// AudioFlow plays to the device at full level (no extra reduction), so it sounds as loud as when
    /// Windows plays to it directly.
    /// </summary>
    public void AdoptWindowsVolume(float level, bool muted)
    {
        if (!_usesWindowsVolume) { _usesWindowsVolume = true; _main.Engine.SetVolume(Id, 1f); }
        _volFromWindows = true;
        try { Volume = Math.Round(level * 100); }
        finally { _volFromWindows = false; }
        if (muted != _windowsMuted)
        {
            _windowsMuted = muted;
            OnPropertyChanged(nameof(IsWindowsMuted));
        }
    }
    /// <summary>Muted in Windows itself: AudioFlow's sound to it is silent until it's unmuted.</summary>
    public bool IsWindowsMuted => _windowsMuted;
    private ICommand? _unmuteWindows;
    public ICommand UnmuteWindowsCommand => _unmuteWindows ??= new RelayCommand(() =>
    {
        _windowsMuted = false; OnPropertyChanged(nameof(IsWindowsMuted));
        LastVolumeWriteUtc = DateTime.UtcNow;
        _main.SetDeviceWindowsMute(Id, false);
    });

    private ICommand? _makeMain;
    /// <summary>Makes Windows play to this device (like choosing it in the taskbar sound menu).</summary>
    public ICommand MakeMainCommand => _makeMain ??= new RelayCommand(() => _ = _main.MakeMainAsync(this), () => !IsSource && IsConnected);
    public bool CanConnect => IsBluetooth && _info?.State == EndpointState.Unplugged;
    public bool CanDisconnect => IsBluetooth && _info?.State == EndpointState.Active;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }

    public double Volume
    {
        get => _volume;
        set
        {
            if (Set(ref _volume, Math.Clamp(Math.Round(value), 0, 100)))
            {
                if (!_usesWindowsVolume) _main.Engine.SetVolume(Id, (float)(_volume / 100));
                else if (!_volFromWindows)
                {
                    // the slider is the device's own volume (Windows / Bluetooth hardware volume)
                    LastVolumeWriteUtc = DateTime.UtcNow;
                    _main.SetDeviceWindowsVolume(Id, (float)(_volume / 100));
                }
                OnPropertyChanged(nameof(VolumeText));
                _main.SaveSoon();
            }
        }
    }
    public string VolumeText => $"{_volume:0}%";

    public bool Muted
    {
        get => _muted;
        set
        {
            if (!Set(ref _muted, value)) return;
            _main.Engine.SetMuted(Id, value);
            if (IsSource) _main.ApplySourceMute();
            _main.OnOutputMuteChanged();
            _main.SaveSoon();
        }
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (!Set(ref _enabled, value)) return;
            _main.Engine.SetEnabled(Id, value);
            if (IsSource) _main.ApplySourceMute(); // Windows keeps playing to it: switching off must silence it there
            _main.SaveSoon();
        }
    }

    public int DelayMs
    {
        get => _delayMs;
        set
        {
            if (Set(ref _delayMs, Math.Clamp(value, 0, 1500)))
            {
                _main.Engine.SetDelay(Id, _delayMs);
                OnPropertyChanged(nameof(DelayText));
                _main.SaveSoon();
            }
        }
    }
    public string DelayText => _delayMs == 0 ? "No extra delay" : $"+{_delayMs} ms";

    public void SetBusy(string? text)
    {
        _busyText = text ?? "";
        IsBusy = text != null;
        if (text != null) { StatusText = text; StatusLevel = "Busy"; Detail = "This can take a few seconds"; ResultText = ""; AwaySince = null; }
        OnPropertyChanged(nameof(ShowConnect));
        OnPropertyChanged(nameof(BusyText));
        OnPropertyChanged(nameof(ShowBusyPill));
    }

    // ───── product category, artwork, battery ─────
    private DeviceCategory _category = DeviceCategory.Other;
    private int? _battery;
    public DeviceCategory Category { get => _category; private set { if (Set(ref _category, value)) { OnPropertyChanged(nameof(Art)); OnPropertyChanged(nameof(CategoryLabel)); } } }
    public string CategoryLabel => DeviceCategoryInference.Label(_category);
    public bool IsCategoryOverridden => _main.HasCategoryOverride(Id);
    public ImageSource? Art => DeviceArt.For(_category);
    /// <summary>Battery % reported by Windows, only while connected (a disconnected device's value is stale).</summary>
    public int? Battery { get => _battery; set { if (Set(ref _battery, value)) { OnPropertyChanged(nameof(HasBattery)); OnPropertyChanged(nameof(BatteryText)); } } }
    public bool HasBattery => _battery.HasValue;
    public string BatteryText => _battery.HasValue ? $"{_battery}%" : "";
    public string OwnerLabel => "This PC";

    public void RefreshCategory()
    {
        if (_info != null) Category = _main.CategoryFor(_info);
        OnPropertyChanged(nameof(IsCategoryOverridden));
    }

    public void UpdateInfo(AudioDeviceInfo? info)
    {
        _info = info;
        if (info != null)
        {
            KnownKind = info.Kind.ToString();
            MissingSince = null;
            Name = info.DisplayName;
            KindLabel = info.KindLabel;
            TypeLabel = info.TypeLabel;
            Glyph = GlyphFor(info);
            Category = _main.CategoryFor(info);
            if (!info.IsConnected) Battery = null;
        }
        OnPropertyChanged(nameof(IsBluetooth));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanDisconnect));
        OnPropertyChanged(nameof(ShowConnect));
    }

    public static string GlyphFor(AudioDeviceInfo info) => info.Kind switch
    {
        DeviceKind.Hdmi => "\uE7F4",
        DeviceKind.Usb when info.FormFactor is not (FormFactor.Headphones or FormFactor.Headset) => "\uE88E",
        _ => info.FormFactor is FormFactor.Headphones or FormFactor.Headset ? "\uE7F6" : "\uE7F5"
    };

    public void Update(OutputSnapshot s, bool engineRunning)
    {
        bool wasPlaying = IsPlaying, wasAdjustable = IsAdjustable;
        _status = s.Status;
        if (wasAdjustable != IsAdjustable) OnPropertyChanged(nameof(IsAdjustable));
        Meter = s.Status == OutputStatus.Playing ? Math.Min(1, Math.Sqrt(s.Peak)) : 0; // sqrt ≈ perceptual meter
        LatencyMs = s.LatencyMs;
        DriftPpm = s.DriftPpm;
        QueueMs = s.QueueMs;
        Underruns = s.Underruns;
        if (s.Resyncs != _lastResyncs) { _lastResyncs = s.Resyncs; _lastResyncChange = DateTime.UtcNow; }
        Resyncs = s.Resyncs;
        FormatText = s.Format?.ToString() ?? "";
        if (wasPlaying != IsPlaying) OnPropertyChanged(nameof(IsPlaying));
        if (IsBusy) return; // keep "Connecting…" etc. until the operation completes

        // Plain language only: no engine jargon on the main screens.
        bool weak = DateTime.UtcNow - _lastResyncChange < TimeSpan.FromSeconds(10) && s.Uptime > TimeSpan.FromSeconds(5);
        string notConnectedHint = IsBluetooth ? "Turn the device on, then tap Connect" : "Plug the device in";
        (StatusText, StatusLevel, Detail) = s.Status switch
        {
            OutputStatus.Playing when weak => ("Weak connection", "Warn", "Sound may skip — move closer to the device"),
            OutputStatus.Playing => ("Playing", "Good", "Sound is playing on this device"),
            OutputStatus.Starting => ("Starting…", "Busy", ""),
            OutputStatus.Reconnecting => ("Reconnecting…", "Busy", "Trying again automatically"),
            OutputStatus.Disabled when IsSource => ("Off · muted", "Idle", "Windows plays to this device directly, so AudioFlow mutes it"),
            OutputStatus.Disabled => ("Off", "Idle", "Turn the switch on to use this device"),
            OutputStatus.Excluded when Muted => ("Plays directly · muted", "Idle", "Your sound comes from this device"),
            OutputStatus.Excluded => ("Plays directly", "Busy", "Volume = Master and your keyboard volume keys"),
            OutputStatus.WaitingForDevice => ("Not connected", "Warn", notConnectedHint),
            OutputStatus.DeviceLost => ("Disconnected", "Bad", notConnectedHint),
            OutputStatus.Faulted => ("Can't play", "Bad", string.IsNullOrEmpty(s.Message) ? "Tap Reconnect to try again" : s.Message),
            _ when !Enabled => ("Off", "Idle", "Turn the switch on to use this device"),
            _ when _info?.IsConnected == true => ("Ready", "Idle", "Press Play to start"),
            _ => ("Not connected", "Warn", notConnectedHint)
        };
        OnPropertyChanged(nameof(ShowConnect));
        OnPropertyChanged(nameof(ShowReconnect));
    }

    /// <summary>Show the big "Connect" button (Bluetooth device that is paired but off/away).</summary>
    public bool ShowConnect => CanConnect && !IsBusy;
    /// <summary>Shown where the Connect button was, so a click always gets a visible answer.</summary>
    public bool ShowBusyPill => IsBusy;
    /// <summary>Show "Reconnect" when something went wrong with a connected device.</summary>
    public bool ShowReconnect => !CanConnect && _status is OutputStatus.Faulted or OutputStatus.DeviceLost or OutputStatus.Reconnecting;
}
