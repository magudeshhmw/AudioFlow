using System.Collections.ObjectModel;
using System.Windows.Input;
using AudioFlow.Core.Settings;

namespace AudioFlow.App.ViewModels;

/// <summary>One scene tile: a saved setup (devices, volumes, EQ, latency) or, until saved, a suggestion.</summary>
public sealed class SceneViewModel : ObservableObject
{
    private readonly ScenesViewModel _owner;
    private bool _isActive;
    public SceneSetting Model { get; }
    public string Glyph { get; }
    public string Suggestion { get; }

    public SceneViewModel(ScenesViewModel owner, SceneSetting model, string glyph, string suggestion)
    {
        _owner = owner;
        Model = model;
        Glyph = glyph;
        Suggestion = suggestion;
        ApplyCommand = new RelayCommand(() => _owner.Apply(this), () => Model.IsSaved || Suggestion.Length > 0);
        SaveCommand = new RelayCommand(() => _owner.SaveCurrent(this));
    }

    public ICommand ApplyCommand { get; }
    public ICommand SaveCommand { get; }
    public string Name => Model.Name;
    public bool IsSaved => Model.IsSaved;
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }
    public string Summary => Model.IsSaved
        ? $"{Model.Outputs.Count(o => o.Enabled)} device{(Model.Outputs.Count(o => o.Enabled) == 1 ? "" : "s")} · EQ {(Model.EqEnabled ? Model.EqPreset : "off")}"
        : Suggestion.Length > 0 ? Suggestion : "Not set up yet";
    public void Refresh() { OnPropertyChanged(nameof(IsSaved)); OnPropertyChanged(nameof(Summary)); }
}

/// <summary>
/// Scenes: Music, Movie, Gaming, Meeting, Desk, Party, Custom.
/// A saved scene restores exactly what was saved. An unsaved built-in scene only applies its suggestion
/// (EQ and latency, or "all devices on" for Party) and leaves the device group as it is.
/// </summary>
public sealed class ScenesViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly AppSettings _settings;

    private static readonly (string Name, string Glyph, string Suggestion, string Eq, bool EqOn, int? Latency)[] BuiltIn =
    [
        ("Music", "\uE8D6", "Suggested: Pop EQ", "Pop", true, null),
        ("Movie", "\uE8B2", "Suggested: Movie EQ, extra buffer", "Movie", true, 120),
        ("Gaming", "\uE7FC", "Suggested: Gaming EQ, low latency", "Gaming", true, 50),
        ("Meeting", "\uE8F2", "Suggested: Vocal EQ for clear voices", "Vocal", true, null),
        ("Desk", "\uE7F4", "Suggested: neutral sound", "Flat", false, 80),
        ("Party", "\uE8D7", "Turns every device on, Bass EQ", "Bass", true, null),
        ("Custom", "\uE710", "", "Flat", false, null),
    ];

    public ObservableCollection<SceneViewModel> Scenes { get; } = new();

    public ScenesViewModel(MainViewModel main, AppSettings settings)
    {
        _main = main;
        _settings = settings;
        foreach (var b in BuiltIn)
        {
            var model = settings.Scenes.FirstOrDefault(s => s.Name == b.Name);
            if (model == null)
            {
                model = new SceneSetting { Name = b.Name, EqPreset = b.Eq, EqEnabled = b.EqOn, BaseLatencyMs = b.Latency };
                settings.Scenes.Add(model);
            }
            Scenes.Add(new SceneViewModel(this, model, b.Glyph, b.Suggestion) { IsActive = settings.ActiveScene == b.Name });
        }
    }

    public string? ActiveName => _settings.ActiveScene;

    internal void Apply(SceneViewModel scene)
    {
        var m = scene.Model;
        int missing = 0;
        if (m.IsSaved)
        {
            missing = _main.ApplyOutputsFromScene(m.Outputs);
            _main.MasterVolume = Math.Round(m.MasterVolume * 100);
            _main.MasterMuted = m.MasterMuted;
        }
        else if (m.Name == "Party")
        {
            foreach (var o in _main.Outputs) { o.Enabled = true; o.Muted = false; }
        }
        _main.Equalizer.ApplyPreset(m.EqPreset, m.EqEnabled);
        if (m.BaseLatencyMs is int lat) _main.BaseLatencyMs = lat;

        _settings.ActiveScene = m.Name;
        foreach (var s in Scenes) s.IsActive = s == scene;
        OnPropertyChanged(nameof(ActiveName));
        _main.SaveSoon();
        _main.Notify($"{m.Name} scene on", missing > 0
            ? $"{missing} device{(missing == 1 ? "" : "s")} from this scene isn't available right now."
            : m.IsSaved ? "Your saved devices, volumes and sound are restored." : scene.Suggestion);
    }

    internal void SaveCurrent(SceneViewModel scene)
    {
        var m = scene.Model;
        m.Outputs = _main.Outputs.Select(o => new OutputSetting
        {
            Id = o.Id, Name = o.Name, Volume = (float)(o.Volume / 100), Muted = o.Muted, Enabled = o.Enabled, DelayMs = o.DelayMs
        }).ToList();
        m.MasterVolume = (float)(_main.MasterVolume / 100);
        m.MasterMuted = _main.MasterMuted;
        m.EqPreset = _main.Equalizer.Preset;
        m.EqEnabled = _main.Equalizer.Enabled;
        m.BaseLatencyMs = (int)_main.BaseLatencyMs;
        m.IsSaved = true;
        m.SavedAt = DateTime.Now;
        scene.Refresh();
        _settings.ActiveScene = m.Name;
        foreach (var s in Scenes) s.IsActive = s == scene;
        _main.SaveSoon();
        _main.Notify($"Saved to {m.Name}", "Choose this scene any time to get this exact setup back.");
    }
}
