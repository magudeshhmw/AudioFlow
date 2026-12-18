using System.Windows;
using System.Windows.Input;
using AudioFlow.App.Services;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Settings;

namespace AudioFlow.App.ViewModels;

public sealed record CategoryOption(DeviceCategory Value, string Label);

/// <summary>v2 features: media center, equalizer, scenes, device details, categories, battery.</summary>
public sealed partial class MainViewModel
{
    private MediaSessionService? _mediaService;
    private OutputViewModel? _selectedDevice;
    private Dictionary<Guid, int> _batteries = new();
    private bool _batteryBusy;

    public MediaCenterViewModel Media { get; private set; } = null!;
    public EqualizerViewModel Equalizer { get; private set; } = null!;
    public ScenesViewModel SceneList { get; private set; } = null!;

    public ICommand OpenDeviceCommand { get; private set; } = null!;
    public ICommand SetThemeCommand { get; private set; } = null!;
    public ICommand ResetCategoryCommand { get; private set; } = null!;

    public IReadOnlyList<CategoryOption> CategoryOptions { get; } =
        Enum.GetValues<DeviceCategory>().Select(c => new CategoryOption(c, DeviceCategoryInference.Label(c))).ToList();

    private void InitFeatures()
    {
        _mediaService = new MediaSessionService(_dispatcher);
        Media = new MediaCenterViewModel(_mediaService, (t, m) => Notice?.Invoke(t, m));
        Equalizer = new EqualizerViewModel(Engine.Parameters, _settings, SaveSoon);
        SceneList = new ScenesViewModel(this, _settings);
        OpenDeviceCommand = new RelayCommand(p => { if (p is OutputViewModel o) { SelectedDevice = o; Page = "DeviceDetails"; } });
        SetThemeCommand = new RelayCommand(p => { if (p is string t) Theme = t; });
        ResetCategoryCommand = new RelayCommand(() => { if (_selectedDevice != null) SetCategory(_selectedDevice, null); });
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IsDarkTheme)) { OnPropertyChanged(nameof(IsLightMode)); OnPropertyChanged(nameof(IsDarkMode)); } };
        Outputs.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(HasOutputs)); OnPropertyChanged(nameof(DevicesHeader)); };
    }

    private async Task StartFeaturesAsync()
    {
        if (_mediaService != null) await _mediaService.StartAsync();
        RefreshBatteries();
    }

    public bool IsLightMode { get => !IsDarkTheme; set { if (value) Theme = "Light"; } }
    public bool IsDarkMode { get => IsDarkTheme; set { if (value) Theme = "Dark"; } }

    public void Notify(string title, string text) => Notice?.Invoke(title, text);

    public bool HasOutputs => Outputs.Count > 0;
    public string DevicesHeader => $"All Devices ({Outputs.Count(o => o.IsConnected)} connected)";
    public string Greeting => _settings.Outputs.Count > 0 ? "Welcome back!" : "Welcome to AudioFlow";
    public string GreetingSub => IsPlaying ? $"Playing on {PlayingCount} device{(PlayingCount == 1 ? "" : "s")}" : "Your audio ecosystem is ready";

    // ───── device details ─────
    public OutputViewModel? SelectedDevice
    {
        get => _selectedDevice;
        set { if (Set(ref _selectedDevice, value)) OnPropertyChanged(nameof(SelectedCategoryOption)); }
    }

    public CategoryOption? SelectedCategoryOption
    {
        get => _selectedDevice == null ? null : CategoryOptions.FirstOrDefault(c => c.Value == _selectedDevice.Category);
        set { if (_selectedDevice != null && value != null && value.Value != _selectedDevice.Category) SetCategory(_selectedDevice, value.Value); }
    }

    // ───── categories ─────
    public DeviceCategory CategoryFor(AudioDeviceInfo info) =>
        _settings.CategoryOverrides.TryGetValue(info.Id, out var c) ? c : info.Category;

    public bool HasCategoryOverride(string id) => _settings.CategoryOverrides.ContainsKey(id);

    public void SetCategory(OutputViewModel o, DeviceCategory? category)
    {
        if (category is DeviceCategory c) _settings.CategoryOverrides[o.Id] = c;
        else _settings.CategoryOverrides.Remove(o.Id);
        o.RefreshCategory();
        OnPropertyChanged(nameof(SelectedCategoryOption));
        SaveSoon();
    }

    // ───── battery (read off the UI thread, ~every 30 s) ─────
    private void RefreshBatteries()
    {
        if (_batteryBusy) return;
        _batteryBusy = true;
        Task.Run(BatteryReader.ReadAll).ContinueWith(t =>
        {
            _batteryBusy = false;
            if (t.IsCompletedSuccessfully) _dispatcher.BeginInvoke(() => { _batteries = t.Result; ApplyBatteries(); });
        });
    }

    private void ApplyBatteries()
    {
        foreach (var o in Outputs)
            o.Battery = o.Info is { IsConnected: true, ContainerId: Guid g } && _batteries.TryGetValue(g, out int lv) ? lv : null;
    }

    private int _featureTick;
    private void TickFeatures()
    {
        if (++_featureTick % 15 == 0) Media?.Tick();               // ~1 s while visible
        if (_featureTick % (15 * 30) == 0) RefreshBatteries();       // ~30 s
        if (_featureTick % 15 == 0) { OnPropertyChanged(nameof(GreetingSub)); OnPropertyChanged(nameof(DevicesHeader)); }
    }

    // ───── scenes ─────
    /// <summary>Restores a saved scene's device group. Returns how many of its devices aren't present.</summary>
    internal int ApplyOutputsFromScene(IReadOnlyList<OutputSetting> scene)
    {
        int missing = 0;
        foreach (var o in Outputs)
        {
            var s = scene.FirstOrDefault(x => x.Id == o.Id);
            if (s == null) { o.Enabled = false; continue; }
            o.Enabled = s.Enabled;
            o.Volume = Math.Round(s.Volume * 100);
            o.Muted = s.Muted;
            o.DelayMs = s.DelayMs;
        }
        foreach (var s in scene.Where(s => Outputs.All(o => o.Id != s.Id)))
        {
            if (_discovery.Devices.Any(d => d.Id == s.Id && d.State != EndpointState.NotPresent))
                AddOutputCore(s.Id, s.Name, s.Volume, s.Muted, s.Enabled, s.DelayMs, save: true);
            else missing++;
        }
        return missing;
    }
}
