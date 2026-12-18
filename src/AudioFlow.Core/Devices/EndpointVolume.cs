using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Devices;

/// <summary>
/// Reads/writes the *Windows* (system) volume of an endpoint via IAudioEndpointVolume.
/// AudioFlow only calls <see cref="SetAsync"/> in response to an explicit user action on a control
/// labelled "Windows volume"; it never changes it on its own.
/// </summary>
public static class EndpointVolume
{
    private static Guid _context = new("8d1f9a2c-3c55-4d6b-9a0e-5d7b6f1e2a10");

    public static Task<(float Level, bool Muted)?> GetAsync(DeviceDiscovery discovery, string id) =>
        discovery.ComThread.InvokeAsync<(float, bool)?>(() =>
        {
            var vol = Activate(discovery, id, out var dev);
            try
            {
                if (vol == null) return null;
                vol.GetMasterVolumeLevelScalar(out float level);
                vol.GetMute(out bool muted);
                return (level, muted);
            }
            finally { Com.Release(vol); Com.Release(dev); }
        });

    public static Task SetAsync(DeviceDiscovery discovery, string id, float? level, bool? muted) =>
        discovery.ComThread.InvokeAsync(() =>
        {
            var vol = Activate(discovery, id, out var dev);
            try
            {
                if (vol == null) return;
                if (level is float l) vol.SetMasterVolumeLevelScalar(Math.Clamp(l, 0f, 1f), ref _context);
                if (muted is bool m) vol.SetMute(m, ref _context);
            }
            finally { Com.Release(vol); Com.Release(dev); }
        });

    private static IAudioEndpointVolume? Activate(DeviceDiscovery discovery, string id, out IMMDevice? dev)
    {
        dev = discovery.GetDevice(id);
        if (dev == null) return null;
        var iid = Iids.IAudioEndpointVolume;
        return dev.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var o) >= 0 ? (IAudioEndpointVolume)o : null;
    }
}
