using System.Collections.ObjectModel;
using System.Windows.Input;
using AudioFlow.App.Services;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Protocol;
using AudioFlow.Sync;

namespace AudioFlow.App.ViewModels;

/// <summary>Phone link: pairing, paired phones, connection status, phone audio, and commands from the phone.</summary>
public sealed partial class MainViewModel
{
    private PhoneLink? _phone;
    private TaskCompletionSource<bool>? _pairAnswer;
    private string _pairCode = "", _pairPhoneName = "", _phoneStatus = "Not paired";
    private bool _isPairingOpen, _isConfirmingCode;
    private long _inventoryRevision;
    public ObservableCollection<PairedPhoneRow> PairedPhones { get; } = new();

    private async Task StartPhoneLinkAsync()
    {
        try
        {
            _phone = new PhoneLink(_discovery, _settings.NodeId, Environment.MachineName);
            var s = _phone.Server;
            s.ConfirmPairing = ConfirmPairingAsync;
            s.InventoryProvider = BuildInventory;
            s.CommandHandler = HandlePhoneCommandAsync;
            s.PhoneConnected += _ => _dispatcher.BeginInvoke(() => { RefreshPhones(); PushRemoteState(force: true); });
            s.PhoneDisconnected += _ => _dispatcher.BeginInvoke(RefreshPhones);
            await _phone.StartAsync(_settings.NodeId, () => Environment.MachineName);
            RefreshPhones();
        }
        catch (Exception ex) { Log.Error("Phone link", ex); PhoneStatus = "Phone link couldn't start"; }
    }

    // ───── what the screens show ─────
    public bool IsPairingOpen { get => _isPairingOpen; private set { if (Set(ref _isPairingOpen, value)) OnPropertyChanged(nameof(IsPairingClosed)); } }
    public bool IsPairingClosed => !_isPairingOpen;
    public bool IsConfirmingCode { get => _isConfirmingCode; private set => Set(ref _isConfirmingCode, value); }
    public string PairCode { get => _pairCode; private set => Set(ref _pairCode, value); }
    public string PairPhoneName { get => _pairPhoneName; private set => Set(ref _pairPhoneName, value); }
    public string PhoneStatus { get => _phoneStatus; private set { if (Set(ref _phoneStatus, value)) OnPropertyChanged(nameof(PhoneChipText)); } }
    public string PhoneChipText => PhoneStatus;
    public bool IsPhoneConnected => _phone?.Server.Sessions.Count > 0;
    public string PcAddressText => string.Join("   or   ", PhoneLink.LocalAddresses().Select(a => $"{a}"));
    public string PcNameText => Environment.MachineName;
    public string PhoneLinkError => _phone?.StartError ?? "";
    public bool HasPhoneLinkError => !string.IsNullOrEmpty(PhoneLinkError);
    public string PhoneAudioText
    {
        get
        {
            var a = _phone?.Audio;
            if (a == null || !a.IsPlaying) return "Not receiving phone sound";
            return $"Playing your phone's sound on {a.PlayingOn} ({a.Format}) — AudioFlow copies it to every device that's on" +
                   (a.PacketsLost > 0 ? $" · {a.PacketsLost} packets lost on Wi-Fi" : "");
        }
    }
    public bool IsPhoneAudioPlaying => _phone?.Audio.IsPlaying == true;

    private ICommand? _openPairing, _cancelPairing, _codeMatch, _codeNoMatch;
    public ICommand OpenPairingCommand => _openPairing ??= new RelayCommand(() =>
    {
        _phone?.Server.OpenPairing(TimeSpan.FromMinutes(3));
        IsPairingOpen = true;
        OnPropertyChanged(nameof(PcAddressText));
        _pairCloseTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
        _pairCloseTimer.Tick -= ClosePairingTick; _pairCloseTimer.Tick += ClosePairingTick;
        _pairCloseTimer.Stop(); _pairCloseTimer.Start();
    }, () => _phone != null && !HasPhoneLinkError);
    private System.Windows.Threading.DispatcherTimer? _pairCloseTimer;
    private void ClosePairingTick(object? s, EventArgs e) { _pairCloseTimer?.Stop(); _phone?.Server.ClosePairing(); IsPairingOpen = false; }

    public ICommand CancelPairingCommand => _cancelPairing ??= new RelayCommand(() =>
    {
        _phone?.Server.ClosePairing(); IsPairingOpen = false; _pairAnswer?.TrySetResult(false); IsConfirmingCode = false;
    });
    public ICommand CodeMatchCommand => _codeMatch ??= new RelayCommand(() => _pairAnswer?.TrySetResult(true));
    public ICommand CodeNoMatchCommand => _codeNoMatch ??= new RelayCommand(() => _pairAnswer?.TrySetResult(false));

    private async Task<bool> ConfirmPairingAsync(PairingRequest r, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _dispatcher.InvokeAsync(() =>
        {
            _pairAnswer = tcs;
            PairCode = r.Code.Length == 6 ? r.Code[..3] + " " + r.Code[3..] : r.Code;
            PairPhoneName = r.Name;
            IsConfirmingCode = true;
            Page = "Sync";
        });
        using var reg = ct.Register(() => tcs.TrySetResult(false));
        bool ok = await tcs.Task;
        await _dispatcher.InvokeAsync(() =>
        {
            IsConfirmingCode = false;
            if (ok) { IsPairingOpen = false; _pairCloseTimer?.Stop(); Notice?.Invoke("Phone paired", $"{r.Name} is paired with this PC."); }
            RefreshPhones();
        });
        return ok;
    }

    private void RefreshPhones()
    {
        if (_phone == null) return;
        var sessions = _phone.Server.Sessions;
        PairedPhones.Clear();
        foreach (var p in _phone.Paired.All)
        {
            var live = sessions.FirstOrDefault(s => s.NodeId == p.NodeId);
            PairedPhones.Add(new PairedPhoneRow(p.NodeId, p.Name, live != null, live != null ? $"Connected from {live.Address}" : "Not connected right now",
                new RelayCommand(() => { _phone.Server.Unpair(p.NodeId); RefreshPhones(); })));
        }
        PhoneStatus = sessions.Count > 0 ? $"{sessions[0].Name} connected" : PairedPhones.Count > 0 ? "Paired · offline" : "Not paired";
        OnPropertyChanged(nameof(IsPhoneConnected)); OnPropertyChanged(nameof(HasPairedPhones));
        OnPropertyChanged(nameof(PhoneLinkError)); OnPropertyChanged(nameof(HasPhoneLinkError));
    }
    public bool HasPairedPhones => PairedPhones.Count > 0;

    /// <summary>Called by the UI timer about once a second.</summary>
    private void TickPhone()
    {
        OnPropertyChanged(nameof(PhoneAudioText)); OnPropertyChanged(nameof(IsPhoneAudioPlaying));
        PushRemoteState();
    }

    /// <summary>Sends the PC's device list to connected phones (after devices change).</summary>
    private void PushInventoryToPhones()
    {
        if (_phone == null) return;
        var sessions = _phone.Server.Sessions;
        if (sessions.Count == 0) return;
        _ = Task.Run(async () =>
        {
            var inv = BuildInventory();
            foreach (var s in sessions) { try { await s.SendAsync(inv); } catch { } }
        });
    }

    /// <summary>This PC's devices as protocol records (runs on a network thread).</summary>
    private Inventory BuildInventory()
    {
        var batt = BatteryReader.ReadAll();
        var now = DateTimeOffset.UtcNow;
        var records = new List<DeviceRecord>();
        foreach (var d in _discovery.Devices)
        {
            int? b = d.ContainerId is Guid g && batt.TryGetValue(g, out int lv) ? lv : null;
            var vol = d.IsConnected ? EndpointVolume.GetAsync(_discovery, d.Id).GetAwaiter().GetResult() : null;
            AudioFlow.Core.Devices.DeviceCategory? ov = _settings.CategoryOverrides.TryGetValue(d.Id, out var c) ? c : null;
            try { records.Add(DeviceRecordFactory.Create(d, _settings.NodeId, b, vol, now, ov)); } catch (Exception ex) { Log.Warn("Inventory record: " + ex.Message); }
        }
        return new Inventory(Interlocked.Increment(ref _inventoryRevision), true, records, []);
    }

    /// <summary>Commands from the phone. "completed" only after reading the new value back from Windows.</summary>
    private async Task<Ack> HandlePhoneCommandAsync(PhoneSession s, Command c)
    {
        var remote = await HandleRemoteAsync(s, c);
        if (remote != null) return remote;
        if (c.Action == CommandAction.RefreshInventory)
        {
            await s.SendAsync(BuildInventory());
            _ = _dispatcher.BeginInvoke(() => PushRemoteState(force: true));
            return new Ack(c.CommandId, AckStatus.Completed, null, null);
        }
        if (c.Action is not (CommandAction.SetVolume or CommandAction.SetMute))
            return new Ack(c.CommandId, AckStatus.Rejected, ReasonCode.UnsupportedAction, "This PC can't do that from the phone yet.");
        var dev = _discovery.Devices.FirstOrDefault(d => DeviceRecordFactory.DeviceIdFor(_settings.NodeId, d.Id) == c.Target.DeviceId);
        if (dev == null) return new Ack(c.CommandId, AckStatus.Rejected, ReasonCode.UnknownTarget, "That device isn't on this PC.");
        if (!dev.IsConnected) return new Ack(c.CommandId, AckStatus.Rejected, ReasonCode.DeviceUnavailable, "That device isn't connected.");
        await EndpointVolume.SetAsync(_discovery, dev.Id, c.Level is int l ? l / 100f : null, c.Muted);
        var back = await EndpointVolume.GetAsync(_discovery, dev.Id);
        if (back is not { } v) return new Ack(c.CommandId, AckStatus.Failed, ReasonCode.DeviceUnavailable, "Couldn't read the device back.");
        bool done = (c.Level is not int lvl || Math.Abs(v.Level * 100 - lvl) < 1.5) && (c.Muted is not bool m || v.Muted == m);
        var rec = DeviceRecordFactory.Create(dev, _settings.NodeId, null, v, DateTimeOffset.UtcNow, null);
        PushInventoryToPhones();
        return new Ack(c.CommandId, done ? AckStatus.Completed : AckStatus.Failed, done ? null : ReasonCode.Other, done ? null : "Windows didn't apply it.", rec);
    }
}

public sealed record PairedPhoneRow(string NodeId, string Name, bool Connected, string Detail, ICommand UnpairCommand);
