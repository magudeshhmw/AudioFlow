using System.Runtime.InteropServices;
using AudioFlow.Core.Diagnostics;

namespace AudioFlow.Core.Devices;

/// <summary>
/// Reads the battery level Windows reports for Bluetooth audio devices (the same value Settings › Bluetooth shows).
/// It is stored as DEVPKEY {104EA319-6EE2-4701-BD47-8DDBF425BBE5},2 (a byte 0–100) on a device node in the
/// same container as the audio endpoint. Many devices don't report it; then the result is null and the UI shows nothing.
/// </summary>
public static class BatteryReader
{
    private static readonly DevPropKey BatteryKey = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    private static readonly DevPropKey ContainerKey = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);

    /// <summary>Container id → battery percent, for every present device that reports one. Takes ~10–50 ms; call off the UI thread.</summary>
    public static Dictionary<Guid, int> ReadAll()
    {
        var result = new Dictionary<Guid, int>();
        IntPtr set = SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
        if (set == new IntPtr(-1)) return result;
        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            var buf = new byte[64];
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
            {
                var bk = BatteryKey;
                if (!SetupDiGetDevicePropertyW(set, ref data, ref bk, out uint type, buf, (uint)buf.Length, out uint size, 0)) continue;
                if (type != DEVPROP_TYPE_BYTE || size < 1) continue;
                int level = buf[0];
                var ck = ContainerKey;
                if (!SetupDiGetDevicePropertyW(set, ref data, ref ck, out uint ctype, buf, (uint)buf.Length, out uint csize, 0)) continue;
                if (ctype != DEVPROP_TYPE_GUID || csize < 16) continue;
                var container = new Guid(buf.AsSpan(0, 16));
                if (level is >= 0 and <= 100) result[container] = level;
            }
        }
        catch (Exception ex) { Log.Warn($"Battery read failed: {ex.Message}"); }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return result;
    }

    private const uint DIGCF_PRESENT = 0x2, DIGCF_ALLCLASSES = 0x4;
    private const uint DEVPROP_TYPE_BYTE = 0x3, DEVPROP_TYPE_GUID = 0xD;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA { public uint cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey(Guid fmtid, uint pid) { public Guid Fmtid = fmtid; public uint Pid = pid; }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA data, ref DevPropKey key, out uint type,
        byte[] buffer, uint size, out uint required, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
}
