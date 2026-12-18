using System.Collections.ObjectModel;
using System.Windows.Input;
using AudioFlow.Core.Dsp;
using AudioFlow.Core.Engine;
using AudioFlow.Core.Settings;

namespace AudioFlow.App.ViewModels;

public sealed class EqBandViewModel : ObservableObject
{
    private readonly EqualizerViewModel _owner;
    private double _gain;
    public EqBandViewModel(EqualizerViewModel owner, int index, double gain) { _owner = owner; Index = index; _gain = gain; }
    public int Index { get; }
    public string Label => EqualizerSettings.Bands[Index] >= 1000 ? $"{EqualizerSettings.Bands[Index] / 1000}k" : $"{EqualizerSettings.Bands[Index]}";
    public double Gain
    {
        get => _gain;
        set { if (Set(ref _gain, Math.Round(Math.Clamp(value, -12, 12)))) { OnPropertyChanged(nameof(GainText)); _owner.OnBandChanged(); } }
    }
    public string GainText => _gain > 0 ? $"+{_gain:0}" : $"{_gain:0}";
    internal void SetSilently(double g) { _gain = g; OnPropertyChanged(nameof(Gain)); OnPropertyChanged(nameof(GainText)); }
}

/// <summary>Equalizer for everything AudioFlow plays. Changes apply to the running engine within ~10 ms.</summary>
public sealed class EqualizerViewModel : ObservableObject
{
    private readonly EngineParameters _engine;
    private readonly AppSettings _settings;
    private readonly Action _save;
    private bool _enabled, _bassBoost, _loudness, _widening, _loading;
    private string _preset;

    public ObservableCollection<EqBandViewModel> Bands { get; } = new();
    public IReadOnlyList<string> Presets { get; } = EqualizerSettings.Presets.Keys.Append("Custom").ToList();

    public EqualizerViewModel(EngineParameters engine, AppSettings settings, Action save)
    {
        _engine = engine;
        _settings = settings;
        _save = save;
        var s = settings.Equalizer ?? EqualizerSettings.Flat;
        _enabled = s.Enabled;
        _preset = s.Preset;
        _bassBoost = s.BassBoostDb > 0;
        _loudness = s.Loudness;
        _widening = s.StereoWidth > 1f;
        for (int i = 0; i < EqualizerSettings.Bands.Length; i++)
            Bands.Add(new EqBandViewModel(this, i, i < s.GainsDb.Length ? s.GainsDb[i] : 0));
        ResetCommand = new RelayCommand(() => { Preset = "Flat"; BassBoost = Loudness = Widening = false; });
        Apply();
    }

    public ICommand ResetCommand { get; }

    public bool Enabled { get => _enabled; set { if (Set(ref _enabled, value)) Apply(); } }
    public bool BassBoost { get => _bassBoost; set { if (Set(ref _bassBoost, value)) Apply(); } }
    public bool Loudness { get => _loudness; set { if (Set(ref _loudness, value)) Apply(); } }
    public bool Widening { get => _widening; set { if (Set(ref _widening, value)) Apply(); } }

    public string Preset
    {
        get => _preset;
        set
        {
            if (!Set(ref _preset, value)) return;
            if (EqualizerSettings.Presets.TryGetValue(value, out var g))
            {
                _loading = true;
                for (int i = 0; i < Bands.Count; i++) Bands[i].SetSilently(g[i]);
                _loading = false;
            }
            if (value != "Flat" && value != "Custom" && !_enabled) { _enabled = true; OnPropertyChanged(nameof(Enabled)); }
            Apply();
        }
    }

    internal void OnBandChanged()
    {
        if (_loading) return;
        if (_preset != "Custom") { _preset = "Custom"; OnPropertyChanged(nameof(Preset)); }
        if (!_enabled) { _enabled = true; OnPropertyChanged(nameof(Enabled)); }
        Apply();
    }

    /// <summary>Applies a scene's EQ (preset name + on/off).</summary>
    public void ApplyPreset(string preset, bool enabled)
    {
        Preset = EqualizerSettings.Presets.ContainsKey(preset) ? preset : "Flat";
        Enabled = enabled;
    }

    private void Apply()
    {
        var s = new EqualizerSettings
        {
            Enabled = _enabled,
            Preset = _preset,
            GainsDb = Bands.Select(b => (float)b.Gain).ToArray(),
            BassBoostDb = _bassBoost ? 6 : 0,
            Loudness = _loudness,
            StereoWidth = _widening ? 1.4f : 1f,
        };
        _engine.Equalizer = s;
        _settings.Equalizer = s;
        _save();
    }
}
