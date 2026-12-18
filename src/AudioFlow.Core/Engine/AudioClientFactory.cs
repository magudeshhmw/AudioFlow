using System.Runtime.InteropServices;
using AudioFlow.Core.Interop;

namespace AudioFlow.Core.Engine;

internal static class AudioClientFactory
{
    public static IAudioClient Activate(IMMDevice device)
    {
        var iid = Iids.IAudioClient;
        Hr.Check(device.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out var obj), "IMMDevice.Activate(IAudioClient)");
        return (IAudioClient)obj;
    }

    /// <summary>Returns the shared-mode mix format. Caller owns the returned pointer (CoTaskMemFree).</summary>
    public static (AudioFormat Format, IntPtr Pointer) GetMixFormat(IAudioClient client)
    {
        Hr.Check(client.GetMixFormat(out var p), "GetMixFormat");
        try { return (AudioFormat.FromPointer(p), p); }
        catch { Marshal.FreeCoTaskMem(p); throw; }
    }

    public static T GetService<T>(IAudioClient client, Guid iid) where T : class
    {
        Hr.Check(client.GetService(ref iid, out var obj), "GetService " + typeof(T).Name);
        return (T)obj;
    }

    public const long HnsPerMs = 10_000;
}
