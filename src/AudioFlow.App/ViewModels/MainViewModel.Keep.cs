using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using AudioFlow.App.Services;
using AudioFlow.Core.Diagnostics;

namespace AudioFlow.App.ViewModels;

/// <summary>
/// ★ Keep rules and in-app Bluetooth pairing.
/// • Starred devices stay in the list (and are saved) even when switched off.
/// • Unstarred devices leave the list once they have been disconnected for a short while.
/// • A Bluetooth device that was removed (forgotten) in Windows leaves the list, starred or not — but only
///   after Windows' paired-device list confirms it, so turning Bluetooth off never removes anything.
/// </summary>
public sealed partial class MainViewModel
{
    private static readonly TimeSpan AwayGrace = TimeSpan.FromSeconds(15);    // rides out short Bluetooth dropouts
    private static readonly TimeSpan MissingGrace = TimeSpan.FromSeconds(10); // endpoint gone from Windows
    private static readonly TimeSpan StartupGrace = TimeSpan.FromSeconds(30); // Windows may still be listing devices
    private static readonly TimeSpan PairedCheckEvery = TimeSpan.FromSeconds(10);
    private readonly DateTime _startedAt = DateTime.UtcNow;
    private DateTime _lastPairedCheck = DateTime.MinValue;
    private bool _pruning;

    /// <summary>Called about once a second from the UI timer.</summary>
    private async void PruneOutputs()
    {
        if (_pruning || !_loaded) return;
        _pruning = true;
        try
        {
            var now = DateTime.UtcNow;
            var leaving = new List<OutputViewModel>();
            var missing = new List<OutputViewModel>();
            // Devices saved before AudioFlow recorded their kind: ask Windows what they were (its old entry remains).
            foreach (var o in Outputs.Where(o => o.Info == null && o.KnownKind == null).ToList())
            {
                var old = await _discovery.DescribeAnyStateAsync(o.Id);
                o.KnownKind = old?.Kind.ToString() ?? "Unknown";
                Log.Info($"{o.Name} is not listed by Windows; its old entry says {o.KnownKind} ({old?.State.ToString() ?? "no entry"})");
                SaveSoon();
            }
            foreach (var o in Outputs.ToList())
            {
                if (o.IsBusy) { o.AwaySince = null; continue; }
                // Missing Bluetooth device, or an entry Windows deleted entirely (forgotten / uninstalled).
                // An unplugged USB device keeps its entry, so it isn't caught here.
                if (o.Info == null && (o.WasBluetooth || o.KnownKind == "Unknown"))
                {
                    o.MissingSince ??= now;
                    if (now - o.MissingSince >= MissingGrace && now - _startedAt >= StartupGrace) missing.Add(o);
                    continue;
                }
                if (o.IsStarred || o.IsConnected) { o.AwaySince = null; continue; }
                o.AwaySince ??= now;
                if (now - o.AwaySince >= AwayGrace) leaving.Add(o);
            }

            var forgotten = new List<OutputViewModel>();
            if (missing.Count > 0 && now - _lastPairedCheck >= PairedCheckEvery)
            {
                _lastPairedCheck = now;
                var paired = await BluetoothPairingService.PairedNamesAsync();
                if (paired != null)
                    foreach (var o in missing)
                    {
                        if (!paired.Contains(o.Name)) forgotten.Add(o);
                        else if (!o.IsStarred) { o.AwaySince ??= now; if (now - o.AwaySince >= AwayGrace) leaving.Add(o); }
                    }
            }

            foreach (var o in leaving.Concat(forgotten).Distinct().ToList())
                if (Outputs.Contains(o)) { Log.Info($"{o.Name} left the list ({(forgotten.Contains(o) ? "removed from Windows" : "not starred, disconnected")})"); await RemoveOutputAsync(o); }

            if (forgotten.Count > 0)
                Notice?.Invoke(forgotten.Count == 1 ? $"{forgotten[0].Name} was removed" : $"{forgotten.Count} devices were removed",
                    "They were removed from Windows Bluetooth, so they left AudioFlow too. To use one again: Add device › Pair a new device.");
            var off = leaving.Except(forgotten).ToList();
            if (off.Count > 0)
                Notice?.Invoke(off.Count == 1 ? $"{off[0].Name} left your list" : $"{off.Count} devices left your list",
                    "Switched off or disconnected. Tap the ☆ star on a device to keep it in your list.");
        }
        catch (Exception ex) { Log.Warn($"Tidying the device list failed: {ex.Message}"); }
        finally { _pruning = false; }
    }

    // ───────────── pair a new Bluetooth device ─────────────

    private BluetoothPairingService? _pairing;
    private DispatcherTimer? _pairScanTimer;
    private bool _isPairPanelOpen, _isPairScanning;
    private int _otherNearby;
    public ObservableCollection<NearbyDeviceViewModel> NearbyDevices { get; } = new();

    private ICommand? _openPair, _closePair, _scanPair, _pairDevice;
    public ICommand OpenPairCommand => _openPair ??= new RelayCommand(() => { IsPairPanelOpen = true; StartPairScan(); });
    public ICommand ClosePairCommand => _closePair ??= new RelayCommand(() => { StopPairScan(); IsPairPanelOpen = false; });
    public ICommand ScanPairCommand => _scanPair ??= new RelayCommand(StartPairScan, () => !IsPairScanning);
    public ICommand PairDeviceCommand => _pairDevice ??= new AsyncCommand(p => PairAsync((NearbyDeviceViewModel)p!), p => p is NearbyDeviceViewModel { CanPair: true });

    public bool IsPairPanelOpen { get => _isPairPanelOpen; set { if (Set(ref _isPairPanelOpen, value)) OnPropertyChanged(nameof(IsPairPanelClosed)); } }
    public bool IsPairPanelClosed => !_isPairPanelOpen;
    public bool IsPairScanning { get => _isPairScanning; private set { if (Set(ref _isPairScanning, value)) { OnPropertyChanged(nameof(PairHint)); CommandManager.InvalidateRequerySuggested(); } } }
    public bool HasNearby => NearbyDevices.Count > 0;
    public string PairHint =>
        IsPairScanning ? (NearbyDevices.Count == 0 ? "Looking for speakers and headphones in pairing mode…" : "Still looking… Press Pair on yours.")
        : NearbyDevices.Count == 0 ? "Nothing found. Put the device in pairing mode (usually hold its power or Bluetooth button until a light flashes), then press Search again."
        : "Not in the list? Put it in pairing mode, then press Search again.";
    public string OtherNearbyText => _otherNearby == 0 ? "" : $"{_otherNearby} other nearby device(s) like phones or PCs are hidden.";

    private void StartPairScan()
    {
        _pairing ??= CreatePairing();
        foreach (var n in NearbyDevices.Where(n => n.CanPair).ToList()) NearbyDevices.Remove(n);
        IsPairScanning = true;
        _pairing.StartScan();
        _pairScanTimer?.Stop();
        _pairScanTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _pairScanTimer.Tick += (_, _) => StopPairScan();
        _pairScanTimer.Start();
        OnPropertyChanged(nameof(PairHint));
    }

    private void StopPairScan()
    {
        _pairScanTimer?.Stop();
        _pairing?.StopScan();
        IsPairScanning = false;
    }

    private BluetoothPairingService CreatePairing()
    {
        var s = new BluetoothPairingService();
        s.Changed += list => _dispatcher.BeginInvoke(() =>
        {
            var audio = list.Where(d => d.IsAudio).ToList();
            _otherNearby = list.Count - audio.Count;
            foreach (var n in NearbyDevices.Where(n => n.CanPair && audio.All(a => a.Id != n.Id)).ToList()) NearbyDevices.Remove(n);
            foreach (var a in audio)
                if (NearbyDevices.FirstOrDefault(n => n.Id == a.Id) is { } existing) existing.Name = a.Name;
                else NearbyDevices.Add(new NearbyDeviceViewModel(a.Id, a.Name));
            OnPropertyChanged(nameof(HasNearby)); OnPropertyChanged(nameof(PairHint)); OnPropertyChanged(nameof(OtherNearbyText));
        });
        return s;
    }

    private async Task PairAsync(NearbyDeviceViewModel d)
    {
        StopPairScan(); // scanning slows pairing down
        d.SetState("Pairing…", busy: true);
        var r = await _pairing!.PairAsync(d.Id);
        switch (r)
        {
            case PairOutcome.Paired or PairOutcome.AlreadyPaired:
                d.SetState("Paired. Adding it…", busy: true);
                var vm = await WaitForNewEndpointAsync(d.Name);
                if (vm == null) { d.SetState("✓ Paired. It appears in your list once it connects.", done: true, good: true); break; }
                if (!vm.IsConnected) await ConnectAsync(vm, quiet: true);
                d.SetState(vm.IsConnected ? "✓ Paired, connected and added" : "✓ Paired and added — switch it on to connect", done: true, good: true);
                Notice?.Invoke($"{d.Name} is paired", "It's in your device list now. Tap ☆ on its card to keep it there.");
                break;
            case PairOutcome.NeedsPin:
                d.SetState("This device needs a PIN. Pair it in Windows Bluetooth settings.", done: true, good: false); break;
            case PairOutcome.NotReady:
                d.SetState("✕ Not ready — put it in pairing mode and try again", done: false, good: false); break;
            case PairOutcome.Rejected:
                d.SetState("✕ The device said no — try again", done: false, good: false); break;
            default:
                d.SetState("✕ Pairing failed — try again", done: false, good: false); break;
        }
    }

    /// <summary>After pairing, Windows creates the audio endpoint within a few seconds. Add it to the group when it appears.</summary>
    private async Task<OutputViewModel?> WaitForNewEndpointAsync(string name)
    {
        for (int i = 0; i < 30; i++)
        {
            var devs = await _discovery.RefreshAsync();
            var ep = devs.FirstOrDefault(x => x.IsBluetooth && x.Kind != Core.Devices.DeviceKind.BluetoothHandsFree
                                              && string.Equals(x.DisplayName, name, StringComparison.OrdinalIgnoreCase));
            if (ep != null)
            {
                var existing = Outputs.FirstOrDefault(o => o.Id == ep.Id);
                if (existing != null) return existing;
                var vm = AddOutputCore(ep.Id, ep.DisplayName, _settings.DefaultVolume, false, true, 0, save: true, starred: false, kind: ep.Kind.ToString());
                UpdateCounts();
                return vm;
            }
            await Task.Delay(500);
        }
        return null;
    }
}

/// <summary>A row in the "Pair a new device" list.</summary>
public sealed class NearbyDeviceViewModel : ObservableObject
{
    private string _name, _state = "", _level = "Idle";
    private bool _busy, _done;
    public NearbyDeviceViewModel(string id, string name) { Id = id; _name = name; }
    public string Id { get; }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string State { get => _state; private set { if (Set(ref _state, value)) OnPropertyChanged(nameof(HasState)); } }
    public bool HasState => _state.Length > 0;
    /// <summary>Good / Bad / Busy / Idle.</summary>
    public string Level { get => _level; private set => Set(ref _level, value); }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) { OnPropertyChanged(nameof(CanPair)); OnPropertyChanged(nameof(ShowPairButton)); } } }
    public bool CanPair => !_busy && !_done;
    public bool ShowPairButton => CanPair;
    public void SetState(string text, bool busy = false, bool done = false, bool good = false)
    {
        State = text; _done = done; IsBusy = busy;
        Level = busy ? "Busy" : good ? "Good" : "Bad";
        OnPropertyChanged(nameof(CanPair)); OnPropertyChanged(nameof(ShowPairButton));
        CommandManager.InvalidateRequerySuggested();
    }
}
