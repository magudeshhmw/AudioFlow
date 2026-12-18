using System.Runtime.InteropServices;
using System.Text;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Engine;

namespace AudioFlow.Core.Diagnostics;

public enum Severity { Info, Warning, Problem }

public sealed record CompatibilityItem(Severity Severity, string Title, string Detail);

/// <summary>Honest compatibility hints, derived from what Windows actually reports.</summary>
public static class CompatibilityReport
{
    public static IReadOnlyList<CompatibilityItem> Evaluate(IReadOnlyList<AudioDeviceInfo> devices, EngineSnapshot snap, IReadOnlyList<string> selectedIds)
    {
        var items = new List<CompatibilityItem>();
        var selected = devices.Where(d => selectedIds.Contains(d.Id)).ToList();
        int btActive = selected.Count(d => d.IsBluetooth && d.IsConnected);
        var radios = BluetoothRadios();

        if (radios.Count == 0 && selected.Any(d => d.IsBluetooth))
            items.Add(new(Severity.Problem, "No Bluetooth radio found", "Windows reports no Bluetooth adapter. Bluetooth outputs cannot connect."));

        if (btActive >= 3)
            items.Add(new(radios.Count > 1 ? Severity.Info : Severity.Warning,
                $"{btActive} Bluetooth outputs on {Math.Max(1, radios.Count)} radio(s)",
                "All Bluetooth links share the radio's air-time. Two streams are usually stable; three or more depend on the adapter, " +
                "codec and 2.4 GHz Wi-Fi traffic. If you hear stutter, connect Wi-Fi at 5 GHz, keep devices close, " +
                "add a second USB Bluetooth adapter, or mix in wired/USB/HDMI outputs."));

        foreach (var d in selected.Where(d => d.Kind == DeviceKind.BluetoothHandsFree))
            items.Add(new(Severity.Warning, $"{d.DisplayName}: hands-free endpoint",
                "This is the call (HFP) endpoint. Using it switches the headset to mono call quality. Choose the stereo endpoint of the same device instead."));

        foreach (var d in selected.Where(d => d.State == EndpointState.Disabled))
            items.Add(new(Severity.Problem, $"{d.DisplayName} is disabled", "Enable it in Windows Sound settings → All sound devices."));

        foreach (var o in snap.Outputs)
        {
            if (o.Status == OutputStatus.Excluded)
                items.Add(new(Severity.Info, $"{o.Name} is the audio source", "It already plays the sound natively, so AudioFlow does not send a second copy (that would cause an echo/feedback loop)."));
            if (o.Status == OutputStatus.Playing && o.Uptime > TimeSpan.FromSeconds(30) && o.Resyncs > 3)
                items.Add(new(Severity.Warning, $"{o.Name} is unstable", $"{o.Resyncs} re-syncs and {o.Underruns} underruns. Try a larger buffer in Settings → Audio, or move closer to the device."));
            if (o.Status is OutputStatus.Faulted && o.Message.Contains("exclusive", StringComparison.OrdinalIgnoreCase))
                items.Add(new(Severity.Problem, $"{o.Name} is busy", "Another app is using it in exclusive mode. Close that app or disable exclusive mode in the device's Advanced properties."));
        }

        if (snap.Source != null && snap.Source.Discontinuities > 50)
            items.Add(new(Severity.Info, "Capture glitches detected", $"{snap.Source.Discontinuities} discontinuities reported by Windows on the source. This usually happens when the system is under heavy load."));

        if (items.Count == 0)
            items.Add(new(Severity.Info, "No problems detected", "Everything Windows reports looks compatible."));
        return items;
    }

    public static string BuildText(IReadOnlyList<AudioDeviceInfo> devices, EngineSnapshot snap, IReadOnlyList<string> selectedIds, string appVersion)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"AudioFlow {appVersion} diagnostics — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"OS: {Environment.OSVersion.VersionString}, {(Environment.Is64BitProcess ? "x64" : "x86")}, .NET {Environment.Version}");
        sb.AppendLine("Bluetooth radios: " + (BluetoothRadios() is { Count: > 0 } r ? string.Join("; ", r) : "none reported"));
        sb.AppendLine();
        sb.AppendLine("Render endpoints:");
        foreach (var d in devices)
            sb.AppendLine($"  {(selectedIds.Contains(d.Id) ? "[x]" : "[ ]")} {d.DisplayName,-36} {d.Kind,-18} {d.State,-10} {(d.IsDefault ? "DEFAULT " : "")}{d.MixFormat}  {d.Id}");
        sb.AppendLine();
        sb.AppendLine($"Engine: {snap.State} {snap.Message}");
        if (snap.Source is { } s)
            sb.AppendLine($"Source: {s.Name} {s.Format} captured {s.FramesCaptured} frames, discontinuities {s.Discontinuities}, {(s.EventDriven ? "event" : "polled")}");
        foreach (var o in snap.Outputs)
            sb.AppendLine($"  {o.Name,-36} {o.Status,-16} queue {o.QueueMs,6:0.0} ms  latency {o.LatencyMs,6:0.0} ms  drift {o.DriftPpm,7:0.0} ppm  " +
                          $"underruns {o.Underruns}  resyncs {o.Resyncs}  {o.Format}  {o.Message}");
        sb.AppendLine();
        sb.AppendLine("Compatibility:");
        foreach (var i in Evaluate(devices, snap, selectedIds)) sb.AppendLine($"  [{i.Severity}] {i.Title} — {i.Detail}");
        sb.AppendLine();
        sb.AppendLine("Recent log:");
        foreach (var l in Log.RecentLines().TakeLast(200)) sb.AppendLine("  " + l);
        return sb.ToString();
    }

    // ── Bluetooth radio names via SetupAPI (GUID_DEVCLASS_BLUETOOTH, present devices) ──

    private static readonly Guid BluetoothClass = new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");

    public static IReadOnlyList<string> BluetoothRadios()
    {
        var names = new List<string>();
        var cls = BluetoothClass;
        IntPtr set = SetupDiGetClassDevsW(ref cls, null, IntPtr.Zero, DIGCF_PRESENT);
        if (set == new IntPtr(-1)) return names;
        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            var buf = new byte[1024];
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                if (!SetupDiGetDeviceInstanceIdW(set, ref data, buf, (uint)(buf.Length / 2), out _)) continue;
                string inst = Encoding.Unicode.GetString(buf).TrimEnd('\0').Split('\0')[0];
                // Radios are USB/PCI/ACPI devices; BTHENUM / BTHLE children are paired peripherals and services.
                if (inst.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) continue;
                Array.Clear(buf);
                if (SetupDiGetDeviceRegistryPropertyW(set, ref data, SPDRP_FRIENDLYNAME, out _, buf, (uint)buf.Length, out _) ||
                    SetupDiGetDeviceRegistryPropertyW(set, ref data, SPDRP_DEVICEDESC, out _, buf, (uint)buf.Length, out _))
                {
                    string name = Encoding.Unicode.GetString(buf).Split('\0')[0];
                    if (name.Length > 0 && !name.Contains("Enumerator", StringComparison.OrdinalIgnoreCase)) names.Add(name);
                }
                Array.Clear(buf);
            }
        }
        catch { }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return names;
    }

    private const uint DIGCF_PRESENT = 0x2, SPDRP_DEVICEDESC = 0x0, SPDRP_FRIENDLYNAME = 0xC;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, byte[] buffer, uint size, out uint required);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, uint property, out uint regType, byte[] buffer, uint size, out uint required);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
}
