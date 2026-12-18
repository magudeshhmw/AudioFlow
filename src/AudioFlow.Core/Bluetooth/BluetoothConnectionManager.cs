using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Bluetooth;

public enum BluetoothResult { Connected, Disconnected, AlreadyInState, NotBluetooth, NotSupported, TimedOut, Failed }

/// <summary>
/// Connects / disconnects paired Bluetooth audio devices using the documented KSPROPSETID_BtAudio
/// one-shot properties (KSPROPERTY_ONESHOT_RECONNECT / KSPROPERTY_ONESHOT_DISCONNECT) on the endpoint's KS filter.
/// The driver only reports that an *attempt* started, so the result is confirmed by waiting for the
/// endpoint state to actually change. This class never reports "connected" unless Windows says so.
/// </summary>
public sealed class BluetoothConnectionManager
{
    private readonly DeviceDiscovery _discovery;
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(12);

    public BluetoothConnectionManager(DeviceDiscovery discovery) { _discovery = discovery; }

    public Task<BluetoothResult> ConnectAsync(string endpointId, CancellationToken ct = default) =>
        RunAsync(endpointId, KsConstants.KSPROPERTY_ONESHOT_RECONNECT, EndpointState.Active, ct);

    public Task<BluetoothResult> DisconnectAsync(string endpointId, CancellationToken ct = default) =>
        RunAsync(endpointId, KsConstants.KSPROPERTY_ONESHOT_DISCONNECT, EndpointState.Unplugged, ct);

    private async Task<BluetoothResult> RunAsync(string endpointId, uint property, EndpointState wanted, CancellationToken ct)
    {
        var info = _discovery.Find(endpointId) ?? (await _discovery.RefreshAsync()).FirstOrDefault(d => d.Id == endpointId);
        if (info == null) return BluetoothResult.Failed;
        if (!info.IsBluetooth) return BluetoothResult.NotBluetooth;
        if (info.State == wanted) return BluetoothResult.AlreadyInState;

        string verb = property == KsConstants.KSPROPERTY_ONESHOT_RECONNECT ? "connect" : "disconnect";
        int hr = await _discovery.ComThread.InvokeAsync(() => SendOneShot(endpointId, property));
        if (hr < 0)
        {
            Log.Warn($"Bluetooth {verb} request for {info.DisplayName} failed: 0x{hr:X8}{Hr.Describe(hr)}");
            return hr == unchecked((int)0x80070490) || hr == unchecked((int)0x80070032) ? BluetoothResult.NotSupported : BluetoothResult.Failed;
        }
        Log.Info($"Bluetooth {verb} requested for {info.DisplayName}; waiting for Windows to confirm");

        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < Timeout)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(400, ct);
            var now = (await _discovery.RefreshAsync()).FirstOrDefault(d => d.Id == endpointId);
            if (now?.State == wanted)
            {
                Log.Info($"Bluetooth {verb} confirmed for {info.DisplayName} after {sw.ElapsedMilliseconds} ms");
                return wanted == EndpointState.Active ? BluetoothResult.Connected : BluetoothResult.Disconnected;
            }
        }
        Log.Warn($"Bluetooth {verb} for {info.DisplayName} not confirmed within {Timeout.TotalSeconds:0} s");
        return BluetoothResult.TimedOut;
    }

    /// <summary>Runs on the COM thread.</summary>
    private int SendOneShot(string endpointId, uint propertyId)
    {
        IMMDevice? endpoint = null, filter = null; object? topoObj = null, ks = null; IConnector? conn = null;
        try
        {
            endpoint = _discovery.GetDevice(endpointId);
            if (endpoint == null) return Hr.E_NOTFOUND;
            var iid = Iids.IDeviceTopology;
            int hr = endpoint.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out topoObj);
            if (hr < 0) return hr;
            var topo = (IDeviceTopology)topoObj;
            hr = topo.GetConnector(0, out conn); if (hr < 0) return hr;
            hr = conn.GetDeviceIdConnectedTo(out var filterId); if (hr < 0) return hr;
            hr = GetEnumerator().GetDevice(filterId, out filter); if (hr < 0) return hr;
            var ksIid = Iids.IKsControl;
            hr = filter.Activate(ref ksIid, ClsCtx.All, IntPtr.Zero, out ks); if (hr < 0) return hr;
            var prop = new KsProperty { Set = KsConstants.KSPROPSETID_BtAudio, Id = propertyId, Flags = KsConstants.KSPROPERTY_TYPE_GET };
            return ((IKsControl)ks).KsProperty(ref prop, (uint)Marshal.SizeOf<KsProperty>(), IntPtr.Zero, 0, out _);
        }
        catch (COMException ex) { return ex.HResult; }
        finally { Com.Release(ks); Com.Release(filter); Com.Release(conn); Com.Release(topoObj); Com.Release(endpoint); }
    }

    private static IMMDeviceEnumerator? _enum;
    private static IMMDeviceEnumerator GetEnumerator() => _enum ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();

    /// <summary>Opens the Windows Bluetooth settings page (pairing stays in Windows).</summary>
    public static void OpenBluetoothSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Could not open Bluetooth settings: " + ex.Message); }
    }

    public static void OpenSoundSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("Could not open Sound settings: " + ex.Message); }
    }
}
