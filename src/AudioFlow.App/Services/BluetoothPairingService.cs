using AudioFlow.Core.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace AudioFlow.App.Services;

/// <summary>A nearby Bluetooth device that is in pairing mode and not paired with this PC yet.</summary>
public sealed record NearbyBluetoothDevice(string Id, string Name, bool IsAudio);

public enum PairOutcome { Paired, AlreadyPaired, NeedsPin, Rejected, NotReady, Failed }

/// <summary>
/// Finds nearby Bluetooth speakers and headphones in pairing mode, and pairs them with Windows' own
/// pairing API (the same as Settings › Bluetooth). Nothing is paired unless the user presses Pair on that
/// device. Devices that need a PIN typed or compared are sent to Windows Settings instead of guessing.
/// </summary>
public sealed class BluetoothPairingService : IDisposable
{
    // Requested so audio devices can be told apart from phones, PCs and keyboards.
    private const string CodMajor = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const int CodAudioVideo = 4;

    private DeviceWatcher? _watcher;
    private readonly Dictionary<string, NearbyBluetoothDevice> _found = new();
    private readonly object _gate = new();

    public event Action<IReadOnlyList<NearbyBluetoothDevice>>? Changed;
    public event Action? Finished;
    public bool IsScanning => _watcher is { Status: DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted };

    public void StartScan()
    {
        StopScan();
        lock (_gate) _found.Clear();
        string selector = BluetoothDevice.GetDeviceSelectorFromPairingState(false);
        _watcher = DeviceInformation.CreateWatcher(selector, [CodMajor, "System.Devices.Aep.IsPresent"], DeviceInformationKind.AssociationEndpoint);
        _watcher.Added += (_, d) => Upsert(d.Id, d.Name, d.Properties);
        _watcher.Updated += (_, u) =>
        {
            lock (_gate) if (!_found.ContainsKey(u.Id)) return;
            Upsert(u.Id, null, u.Properties);
        };
        _watcher.Removed += (_, u) => { lock (_gate) _found.Remove(u.Id); Raise(); };
        _watcher.Stopped += (_, _) => Finished?.Invoke();
        _watcher.Start();
        Log.Info("Bluetooth pairing scan started");
    }

    public void StopScan()
    {
        var w = _watcher;
        _watcher = null;
        if (w != null && w.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
            try { w.Stop(); } catch (Exception ex) { Log.Warn($"Stop pairing scan: {ex.Message}"); }
    }

    private void Upsert(string id, string? name, IReadOnlyDictionary<string, object> props)
    {
        lock (_gate)
        {
            _found.TryGetValue(id, out var old);
            name = string.IsNullOrWhiteSpace(name) ? old?.Name : name;
            if (string.IsNullOrWhiteSpace(name)) return; // nameless devices can't be recognised by the user
            bool audio = old?.IsAudio ?? false;
            if (props.TryGetValue(CodMajor, out var v) && v != null) audio = Convert.ToInt32(v) == CodAudioVideo;
            _found[id] = new NearbyBluetoothDevice(id, name!, audio);
        }
        Raise();
    }

    private void Raise()
    {
        List<NearbyBluetoothDevice> list;
        lock (_gate) list = _found.Values.OrderByDescending(d => d.IsAudio).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Changed?.Invoke(list);
    }

    public async Task<PairOutcome> PairAsync(string id)
    {
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(id);
            if (info.Pairing.IsPaired) return PairOutcome.AlreadyPaired;
            if (!info.Pairing.CanPair) return PairOutcome.NotReady;
            bool neededPin = false;
            var custom = info.Pairing.Custom;
            void OnRequested(DeviceInformationCustomPairing _, DevicePairingRequestedEventArgs e)
            {
                switch (e.PairingKind)
                {
                    case DevicePairingKinds.ConfirmOnly: e.Accept(); break;           // the user pressed Pair on this device
                    case DevicePairingKinds.ProvidePin: e.Accept("0000"); break;       // legacy speakers/headsets use 0000
                    default: neededPin = true; break;                                   // PIN to compare/type: Windows Settings
                }
            }
            custom.PairingRequested += OnRequested;
            try
            {
                var r = await custom.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ProvidePin | DevicePairingKinds.DisplayPin | DevicePairingKinds.ConfirmPinMatch);
                Log.Info($"Pairing {info.Name}: {r.Status}");
                return r.Status switch
                {
                    DevicePairingResultStatus.Paired => PairOutcome.Paired,
                    DevicePairingResultStatus.AlreadyPaired => PairOutcome.AlreadyPaired,
                    _ when neededPin => PairOutcome.NeedsPin,
                    DevicePairingResultStatus.NotReadyToPair or DevicePairingResultStatus.ConnectionRejected or DevicePairingResultStatus.NoSupportedProfiles => PairOutcome.NotReady,
                    DevicePairingResultStatus.RejectedByHandler or DevicePairingResultStatus.PairingCanceled or DevicePairingResultStatus.AuthenticationFailure => PairOutcome.Rejected,
                    _ => PairOutcome.Failed,
                };
            }
            finally { custom.PairingRequested -= OnRequested; }
        }
        catch (Exception ex) { Log.Warn($"Pairing failed: {ex.Message}"); return PairOutcome.Failed; }
    }

    /// <summary>
    /// Names of the Bluetooth devices Windows still has paired (switched on or not), or null if Windows
    /// couldn't be asked. Used to tell "forgotten in Windows" apart from "Bluetooth turned off".
    /// </summary>
    public static async Task<HashSet<string>?> PairedNamesAsync()
    {
        try
        {
            var all = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), null, DeviceInformationKind.AssociationEndpoint);
            var le = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), null, DeviceInformationKind.AssociationEndpoint);
            return all.Concat(le).Select(d => d.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) { Log.Warn($"Reading paired Bluetooth devices failed: {ex.Message}"); return null; }
    }

    public void Dispose() => StopScan();
}
