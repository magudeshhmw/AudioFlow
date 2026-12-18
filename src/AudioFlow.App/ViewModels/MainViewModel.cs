using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using AudioFlow.App.Services;
using AudioFlow.Core.Bluetooth;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Engine;
using AudioFlow.Core.Interop;
using AudioFlow.Core.Settings;

namespace AudioFlow.App.ViewModels;

public sealed record SourceOption(string Label, SourceMode Mode, string? DeviceId);

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly ComThread _com = new("AudioFlow COM");
    private readonly DeviceDiscovery _discovery;
    private readonly BluetoothConnectionManager _bt;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _uiTimer;
    private readonly DispatcherTimer _saveTimer;
    private readonly Dispatcher _dispatcher;
    private string _page = "Home";
    private bool _isPlaying, _isAddPanelOpen, _showHandsFree, _masterMuted, _sourceIsBusy;
    private string _statusText = "Ready", _statusLevel = "Idle", _sourceName = "—", _sourceFormat = "", _searchText = "", _filter = "All";
    private double _masterVolume, _sourcePeak, _sourceWindowsVolume = -1;
    private bool _sourceWindowsMuted;
    private int _availableCount, _selectedCount, _connectedCount, _playingCount, _chosenCount;
    private SourceOption? _selectedSource;
    private string _diagnosticsText = "";
    private bool _fastRefresh = true;

    public RoutingEngine Engine { get; }
    public ObservableCollection<OutputViewModel> Outputs { get; } = new();
    public ObservableCollection<DeviceChoiceViewModel> Choices { get; } = new();
    public ICollectionView ChoicesView { get; }
    public ObservableCollection<SourceOption> SourceOptions { get; } = new();
    public ObservableCollection<CompatibilityItem> Compatibility { get; } = new();
    public string AppVersion { get; } = typeof(MainViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public event Action<string, string>? Notice;
    public event Action<bool, string>? PlaybackChanged;

    public MainViewModel(AppSettings settings)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _settings = settings;
        _discovery = new DeviceDiscovery(_com);
        _bt = new BluetoothConnectionManager(_discovery);
        Engine = new RoutingEngine(_discovery);
        Engine.Parameters.MasterVolume = settings.MasterVolume;
        Engine.Parameters.MasterMuted = settings.MasterMuted;
        Engine.Parameters.BaseLatencyMs = settings.BaseLatencyMs;
        Engine.Parameters.DeviceBufferMs = settings.DeviceBufferMs;
        Engine.AutoReconnect = settings.AutoReconnect;
        _masterVolume = Math.Round(settings.MasterVolume * 100);
        _masterMuted = settings.MasterMuted;
        _showHandsFree = settings.ShowHandsFree;

        ChoicesView = CollectionViewSource.GetDefaultView(Choices);
        ChoicesView.Filter = FilterChoice;
        ChoicesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DeviceChoiceViewModel.Section)));
        ChoicesView.SortDescriptions.Add(new SortDescription(nameof(DeviceChoiceViewModel.SectionOrder), ListSortDirection.Ascending));
        ChoicesView.SortDescriptions.Add(new SortDescription(nameof(DeviceChoiceViewModel.Name), ListSortDirection.Ascending));

        TogglePlaybackCommand = new AsyncCommand(TogglePlaybackAsync);
        OpenAddPanelCommand = new RelayCommand(OpenAddPanel);
        CloseAddPanelCommand = new RelayCommand(() => IsAddPanelOpen = false);
        AddChosenCommand = new RelayCommand(AddChosen, () => ChosenCount > 0);
        Outputs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(AllMuted));
        MuteAllCommand = new RelayCommand(() => { foreach (var o in Outputs) o.Muted = true; });
        UnmuteAllCommand = new RelayCommand(() => { foreach (var o in Outputs) o.Muted = false; MasterMuted = false; });
        NavigateCommand = new RelayCommand(p => Page = p as string ?? "Home");
        OpenBluetoothSettingsCommand = new RelayCommand(BluetoothConnectionManager.OpenBluetoothSettings);
        OpenSoundSettingsCommand = new RelayCommand(BluetoothConnectionManager.OpenSoundSettings);
        ToggleThemeCommand = new RelayCommand(() => Theme = ThemeService.IsDark ? "Light" : "Dark");
        RefreshDiagnosticsCommand = new RelayCommand(RefreshDiagnostics);
        CopyDiagnosticsCommand = new RelayCommand(() => { RefreshDiagnostics(); Clipboard.SetText(DiagnosticsText); Notice?.Invoke("Diagnostics copied", "Paste them into a bug report or e-mail."); });
        ExportDiagnosticsCommand = new RelayCommand(ExportDiagnostics);
        OpenLogsCommand = new RelayCommand(() => { Directory.CreateDirectory(Log.Directory); Process.Start(new ProcessStartInfo(Log.Directory) { UseShellExecute = true }); });
        ResetConfigCommand = new AsyncCommand(ResetConfigAsync);
        AutoAlignCommand = new RelayCommand(AutoAlign, () => Outputs.Any(o => o.IsPlaying));
        ResetDelaysCommand = new RelayCommand(() => { foreach (var o in Outputs) o.DelayMs = 0; });
        RefreshDevicesCommand = new AsyncCommand(async () =>
        {
            IsSearching = true;
            try
            {
                // Keep the spinner up long enough to be seen, even when Windows answers instantly.
                await Task.WhenAll(_discovery.RefreshAsync(), Task.Delay(1200));
            }
            finally { IsSearching = false; }
            Notice?.Invoke("Device list updated", $"Found {_discovery.Devices.Count(d => d.IsConnected)} connected and {_discovery.Devices.Count(d => d.State == EndpointState.Unplugged)} paired or unplugged devices.");
        });
        AskQuitCommand = new RelayCommand(() => IsQuitConfirmOpen = true);
        CancelQuitCommand = new RelayCommand(() => IsQuitConfirmOpen = false);
        QuitCommand = new RelayCommand(() => { IsQuitConfirmOpen = false; QuitRequested?.Invoke(); });
        QuitDisconnectCommand = new AsyncCommand(QuitAndDisconnectAsync, () => !IsQuitting);
        ReconnectAllCommand = new AsyncCommand(ReconnectSavedDevicesAsync, () => Outputs.Any(o => o.CanConnect));
        ChooseAllConnectedCommand = new RelayCommand(() => { foreach (var c in Choices.Where(c => c.Info.IsConnected && !c.IsSource && FilterChoice(c))) c.IsChosen = true; });

        _uiTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(66) };
        _uiTimer.Tick += (_, _) => Tick();
        StartVolumeFollow();
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(700) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        InitFeatures();
    }

    // ───────────── commands ─────────────
    public ICommand TogglePlaybackCommand { get; }
    public ICommand OpenAddPanelCommand { get; }
    public ICommand CloseAddPanelCommand { get; }
    public ICommand AddChosenCommand { get; }
    public ICommand MuteAllCommand { get; }
    public ICommand UnmuteAllCommand { get; }
    public ICommand NavigateCommand { get; }
    public ICommand OpenBluetoothSettingsCommand { get; }
    public ICommand OpenSoundSettingsCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand RefreshDiagnosticsCommand { get; }
    public ICommand CopyDiagnosticsCommand { get; }
    public ICommand ExportDiagnosticsCommand { get; }
    public ICommand OpenLogsCommand { get; }
    public ICommand ResetConfigCommand { get; }
    public ICommand AutoAlignCommand { get; }
    public ICommand ResetDelaysCommand { get; }
    public ICommand RefreshDevicesCommand { get; }
    public ICommand ChooseAllConnectedCommand { get; }
    public ICommand ReconnectAllCommand { get; }
    /// <summary>Sidebar "Shut down": first asks, then closes AudioFlow completely (not just to the tray).</summary>
    public ICommand AskQuitCommand { get; }
    public ICommand CancelQuitCommand { get; }
    public ICommand QuitCommand { get; }
    /// <summary>Shut down and disconnect the Bluetooth devices in my list (wired devices are left alone).</summary>
    public ICommand QuitDisconnectCommand { get; }
    private bool _isQuitting;
    private string _quittingText = "";
    public bool IsQuitting { get => _isQuitting; private set { if (Set(ref _isQuitting, value)) { OnPropertyChanged(nameof(IsNotQuitting)); CommandManager.InvalidateRequerySuggested(); } } }
    public bool IsNotQuitting => !_isQuitting;
    public string QuittingText { get => _quittingText; private set => Set(ref _quittingText, value); }
    /// <summary>Bluetooth devices from my list that are connected now (what "Disconnect" would affect).</summary>
    public int ConnectedBluetoothCount => Outputs.Count(o => o.CanDisconnect);
    public bool HasConnectedBluetooth => ConnectedBluetoothCount > 0;

    private async Task QuitAndDisconnectAsync()
    {
        var bt = Outputs.Where(o => o.CanDisconnect).ToList();
        IsQuitting = true;
        int i = 0;
        foreach (var o in bt)
        {
            QuittingText = $"Disconnecting {o.Name}… ({++i} of {bt.Count})";
            try { await DisconnectAsync(o); } catch (Exception ex) { Log.Warn($"Disconnect {o.Name} at shutdown: {ex.Message}"); }
        }
        IsQuitConfirmOpen = false;
        QuitRequested?.Invoke();
    }
    public event Action? QuitRequested;
    /// <summary>Show the small always-on-top card.</summary>
    public event Action? MiniRequested;
    private ICommand? _showMini;
    public ICommand ShowMiniCommand => _showMini ??= new RelayCommand(() => MiniRequested?.Invoke());
    private bool _isQuitConfirmOpen;
    public bool IsQuitConfirmOpen
    {
        get => _isQuitConfirmOpen;
        set { if (Set(ref _isQuitConfirmOpen, value)) { OnPropertyChanged(nameof(IsQuitConfirmClosed)); OnPropertyChanged(nameof(QuitQuestion)); OnPropertyChanged(nameof(HasConnectedBluetooth)); OnPropertyChanged(nameof(DisconnectChoiceText)); } }
    }
    public bool IsQuitConfirmClosed => !_isQuitConfirmOpen;
    public string DisconnectChoiceText => ConnectedBluetoothCount == 1 ? "Shut down + disconnect 1 Bluetooth device" : $"Shut down + disconnect {ConnectedBluetoothCount} Bluetooth devices";
    public string QuitQuestion => IsPlaying ? "Stop the sound and close AudioFlow?" : "Close AudioFlow completely?";

    // ───────────── startup ─────────────

    public async Task InitializeAsync(bool launchedAtStartup)
    {
        _discovery.DevicesChanged += _ => _dispatcher.BeginInvoke(OnDevicesChanged);
        await _discovery.StartAsync();
        await Engine.SetSourceAsync(_settings.SourceMode, _settings.SourceDeviceId);
        if (_settings.RememberDevices)
            foreach (var o in _settings.Outputs)
                AddOutputCore(o.Id, o.Name, o.Volume, o.Muted, o.Enabled, o.DelayMs, save: false, starred: o.Starred, kind: o.Kind)
                    ?.SetRoleSilently(Enum.TryParse<ChannelRole>(o.Role, out var role) ? role : ChannelRole.Stereo);
        OnDevicesChanged();
        _loaded = true;
        if (_settings.EnsureNodeId()) SaveNow(); // first run: give this PC its protocol id
        _uiTimer.Start();
        await StartFeaturesAsync();
        await StartPhoneLinkAsync();
        Log.Info($"AudioFlow {AppVersion} started; {_discovery.Devices.Count} endpoints, {Outputs.Count} saved output(s)");
        if (_settings.ResumePlaybackOnLaunch && _settings.WasPlaying && Outputs.Count > 0)
            await StartPlaybackAsync(); // also reconnects Bluetooth devices when that option is on
        else if (_settings.ReconnectOnLaunch)
            await ReconnectSavedDevicesAsync();
    }

    /// <summary>
    /// Asks every saved, enabled Bluetooth device that Windows reports as "paired but not connected"
    /// to connect — one at a time, because the Bluetooth stack handles sequential requests best.
    /// Each card shows "Reconnecting…" and then the real result reported by Windows.
    /// </summary>
    public async Task ReconnectSavedDevicesAsync()
    {
        var todo = Outputs.Where(o => o.Enabled && o.CanConnect).ToList();
        if (todo.Count == 0) return;
        Log.Info($"Reconnecting {todo.Count} saved Bluetooth device(s)");
        int ok = 0;
        IsReconnecting = true;
        try
        {
            for (int i = 0; i < todo.Count; i++)
            {
                var o = todo[i];
                ReconnectingText = todo.Count == 1 ? $"Connecting to {o.Name}…" : $"Connecting to {o.Name}… ({i + 1} of {todo.Count})";
                o.SetBusy("Reconnecting…");
                var r = BluetoothResult.Failed;
                try { r = await _bt.ConnectAsync(o.Id); }
                catch (Exception ex) { Log.Warn($"Reconnect {o.Name}: {ex.Message}"); }
                finally { o.SetBusy(null); }
                bool good = r is BluetoothResult.Connected or BluetoothResult.AlreadyInState;
                if (good) ok++;
                o.ShowResult(ConnectResultText(r), good);
            }
        }
        finally { IsReconnecting = false; }
        ShowReconnectResult(ok == todo.Count
            ? (ok == 1 ? $"{todo[0].Name} is connected" : $"All {ok} devices are connected")
            : ok == 0 ? (todo.Count == 1 ? $"{todo[0].Name} didn't connect. Switch it on, keep it near, then try again."
                                         : "None of them connected. Switch them on, keep them near, then try again.")
                      : $"{ok} of {todo.Count} connected. Switch the others on, then try again.", ok == todo.Count);
        Notice?.Invoke(ok == todo.Count ? "Your devices are back" : "Some devices didn't connect",
            ok == todo.Count ? $"{ok} device{(ok == 1 ? "" : "s")} reconnected."
                             : $"{ok} of {todo.Count} reconnected. Turn the others on and tap Connect on their card.");
    }

    private void OnDevicesChanged()
    {
        PushInventoryToPhones();
        var devices = _discovery.Devices;
        foreach (var o in Outputs) o.UpdateInfo(devices.FirstOrDefault(d => d.Id == o.Id));
        RefreshBatteries();

        // Add-device panel rows (keep instances so checkboxes survive refreshes).
        var visible = devices.Where(d => d.State != EndpointState.NotPresent).ToList();
        foreach (var c in Choices.Where(c => visible.All(d => d.Id != c.Id)).ToList()) Choices.Remove(c);
        foreach (var d in visible)
        {
            var c = Choices.FirstOrDefault(x => x.Id == d.Id);
            if (c == null) Choices.Add(c = new DeviceChoiceViewModel(d)); else if (c.Info != d) c.Info = d;
            c.AlreadyAdded = Outputs.Any(o => o.Id == d.Id);
            c.IsSource = d.Id == CurrentSourceId;
        }
        ChoicesView.Refresh();

        // Source options.
        var def = devices.FirstOrDefault(d => d.IsDefault);
        var opts = new List<SourceOption> { new($"Windows default output{(def != null ? $" ({def.DisplayName})" : "")}", SourceMode.FollowDefault, null) };
        opts.AddRange(devices.Where(d => d.IsConnected).Select(d => new SourceOption(d.DisplayName, SourceMode.SpecificDevice, d.Id)));
        if (!SourceOptions.SequenceEqual(opts))
        {
            SourceOptions.Clear();
            foreach (var o in opts) SourceOptions.Add(o);
        }
        _selectedSource = SourceOptions.FirstOrDefault(o => o.Mode == Engine.SourceMode && o.DeviceId == Engine.SourceDeviceId) ?? SourceOptions.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedSource));

        AvailableCount = devices.Count(d => d.IsConnected);
        UpdateCounts();
        _ = RefreshSourceVolumeAsync();
    }

    private string? CurrentSourceId => Engine.SourceMode == SourceMode.FollowDefault ? _discovery.DefaultDevice?.Id : Engine.SourceDeviceId;

    // ───────────── periodic UI refresh (never touches audio threads beyond reading snapshots) ─────────────

    public void SetWindowVisible(bool visible)
    {
        _fastRefresh = visible;
        _uiTimer.Interval = TimeSpan.FromMilliseconds(visible ? 66 : 1000);
    }

    private int _tickCount;
    private void Tick()
    {
        var snap = Engine.GetSnapshot();
        foreach (var s in snap.Outputs)
            Outputs.FirstOrDefault(o => o.Id == s.DeviceId)?.Update(s, Engine.IsRunning);

        SourcePeak = snap.Source != null ? Math.Min(1, Math.Sqrt(snap.Source.Peak)) : 0;
        string srcName = snap.Source?.Name ?? (_discovery.Devices.FirstOrDefault(d => d.Id == CurrentSourceId)?.DisplayName ?? "No source");
        SourceName = srcName;
        SourceFormat = snap.Source?.Format.ToString() ?? "";
        bool playing = Engine.IsRunning;
        if (IsPlaying != playing) IsPlaying = playing;

        UpdateCounts();
        (StatusText, StatusLevel) = snap.State switch
        {
            EngineState.Running when PlayingCount > 0 => ($"Playing on {PlayingCount} device{(PlayingCount == 1 ? "" : "s")}", "Good"),
            EngineState.Running => (Outputs.Count == 0 ? "Add a device to start" : "Waiting for your devices to connect…", "Warn"),
            EngineState.Starting => ("Starting…", "Busy"),
            EngineState.WaitingForSource => ("Waiting for a speaker or headphones to play from", "Warn"),
            EngineState.Faulted => ("Something went wrong — try Stop and Start again", "Bad"),
            _ => (Outputs.Count == 0 ? "Add audio devices to begin" : "Ready — press Play", "Idle")
        };
        if (++_tickCount % (_fastRefresh ? 15 : 1) == 0) PlaybackChanged?.Invoke(IsPlaying, StatusText);
        if (_tickCount % (_fastRefresh ? 45 : 3) == 0 && Page is "Settings" or "Diagnostics") RefreshCompatibility(snap);
        if (_tickCount % (_fastRefresh ? 15 : 1) == 0) { PruneOutputs(); TickPhone(); }
        TickFeatures();
    }

    private void UpdateCounts()
    {
        SelectedCount = Outputs.Count;
        ConnectedCount = Outputs.Count(o => o.IsConnected);
        PlayingCount = Outputs.Count(o => o.IsPlaying);
        NotConnectedCount = Outputs.Count(o => o.Enabled && o.CanConnect && !o.IsBusy);
    }

    private int _notConnectedCount;
    /// <summary>Saved Bluetooth devices that are paired but not connected (drives the "Reconnect all" banner).</summary>
    public int NotConnectedCount
    {
        get => _notConnectedCount;
        private set { if (Set(ref _notConnectedCount, value)) { OnPropertyChanged(nameof(HasNotConnected)); OnPropertyChanged(nameof(NotConnectedText)); OnPropertyChanged(nameof(ShowReconnectStrip)); OnPropertyChanged(nameof(ShowReconnectButton)); } }
    }
    public bool HasNotConnected => _notConnectedCount > 0;

    private bool _isReconnecting, _isSearching;
    private string _reconnectingText = "";
    /// <summary>True while "Reconnect all" (or reconnect-on-launch) is asking devices to connect.</summary>
    public bool IsReconnecting
    {
        get => _isReconnecting;
        private set
        {
            if (!Set(ref _isReconnecting, value)) return;
            if (value) ReconnectResult = "";
            OnPropertyChanged(nameof(ShowReconnectStrip)); OnPropertyChanged(nameof(IsNotReconnecting));
            OnPropertyChanged(nameof(HasReconnectResult)); OnPropertyChanged(nameof(ShowReconnectPrompt)); OnPropertyChanged(nameof(ShowReconnectButton));
        }
    }
    public bool IsNotReconnecting => !_isReconnecting;
    public string ReconnectingText { get => _reconnectingText; private set => Set(ref _reconnectingText, value); }
    /// <summary>The strip stays up while reconnecting, so the progress is visible where the button was pressed.</summary>
    public bool ShowReconnectStrip => HasNotConnected || IsReconnecting || HasReconnectResult;

    // Result of the last "Reconnect all", shown in the strip for a few seconds (✓ green or ✕ red).
    private string _reconnectResult = "", _reconnectResultLevel = "Good";
    private DispatcherTimer? _reconnectResultTimer;
    public string ReconnectResult { get => _reconnectResult; private set { if (Set(ref _reconnectResult, value)) { OnPropertyChanged(nameof(HasReconnectResult)); OnPropertyChanged(nameof(ShowReconnectStrip)); OnPropertyChanged(nameof(ShowReconnectPrompt)); } } }
    public string ReconnectResultLevel { get => _reconnectResultLevel; private set => Set(ref _reconnectResultLevel, value); }
    public bool HasReconnectResult => _reconnectResult.Length > 0 && !_isReconnecting;
    /// <summary>The normal "1 of your devices isn't connected" text: hidden while working or showing a result.</summary>
    public bool ShowReconnectPrompt => !_isReconnecting && _reconnectResult.Length == 0;
    public bool ShowReconnectButton => HasNotConnected && !_isReconnecting;

    private void ShowReconnectResult(string text, bool good)
    {
        ReconnectResultLevel = good ? "Good" : "Bad";
        ReconnectResult = text;
        _reconnectResultTimer?.Stop();
        _reconnectResultTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(good ? 5 : 9) };
        _reconnectResultTimer.Tick += (_, _) => { _reconnectResultTimer?.Stop(); ReconnectResult = ""; };
        _reconnectResultTimer.Start();
    }
    /// <summary>True while "Find devices" is asking Windows for the device list.</summary>
    public bool IsSearching { get => _isSearching; private set => Set(ref _isSearching, value); }
    public string NotConnectedText => _notConnectedCount == 1 ? "1 of your devices isn't connected" : $"{_notConnectedCount} of your devices aren't connected";

    // ───────────── playback ─────────────

    private async Task TogglePlaybackAsync()
    {
        if (Engine.IsRunning) await StopPlaybackAsync(); else await StartPlaybackAsync();
    }

    public Task TogglePlaybackFromTrayAsync() => TogglePlaybackAsync();

    public async Task StartPlaybackAsync()
    {
        if (Outputs.Count == 0) { OpenAddPanel(); return; }
        await Engine.StartAsync();
        _settings.WasPlaying = true;
        SaveSoon();
        if (_settings.ConnectBluetoothOnStart)
            await ReconnectSavedDevicesAsync();
    }

    public async Task StopPlaybackAsync()
    {
        await Engine.StopAsync();
        _settings.WasPlaying = false;
        SaveSoon();
    }

    // ───────────── device group ─────────────

    private void OpenAddPanel()
    {
        foreach (var c in Choices) { c.IsChosen = false; c.AlreadyAdded = Outputs.Any(o => o.Id == c.Id); c.IsSource = c.Id == CurrentSourceId; }
        SearchText = "";
        IsAddPanelOpen = true;
        UpdateChosenCount();
        _ = _discovery.RefreshAsync();
    }

    public void UpdateChosenCount() => ChosenCount = Choices.Count(c => c.IsChosen);

    private void AddChosen()
    {
        var toConnect = new List<OutputViewModel>();
        foreach (var c in Choices.Where(c => c.IsChosen).ToList())
        {
            var vm = AddOutputCore(c.Id, c.Name, _settings.DefaultVolume, false, true, 0, save: true, starred: false, kind: c.Info.Kind.ToString());
            if (vm != null && vm.CanConnect) toConnect.Add(vm);
            c.AlreadyAdded = true;
        }
        IsAddPanelOpen = false;
        UpdateCounts();
        // You chose these devices, so switched-off Bluetooth ones are asked to connect now (one at a time).
        if (toConnect.Count > 0) _ = ConnectInTurnAsync(toConnect);
    }

    private async Task ConnectInTurnAsync(List<OutputViewModel> list)
    {
        foreach (var o in list) if (Outputs.Contains(o) && o.CanConnect) await ConnectAsync(o, quiet: true);
    }

    private OutputViewModel? AddOutputCore(string id, string name, float volume, bool muted, bool enabled, int delay, bool save, bool starred = false, string? kind = null)
    {
        if (Outputs.Any(o => o.Id == id)) return null;
        Engine.AddOutput(id, name, volume, muted, enabled, delay);
        var vm = new OutputViewModel(this, id, name, volume, muted, enabled, delay) { KnownKind = kind };
        vm.UpdateInfo(_discovery.Find(id));
        vm.SetStarredSilently(starred);
        Outputs.Add(vm);
        if (save) SaveSoon();
        return vm;
    }

    public async Task RemoveOutputAsync(OutputViewModel o)
    {
        await Engine.RemoveOutputAsync(o.Id);
        Outputs.Remove(o);
        var c = Choices.FirstOrDefault(c => c.Id == o.Id);
        if (c != null) c.AlreadyAdded = false;
        UpdateCounts();
        SaveSoon();
    }

    public async Task ConnectAsync(OutputViewModel o) => await ConnectAsync(o, quiet: false);

    private async Task ConnectAsync(OutputViewModel o, bool quiet)
    {
        o.SetBusy("Connecting…");
        try
        {
            var r = await _bt.ConnectAsync(o.Id);
            o.ShowResult(ConnectResultText(r), r is BluetoothResult.Connected or BluetoothResult.AlreadyInState);
            if (!quiet || r != BluetoothResult.Connected)
            {
                string msg = r switch
                {
                    BluetoothResult.Connected or BluetoothResult.AlreadyInState => $"{o.Name} is connected.",
                    BluetoothResult.TimedOut => $"{o.Name} didn't connect. Make sure it's switched on, in range and not connected to another device (e.g. your phone).",
                    BluetoothResult.NotSupported => $"Windows' driver for {o.Name} doesn't support connecting from apps. Use Bluetooth settings instead.",
                    _ => $"Couldn't connect {o.Name}."
                };
                Notice?.Invoke(r is BluetoothResult.Connected or BluetoothResult.AlreadyInState ? "Connected" : "Not connected", msg);
            }
        }
        finally { o.SetBusy(null); }
    }

    /// <summary>Short result shown on the device card. Only "Connected" when Windows confirmed it.</summary>
    private static string ConnectResultText(BluetoothResult r) => r switch
    {
        BluetoothResult.Connected => "Connected",
        BluetoothResult.AlreadyInState => "Already connected",
        BluetoothResult.TimedOut => "Didn't connect — switch it on and keep it near",
        BluetoothResult.NotSupported => "Can't connect from apps — use Bluetooth settings",
        BluetoothResult.NotBluetooth => "Not a Bluetooth device",
        _ => "Connection failed — try again",
    };

    public async Task DisconnectAsync(OutputViewModel o)
    {
        o.SetBusy("Disconnecting…");
        try
        {
            var r = await _bt.DisconnectAsync(o.Id);
            if (r is not (BluetoothResult.Disconnected or BluetoothResult.AlreadyInState))
                Notice?.Invoke("Still connected", $"Windows did not confirm that {o.Name} disconnected ({r}).");
        }
        finally { o.SetBusy(null); }
    }

    /// <summary>Reconnect: Bluetooth link if it's down, otherwise reopen the audio stream.</summary>
    public async Task ReconnectAsync(OutputViewModel o)
    {
        if (o.CanConnect) { await ConnectAsync(o, quiet: false); return; }
        await Engine.RestartOutputAsync(o.Id);
    }

    public async Task IdentifyAsync(OutputViewModel o)
    {
        try { await TestTone.PlayAsync(_discovery, o.Id, 880, 0.12f, TimeSpan.FromMilliseconds(700)); }
        catch (Exception ex) { Notice?.Invoke("Test sound failed", ex.Message); }
    }

    /// <summary>
    /// Estimates per-device delay so every output lines up with the slowest one. Windows does not report
    /// the radio/codec latency inside Bluetooth devices, so a typical A2DP figure is added; fine-tune by ear.
    /// </summary>
    private void AutoAlign()
    {
        var playing = Outputs.Where(o => o.IsPlaying).ToList();
        if (playing.Count < 2) return;
        var est = playing.ToDictionary(o => o, o => o.LatencyMs - o.DelayMs + (o.IsBluetooth ? 180 : 0));
        double max = est.Values.Max();
        foreach (var (o, lat) in est) o.DelayMs = (int)Math.Round(max - lat);
        Notice?.Invoke("Delays estimated", "Bluetooth latency can't be measured by Windows; adjust each device's delay by ear if needed.");
    }

    // ───────────── source ─────────────

    public SourceOption? SelectedSource
    {
        get => _selectedSource;
        set
        {
            if (value == null || value == _selectedSource) return;
            _selectedSource = value;
            OnPropertyChanged();
            _settings.SourceMode = value.Mode;
            _settings.SourceDeviceId = value.DeviceId;
            SaveSoon();
            _ = ChangeSourceAsync(value);
        }
    }

    private async Task ChangeSourceAsync(SourceOption value)
    {
        await Engine.SetSourceAsync(value.Mode, value.DeviceId);
        OnDevicesChanged();
    }

    private async Task RefreshSourceVolumeAsync()
    {
        var id = CurrentSourceId;
        if (id == null) { SourceWindowsVolume = -1; return; }
        var v = await EndpointVolume.GetAsync(_discovery, id);
        _sourceIsBusy = true;
        SourceWindowsVolume = v is { } x ? Math.Round(x.Level * 100) : -1;
        SourceWindowsMuted = v?.Muted ?? false;
        _sourceIsBusy = false;
    }

    /// <summary>The source device's Windows volume (explicit user control; -1 when unknown).</summary>
    public double SourceWindowsVolume
    {
        get => _sourceWindowsVolume;
        set
        {
            if (Set(ref _sourceWindowsVolume, value) && !_sourceIsBusy && value >= 0 && CurrentSourceId is { } id)
            {
                _ = EndpointVolume.SetAsync(_discovery, id, (float)(value / 100), null);
            }
        }
    }

    public bool SourceWindowsMuted
    {
        get => _sourceWindowsMuted;
        set
        {
            if (Set(ref _sourceWindowsMuted, value) && !_sourceIsBusy && CurrentSourceId is { } id)
                _ = EndpointVolume.SetAsync(_discovery, id, null, value);
        }
    }

    // ───────────── bindable state ─────────────

    public string Page { get => _page; set { if (Set(ref _page, value) && value is "Settings" or "Diagnostics") RefreshDiagnostics(); } }
    public bool IsPlaying { get => _isPlaying; private set => Set(ref _isPlaying, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string StatusLevel { get => _statusLevel; private set => Set(ref _statusLevel, value); }
    public string SourceName { get => _sourceName; private set => Set(ref _sourceName, value); }
    public string SourceFormat { get => _sourceFormat; private set => Set(ref _sourceFormat, value); }
    public double SourcePeak { get => _sourcePeak; private set => Set(ref _sourcePeak, value); }
    public int AvailableCount { get => _availableCount; private set => Set(ref _availableCount, value); }
    public int SelectedCount { get => _selectedCount; private set => Set(ref _selectedCount, value); }
    public int ConnectedCount { get => _connectedCount; private set => Set(ref _connectedCount, value); }
    public int PlayingCount { get => _playingCount; private set => Set(ref _playingCount, value); }
    public int ChosenCount { get => _chosenCount; private set { if (Set(ref _chosenCount, value)) CommandManager.InvalidateRequerySuggested(); } }
    public bool IsAddPanelOpen { get => _isAddPanelOpen; set => Set(ref _isAddPanelOpen, value); }
    public string DiagnosticsText { get => _diagnosticsText; private set => Set(ref _diagnosticsText, value); }

    public string SearchText
    {
        get => _searchText;
        set { if (Set(ref _searchText, value)) ChoicesView.Refresh(); }
    }

    public string Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value)) ChoicesView.Refresh(); }
    }

    public bool ShowHandsFree
    {
        get => _showHandsFree;
        set { if (Set(ref _showHandsFree, value)) { _settings.ShowHandsFree = value; ChoicesView.Refresh(); SaveSoon(); } }
    }

    private bool FilterChoice(object o)
    {
        var c = (DeviceChoiceViewModel)o;
        if (!_showHandsFree && c.Info.Kind == DeviceKind.BluetoothHandsFree) return false;
        if (_filter != "All" && c.Category != _filter) return false;
        return string.IsNullOrWhiteSpace(_searchText) ||
               c.Name.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase) ||
               c.KindLabel.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase);
    }

    public double MasterVolume
    {
        get => _masterVolume;
        set
        {
            if (Set(ref _masterVolume, Math.Clamp(Math.Round(value), 0, 100)))
            {
                Engine.Parameters.MasterVolume = (float)(_masterVolume / 100);
                _settings.MasterVolume = (float)(_masterVolume / 100);
                OnPropertyChanged(nameof(MasterVolumeText));
                ApplySourceLevel();
                SaveSoon();
            }
        }
    }
    public string MasterVolumeText => $"{_masterVolume:0}%";

    public bool MasterMuted
    {
        get => _masterMuted;
        set { if (Set(ref _masterMuted, value)) { Engine.Parameters.MasterMuted = value; _settings.MasterMuted = value; ApplySourceMute(); OnPropertyChanged(nameof(AllMuted)); SaveSoon(); } }
    }

    // ───────────── settings (proxied) ─────────────

    public string Theme
    {
        get => _settings.Theme;
        set
        {
            if (_settings.Theme == value) return;
            _settings.Theme = value;
            ThemeService.Apply(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDarkTheme));
            SaveSoon();
        }
    }
    public bool IsDarkTheme => ThemeService.IsDark;

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set { _settings.StartWithWindows = value; StartupService.Set(value); OnPropertyChanged(); SaveSoon(); }
    }
    public bool StartMinimized { get => _settings.StartMinimized; set { _settings.StartMinimized = value; OnPropertyChanged(); SaveSoon(); } }
    public bool MinimizeToTray { get => _settings.MinimizeToTray; set { _settings.MinimizeToTray = value; OnPropertyChanged(); SaveSoon(); } }
    public bool RememberDevices { get => _settings.RememberDevices; set { _settings.RememberDevices = value; OnPropertyChanged(); SaveSoon(); } }
    public bool ReconnectOnLaunch { get => _settings.ReconnectOnLaunch; set { _settings.ReconnectOnLaunch = value; OnPropertyChanged(); SaveSoon(); } }
    public bool ResumePlaybackOnLaunch { get => _settings.ResumePlaybackOnLaunch; set { _settings.ResumePlaybackOnLaunch = value; OnPropertyChanged(); SaveSoon(); } }
    public bool ConnectBluetoothOnStart { get => _settings.ConnectBluetoothOnStart; set { _settings.ConnectBluetoothOnStart = value; OnPropertyChanged(); SaveSoon(); } }
    public bool AutoReconnect
    {
        get => _settings.AutoReconnect;
        set { _settings.AutoReconnect = value; Engine.AutoReconnect = value; OnPropertyChanged(); SaveSoon(); }
    }
    public double DefaultVolumePercent
    {
        get => Math.Round(_settings.DefaultVolume * 100);
        set { _settings.DefaultVolume = (float)Math.Clamp(value / 100, 0, 1); OnPropertyChanged(); SaveSoon(); }
    }
    public double DefaultVolume => Math.Round(_settings.DefaultVolume * 100);
    public double BaseLatencyMs
    {
        get => _settings.BaseLatencyMs;
        set
        {
            int v = (int)Math.Round(value / 10) * 10;
            if (v == _settings.BaseLatencyMs) return;
            _settings.BaseLatencyMs = v; Engine.Parameters.BaseLatencyMs = v; OnPropertyChanged(); SaveSoon();
        }
    }
    public double DeviceBufferMs
    {
        get => _settings.DeviceBufferMs;
        set
        {
            int v = (int)Math.Round(value / 10) * 10;
            if (v == _settings.DeviceBufferMs) return;
            _settings.DeviceBufferMs = v; Engine.Parameters.DeviceBufferMs = v; OnPropertyChanged(); SaveSoon();
        }
    }

    // ───────────── diagnostics ─────────────

    private void RefreshCompatibility(EngineSnapshot snap)
    {
        var items = CompatibilityReport.Evaluate(_discovery.Devices, snap, Outputs.Select(o => o.Id).ToList());
        if (items.SequenceEqual(Compatibility)) return;
        Compatibility.Clear();
        foreach (var i in items) Compatibility.Add(i);
    }

    private void RefreshDiagnostics()
    {
        var snap = Engine.GetSnapshot();
        RefreshCompatibility(snap);
        DiagnosticsText = CompatibilityReport.BuildText(_discovery.Devices, snap, Outputs.Select(o => o.Id).ToList(), AppVersion);
    }

    private void ExportDiagnostics()
    {
        RefreshDiagnostics();
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"AudioFlow-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = "Text file|*.txt",
        };
        if (dlg.ShowDialog() == true)
        {
            File.WriteAllText(dlg.FileName, DiagnosticsText);
            Notice?.Invoke("Diagnostics saved", dlg.FileName);
        }
    }

    private async Task ResetConfigAsync()
    {
        var r = MessageBox.Show("Reset AudioFlow? Playback stops, the device list is cleared and all settings return to defaults. Windows settings are not touched.",
            "Reset configuration", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (r != MessageBoxResult.OK) return;
        await Engine.StopAsync();
        foreach (var o in Outputs.ToList()) await Engine.RemoveOutputAsync(o.Id);
        Outputs.Clear();
        var d = new AppSettings();
        foreach (var p in typeof(AppSettings).GetProperties()) p.SetValue(_settings, p.GetValue(d));
        StartupService.Set(false);
        Engine.Parameters.MasterVolume = 1; Engine.Parameters.MasterMuted = false;
        Engine.Parameters.BaseLatencyMs = d.BaseLatencyMs; Engine.Parameters.DeviceBufferMs = d.DeviceBufferMs;
        Engine.AutoReconnect = d.AutoReconnect;
        await Engine.SetSourceAsync(d.SourceMode, null);
        _masterVolume = 100; _masterMuted = false; _showHandsFree = false;
        ThemeService.Apply(d.Theme);
        OnPropertyChanged(string.Empty);
        OnDevicesChanged();
        SaveNow();
    }

    // ───────────── persistence ─────────────

    public void SaveSoon() { _saveTimer.Stop(); _saveTimer.Start(); }

    /// <summary>
    /// Settings are written only after the saved device group has been loaded. Saving earlier would replace
    /// the saved group with the still-empty list on screen.
    /// </summary>
    private bool _loaded;

    public void SaveNow()
    {
        if (!_loaded) return;
        _settings.Outputs = Outputs.Select(o => new OutputSetting
        {
            Id = o.Id, Name = o.Name, Volume = (float)(o.Volume / 100), Muted = o.Muted, Enabled = o.Enabled, DelayMs = o.DelayMs,
            Starred = o.IsStarred, Kind = o.KnownKind, Role = o.Role == ChannelRole.Stereo ? null : o.Role.ToString()
        }).ToList();
        try { SettingsStore.Save(_settings); }
        catch (Exception ex) { Log.Error("Saving settings failed", ex); }
    }

    public void Dispose()
    {
        _uiTimer.Stop();
        _saveTimer.Stop();
        _followTimer?.Stop();
        RestoreSourceOnExit();
        try { _phone?.DisposeAsync().AsTask().Wait(2000); } catch { }
        _pairing?.Dispose();
        SaveNow();
        _mediaService?.Dispose();
        Engine.Dispose();
        _discovery.Dispose();
        _com.Dispose();
    }
}
