using System.Runtime.InteropServices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Devices;

/// <summary>
/// Discovers Windows render endpoints and tracks changes via IMMNotificationClient.
/// All COM work runs on the shared <see cref="ComThread"/>. Snapshots are immutable and safe to read anywhere.
/// </summary>
public sealed class DeviceDiscovery : IDisposable
{
    private readonly ComThread _com;
    private IMMDeviceEnumerator? _enumerator;
    private NotificationClient? _client;
    private volatile IReadOnlyList<AudioDeviceInfo> _devices = Array.Empty<AudioDeviceInfo>();
    private Timer? _debounce;
    private int _pendingRefresh;

    public DeviceDiscovery(ComThread com) { _com = com; }

    public ComThread ComThread => _com;
    public IReadOnlyList<AudioDeviceInfo> Devices => _devices;
    public AudioDeviceInfo? DefaultDevice => _devices.FirstOrDefault(d => d.IsDefault);

    /// <summary>Raised (on the COM thread) after a re-enumeration whose result differs from the previous one.</summary>
    public event Action<IReadOnlyList<AudioDeviceInfo>>? DevicesChanged;

    public Task StartAsync() => _com.InvokeAsync(() =>
    {
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        _client = new NotificationClient(ScheduleRefresh);
        int hr = _enumerator.RegisterEndpointNotificationCallback(_client);
        if (hr < 0) Log.Warn($"RegisterEndpointNotificationCallback failed 0x{hr:X8}");
        RefreshCore();
    });

    public Task<IReadOnlyList<AudioDeviceInfo>> RefreshAsync() => _com.InvokeAsync(RefreshCore);

    public AudioDeviceInfo? Find(string id) => _devices.FirstOrDefault(d => d.Id == id);

    /// <summary>
    /// Looks up one endpoint by id in any state, including NotPresent (a device removed from Windows keeps its
    /// endpoint entry). Returns null if Windows has no such endpoint at all. Used to learn what kind of device a
    /// saved entry was when it's no longer listed.
    /// </summary>
    public Task<AudioDeviceInfo?> DescribeAnyStateAsync(string id) => _com.InvokeAsync(() =>
    {
        var e = _enumerator;
        if (e == null || e.GetDevice(id, out var dev) < 0 || dev == null) return (AudioDeviceInfo?)null;
        try { return Describe(dev, null, null); }
        catch (Exception ex) { Log.Warn($"Describe {id}: {ex.Message}"); return null; }
        finally { Com.Release(dev); }
    });

    private void ScheduleRefresh()
    {
        // Called on an OS notification thread: never block, never call COM here.
        if (Interlocked.Exchange(ref _pendingRefresh, 1) == 1) return;
        _debounce ??= new Timer(_ => _com.TryPost(() =>
        {
            Interlocked.Exchange(ref _pendingRefresh, 0);
            try { RefreshCore(); } catch (Exception ex) { Log.Error("Device refresh failed", ex); }
        }));
        _debounce.Change(250, Timeout.Infinite);
    }

    private IReadOnlyList<AudioDeviceInfo> RefreshCore()
    {
        var list = Enumerate();
        var old = _devices;
        _devices = list;
        if (!old.SequenceEqual(list))
        {
            LogDiff(old, list);
            DevicesChanged?.Invoke(list);
        }
        return list;
    }

    private static void LogDiff(IReadOnlyList<AudioDeviceInfo> old, IReadOnlyList<AudioDeviceInfo> now)
    {
        foreach (var d in now)
        {
            var o = old.FirstOrDefault(x => x.Id == d.Id);
            if (o == null) { if (old.Count > 0) Log.Info($"Device appeared: {d.DisplayName} [{d.Kind}] {d.State}"); }
            else if (o.State != d.State) Log.Info($"Device state: {d.DisplayName} {o.State} -> {d.State}");
            else if (o.IsDefault != d.IsDefault && d.IsDefault) Log.Info($"Default output is now {d.DisplayName}");
        }
        foreach (var o in old.Where(o => now.All(n => n.Id != o.Id))) Log.Info($"Device removed: {o.DisplayName}");
    }

    private List<AudioDeviceInfo> Enumerate()
    {
        var e = _enumerator ?? throw new InvalidOperationException("Not started");
        string? defaultId = GetDefaultId(e, ERole.eMultimedia);
        string? commsId = GetDefaultId(e, ERole.eCommunications);
        var result = new List<AudioDeviceInfo>();
        Hr.Check(e.EnumAudioEndpoints(EDataFlow.eRender, DeviceState.Active | DeviceState.Unplugged | DeviceState.Disabled, out var coll), "EnumAudioEndpoints");
        try
        {
            coll.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (coll.Item(i, out var dev) < 0) continue;
                try
                {
                    var info = Describe(dev, defaultId, commsId);
                    if (info != null) result.Add(info);
                }
                catch (Exception ex) { Log.Warn("Skipping endpoint: " + ex.Message); }
                finally { Com.Release(dev); }
            }
        }
        finally { Com.Release(coll); }
        // Stable order: connected first, then by kind and name.
        return result.OrderBy(d => d.State).ThenBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string? GetDefaultId(IMMDeviceEnumerator e, ERole role)
    {
        if (e.GetDefaultAudioEndpoint(EDataFlow.eRender, role, out var d) < 0 || d == null) return null;
        try { d.GetId(out var id); return id; } finally { Com.Release(d); }
    }

    internal static AudioDeviceInfo? Describe(IMMDevice dev, string? defaultId, string? commsId)
    {
        Hr.Check(dev.GetId(out var id), "GetId");
        dev.GetState(out uint state);
        var props = Endpoint.ReadProperties(dev);
        string friendly = props.GetString(PKeys.Device_FriendlyName) ?? "Unknown device";
        string desc = props.GetString(PKeys.Device_DeviceDesc) ?? "";
        string adapter = props.GetString(PKeys.DeviceInterface_FriendlyName) ?? "";
        var ff = props.GetUInt(PKeys.AudioEndpoint_FormFactor) is uint f && f <= 10 ? (FormFactor)f : FormFactor.Unknown;
        Guid? container = props.Get(PKeys.Device_ContainerId) as Guid?;
        string enumerator = props.GetString(PKeys.Device_EnumeratorName) ?? "";
        AudioFormat? fmt = null;
        if (props.Get(PKeys.AudioEngine_DeviceFormat) is byte[] blob && blob.Length >= 18)
        {
            try { fmt = AudioFormat.FromBytes(blob); } catch { }
        }
        string topology = Endpoint.TryGetTopologyPath(dev) ?? "";
        var kind = DeviceClassifier.Classify(topology, adapter, friendly, ff, enumerator);
        return new AudioDeviceInfo
        {
            Id = id,
            FriendlyName = friendly,
            Description = desc,
            AdapterName = adapter,
            FormFactor = ff,
            Kind = kind,
            State = state switch
            {
                DeviceState.Active => EndpointState.Active,
                DeviceState.Unplugged => EndpointState.Unplugged,
                DeviceState.Disabled => EndpointState.Disabled,
                _ => EndpointState.NotPresent
            },
            IsDefault = id == defaultId,
            IsDefaultCommunications = id == commsId,
            ContainerId = container,
            MixFormat = fmt,
            TopologyPath = topology,
        };
    }

    /// <summary>Gets a live IMMDevice. Must be called on the COM thread; caller releases.</summary>
    internal IMMDevice? GetDevice(string id)
    {
        var e = _enumerator ?? throw new InvalidOperationException("Not started");
        return e.GetDevice(id, out var d) >= 0 ? d : null;
    }

    internal IMMDevice? GetDefaultDevice()
    {
        var e = _enumerator ?? throw new InvalidOperationException("Not started");
        return e.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out var d) >= 0 ? d : null;
    }

    /// <summary>Raw property dump for diagnostics.</summary>
    public Task<IReadOnlyList<(string Key, string Value)>> DumpPropertiesAsync(string id) => _com.InvokeAsync<IReadOnlyList<(string, string)>>(() =>
    {
        var dev = GetDevice(id) ?? throw new InvalidOperationException("Device not found");
        try
        {
            var list = Endpoint.ReadProperties(dev).All.Select(kv => (kv.Key.ToString(), Format(kv.Value))).ToList();
            list.Add(("TopologyPath", Endpoint.TryGetTopologyPath(dev) ?? "<none>"));
            return list;
        }
        finally { Com.Release(dev); }
    });

    private static string Format(object? v) => v switch
    {
        null => "<empty>",
        byte[] b => $"blob[{b.Length}] {Convert.ToHexString(b.AsSpan(0, Math.Min(b.Length, 48)))}",
        _ => v.ToString() ?? ""
    };

    public void Dispose()
    {
        _debounce?.Dispose();
        try
        {
            _com.Invoke(() =>
            {
                if (_enumerator != null && _client != null) _enumerator.UnregisterEndpointNotificationCallback(_client);
                Com.Release(_enumerator);
                _enumerator = null;
            });
        }
        catch { }
    }

    [ComVisible(true)]
    private sealed class NotificationClient : IMMNotificationClient
    {
        private readonly Action _changed;
        public NotificationClient(Action changed) { _changed = changed; }
        public int OnDeviceStateChanged(string deviceId, uint newState) { _changed(); return 0; }
        public int OnDeviceAdded(string deviceId) { _changed(); return 0; }
        public int OnDeviceRemoved(string deviceId) { _changed(); return 0; }
        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? id) { if (flow == EDataFlow.eRender) _changed(); return 0; }
        public int OnPropertyValueChanged(string deviceId, PropertyKey key)
        {
            // Name changes matter to the UI; most other property chatter is ignored.
            if (key.fmtid == PKeys.Device_FriendlyName.fmtid && key.pid == PKeys.Device_FriendlyName.pid) _changed();
            return 0;
        }
    }
}

/// <summary>Helpers for reading endpoint metadata.</summary>
internal static class Endpoint
{
    public sealed class PropertyBag
    {
        public readonly List<KeyValuePair<PropertyKey, object?>> All = new();
        public object? Get(PropertyKey k) => All.FirstOrDefault(p => p.Key.fmtid == k.fmtid && p.Key.pid == k.pid).Value;
        public string? GetString(PropertyKey k) => Get(k) as string;
        public uint? GetUInt(PropertyKey k) => Get(k) switch { uint u => u, int i => (uint)i, _ => null };
    }

    public static PropertyBag ReadProperties(IMMDevice dev)
    {
        var bag = new PropertyBag();
        if (dev.OpenPropertyStore(0 /*STGM_READ*/, out var store) < 0 || store == null) return bag;
        try
        {
            store.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                if (store.GetAt(i, out var key) < 0) continue;
                if (store.GetValue(ref key, out var pv) < 0) continue;
                try { bag.All.Add(new(key, pv.ToObject())); }
                catch { }
                finally { pv.Clear(); }
            }
        }
        finally { Com.Release(store); }
        return bag;
    }

    /// <summary>Returns the device-interface id of the KS filter connected to the endpoint (e.g. "{2}.\\?\bthenum#...").</summary>
    public static string? TryGetTopologyPath(IMMDevice dev)
    {
        object? topoObj = null; IConnector? conn = null;
        try
        {
            var iid = Iids.IDeviceTopology;
            if (dev.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out topoObj) < 0) return null;
            var topo = (IDeviceTopology)topoObj;
            if (topo.GetConnectorCount(out uint count) < 0 || count == 0) return null;
            if (topo.GetConnector(0, out conn) < 0) return null;
            return conn.GetDeviceIdConnectedTo(out var id) >= 0 ? id : null;
        }
        catch { return null; }
        finally { Com.Release(conn); Com.Release(topoObj); }
    }
}
