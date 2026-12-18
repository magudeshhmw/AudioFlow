using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using AudioFlow.Core.Calibration;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;

namespace AudioFlow.App.ViewModels;

/// <summary>Source-device volume, the "Mute all" switch, and "Speakers in the same room" (microphone alignment).</summary>
public sealed partial class MainViewModel
{
    // ───────────── Master = the Windows volume (keyboard volume keys), both ways ─────────────
    //
    // Windows plays straight to the source device and applies its own volume there; AudioFlow's copy is taken
    // before that volume. So Master mirrors the source device's Windows volume: the volume keys move Master
    // (and with it every AudioFlow device), and moving Master moves the Windows volume. Windows mute likewise
    // mirrors Master mute. The source device's own switch and Mute also work through Windows mute.

    private DispatcherTimer? _followTimer;
    private string? _followId;
    private float _lastLevel = -1;
    private bool? _lastMute;
    private DateTime _lastWriteUtc;
    private bool _fromWindows, _polling, _showSourceStrip;
    private int _followTicks;

    public void SetDeviceWindowsVolume(string id, float level) => _ = EndpointVolume.SetAsync(_discovery, id, level, null);
    public void SetDeviceWindowsMute(string id, bool muted) => _ = EndpointVolume.SetAsync(_discovery, id, null, muted);

    /// <summary>"Play from this device": makes it the Windows output, on the user's press only.</summary>
    public async Task MakeMainAsync(OutputViewModel o)
    {
        o.SetBusy("Making it the main device…");
        bool ok = await MainOutput.SetAsync(_discovery, o.Id);
        o.SetBusy(null);
        o.ShowResult(ok ? "Windows now plays here" : "Windows didn't accept it — choose it in the taskbar sound menu", ok);
    }
    /// <summary>Show the "audio source" strip only when that device isn't already one of the cards.</summary>
    public bool ShowSourceStrip => _showSourceStrip;
    /// <summary>Device AudioFlow muted in Windows because its card was switched off or muted (to give back later).</summary>
    private string? _mutedForCardId;

    /// <summary>The card of the device Windows plays to directly (the audio source), if it's in the group.</summary>
    public OutputViewModel? SourceCard => Outputs.FirstOrDefault(o => o.IsSource);

    private void StartVolumeFollow()
    {
        _followTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        _followTimer.Tick += async (_, _) => await FollowWindowsVolumeAsync();
        _followTimer.Start();
    }

    private async Task FollowWindowsVolumeAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var id = CurrentSourceId;
            foreach (var o in Outputs) o.SetIsSource(o.Id == id);
            bool strip = id != null && SourceCard == null;
            if (strip != _showSourceStrip) { _showSourceStrip = strip; OnPropertyChanged(nameof(ShowSourceStrip)); }

            // every other device: its slider shows its real (Windows / Bluetooth) volume, twice a second
            if (++_followTicks % 2 == 0)
                foreach (var o in Outputs.Where(o => !o.IsSource && o.IsConnected).ToList())
                {
                    if (DateTime.UtcNow - o.LastVolumeWriteUtc < TimeSpan.FromMilliseconds(700)) continue;
                    var dv = await EndpointVolume.GetAsync(_discovery, o.Id);
                    if (dv is { } y && (!o.UsesWindowsVolume || Math.Abs(y.Level * 100 - o.Volume) >= 1 || y.Muted != o.IsWindowsMuted))
                        o.AdoptWindowsVolume(y.Level, y.Muted);
                }
            if (id != _followId)
            {
                // the source changed (e.g. headphones switched off): give back a mute we set on the old one
                if (_mutedForCardId != null && _mutedForCardId != id)
                {
                    var old = _mutedForCardId; _mutedForCardId = null;
                    await EndpointVolume.SetAsync(_discovery, old, null, false);
                }
                _followId = id; _lastLevel = -1; _lastMute = null;
            }
            if (id == null) return;
            var v = await EndpointVolume.GetAsync(_discovery, id);
            if (v is not { } x || id != _followId) return;
            bool settling = DateTime.UtcNow - _lastWriteUtc < TimeSpan.FromMilliseconds(600);

            if (_lastLevel < 0 || (!settling && Math.Abs(x.Level - _lastLevel) > 0.004f))
            {
                _lastLevel = x.Level;
                _fromWindows = true;
                try { MasterVolume = Math.Round(x.Level * 100); } finally { _fromWindows = false; }
            }
            bool wantCardMute = SourceCard is { } c && (!c.Enabled || c.Muted);
            if (_lastMute == null || (!settling && x.Muted != _lastMute))
            {
                bool first = _lastMute == null;
                _lastMute = x.Muted;
                _fromWindows = true;
                try
                {
                    if (!x.Muted || !wantCardMute) MasterMuted = x.Muted && !(first && wantCardMute);
                    if (!x.Muted && !first && SourceCard is { Muted: true } sc) sc.Muted = false; // volume-key unmute
                }
                finally { _fromWindows = false; }
                if (wantCardMute != x.Muted && (!x.Muted || !first)) ApplySourceMute();
                else if (first && wantCardMute) ApplySourceMute();
            }
        }
        catch (Exception ex) { Log.Warn("Following the Windows volume failed: " + ex.Message); }
        finally { _polling = false; }
    }

    /// <summary>Master moved in AudioFlow: set the Windows volume to match (the volume keys show the same).</summary>
    public void ApplySourceLevel()
    {
        if (_fromWindows || CurrentSourceId is not { } id) return;
        _lastLevel = (float)(_masterVolume / 100);
        _lastWriteUtc = DateTime.UtcNow;
        _ = EndpointVolume.SetAsync(_discovery, id, _lastLevel, null);
    }

    /// <summary>Windows mute of the source = Master mute, or its card switched off / muted.</summary>
    public void ApplySourceMute()
    {
        if (_fromWindows || CurrentSourceId is not { } id) return;
        bool card = SourceCard is { } c && (!c.Enabled || c.Muted);
        bool mute = _masterMuted || card;
        _mutedForCardId = card ? id : null;
        _lastMute = mute;
        _lastWriteUtc = DateTime.UtcNow;
        _ = EndpointVolume.SetAsync(_discovery, id, null, mute);
    }

    /// <summary>On exit: unmute a device that was muted only because its card was off, so Windows sound comes back.</summary>
    private void RestoreSourceOnExit()
    {
        if (_mutedForCardId is { } id && !_masterMuted)
            try { EndpointVolume.SetAsync(_discovery, id, null, false).Wait(1500); } catch { }
    }

    // ───────────── Mute all (one switch) ─────────────

    /// <summary>On = every device muted. Off = every device and the master unmuted.</summary>
    public bool AllMuted
    {
        get => Outputs.Count > 0 && Outputs.All(o => o.Muted);
        set
        {
            foreach (var o in Outputs) o.Muted = value;
            if (!value) MasterMuted = false;
            OnPropertyChanged();
        }
    }
    public void OnOutputMuteChanged() => OnPropertyChanged(nameof(AllMuted));

    // ───────────── Speakers in the same room ─────────────

    private bool _isMeasuring;
    private string _measureStatus = "", _measureLevel = "Idle";
    public ObservableCollection<MeasureRow> MeasureRows { get; } = new();

    /// <summary>On: use the delays measured with the microphone. Off: normal timing (no extra delay).</summary>
    public bool SameRoomSync
    {
        get => _settings.SameRoomSync;
        set
        {
            if (value == _settings.SameRoomSync) return;
            _settings.SameRoomSync = value;
            if (value)
            {
                _settings.NormalDelays = Outputs.ToDictionary(o => o.Id, o => o.DelayMs);
                int applied = 0;
                foreach (var o in Outputs)
                    if (_settings.SameRoomDelays.TryGetValue(o.Id, out var d)) { o.DelayMs = d; applied++; }
                SetMeasureStatus(applied > 0 ? "Using your last measurement. Measure again if you moved a speaker." : "Press Measure to line up your speakers.", "Idle");
            }
            else
            {
                // back to normal: the delays the user had before (0 for devices added since)
                foreach (var o in Outputs) o.DelayMs = _settings.NormalDelays.TryGetValue(o.Id, out var d) ? d : 0;
                SetMeasureStatus("", "Idle");
                MeasureRows.Clear();
            }
            OnPropertyChanged(); OnPropertyChanged(nameof(HasMeasureRows));
            CommandManager.InvalidateRequerySuggested(); // Measure becomes available right away
            SaveSoon();
        }
    }

    public bool IsMeasuring { get => _isMeasuring; private set { if (Set(ref _isMeasuring, value)) { OnPropertyChanged(nameof(IsNotMeasuring)); CommandManager.InvalidateRequerySuggested(); } } }
    public bool IsNotMeasuring => !_isMeasuring;
    public string MeasureStatus { get => _measureStatus; private set { if (Set(ref _measureStatus, value)) OnPropertyChanged(nameof(HasMeasureStatus)); } }
    /// <summary>Idle / Busy / Good / Bad.</summary>
    public string MeasureLevel { get => _measureLevel; private set => Set(ref _measureLevel, value); }
    public bool HasMeasureStatus => _measureStatus.Length > 0;
    public bool HasMeasureRows => MeasureRows.Count > 0;
    private void SetMeasureStatus(string text, string level) { MeasureStatus = text; MeasureLevel = level; }

    private ICommand? _measure;
    public ICommand MeasureCommand => _measure ??= new AsyncCommand(MeasureAsync, () => !IsMeasuring && SameRoomSync);

    private async Task MeasureAsync()
    {
        var playing = Outputs.Where(o => o.IsPlaying).ToList();
        MeasureRows.Clear(); OnPropertyChanged(nameof(HasMeasureRows));
        if (!IsPlaying || playing.Count < 2)
        {
            SetMeasureStatus(!IsPlaying ? "✕ Press Play first, so your speakers are playing." : "✕ At least two devices must be playing. The device that plays directly from Windows can't be delayed, so it isn't measured.", "Bad");
            return;
        }
        IsMeasuring = true;
        SetMeasureStatus($"Listening… keep the room quiet. You'll hear {playing.Count * LatencyCalibrator.Rounds} short chirps.", "Busy");
        try
        {
            var targets = playing.Select(o => new CalibrationTarget(o.Id, o.Name, o.DelayMs)).ToList();
            var r = await LatencyCalibrator.RunAsync(Engine, targets, (int)BaseLatencyMs, CancellationToken.None);
            foreach (var oc in r.Devices)
            {
                var vm = Outputs.FirstOrDefault(o => o.Id == oc.Target.Id);
                bool heard = oc.Measured?.Heard == true;
                if (r.Ok && heard && oc.NewDelayMs is int d && vm != null)
                {
                    vm.DelayMs = d;
                    _settings.SameRoomDelays[vm.Id] = d;
                }
                MeasureRows.Add(new MeasureRow(oc.Target.Name,
                    !heard ? "✕ Not heard — turn it up or move it closer" :
                    $"{(oc.Measured!.RelativeMs < 0.5 ? "latest" : $"{oc.Measured.RelativeMs:0} ms earlier")} → delay {oc.NewDelayMs ?? oc.Target.CurrentDelayMs} ms" +
                    (oc.Measured.SpreadMs > LatencyAnalysis.MaxSpreadMs ? $" (unsteady ±{oc.Measured.SpreadMs / 2:0} ms)" : ""),
                    heard));
            }
            OnPropertyChanged(nameof(HasMeasureRows));
            SetMeasureStatus(r.Ok ? $"✓ Lined up using {(string.IsNullOrEmpty(r.Microphone) ? "your microphone" : r.Microphone)}. Measure again to check." : "✕ " + r.Message, r.Ok ? "Good" : "Bad");
            SaveSoon();
        }
        catch (Exception ex)
        {
            Log.Error("Measurement failed", ex);
            SetMeasureStatus("✕ The measurement failed. Try again.", "Bad");
        }
        finally { IsMeasuring = false; }
    }
}

public sealed record MeasureRow(string Name, string Text, bool Good);
