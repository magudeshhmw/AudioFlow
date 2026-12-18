using System.Runtime.InteropServices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Devices;

/// <summary>
/// Makes a device the Windows output ("default device"), the same change as picking it in the taskbar
/// sound menu. Only done when the user presses the button for it. Windows has no documented API for this;
/// this uses the same system interface the Windows Sound control panel uses (IPolicyConfig), as other
/// sound switchers do. If a future Windows changes it, the call fails and the user is told.
/// </summary>
public static class MainOutput
{
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        // Slots before SetDefaultEndpoint; never called (only their order matters).
        [PreserveSig] int GetMixFormat();
        [PreserveSig] int GetDeviceFormat();
        [PreserveSig] int ResetDeviceFormat();
        [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod();
        [PreserveSig] int SetProcessingPeriod();
        [PreserveSig] int GetShareMode();
        [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue();
        [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
    }

    /// <summary>True if Windows now plays to <paramref name="deviceId"/> (for media and for calls' "console" role).</summary>
    public static Task<bool> SetAsync(DeviceDiscovery discovery, string deviceId) =>
        discovery.ComThread.InvokeAsync(() =>
        {
            object? o = null;
            try
            {
                o = new PolicyConfigClient();
                var pc = (IPolicyConfig)o;
                int a = pc.SetDefaultEndpoint(deviceId, ERole.eConsole);
                int b = pc.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
                if (a < 0 || b < 0) { Log.Warn($"Setting the Windows output failed (0x{a:X8}, 0x{b:X8})"); return false; }
                Log.Info("Windows output set by the user: " + deviceId);
                return true;
            }
            catch (Exception ex) { Log.Warn("Setting the Windows output failed: " + ex.Message); return false; }
            finally { Com.Release(o); }
        });
}
