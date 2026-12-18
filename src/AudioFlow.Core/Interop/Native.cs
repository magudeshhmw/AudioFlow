using System.Runtime.InteropServices;

namespace AudioFlow.Core.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct Blob
{
    public uint cbSize;
    public IntPtr pBlobData;
}

/// <summary>PROPVARIANT (24 bytes on x64). Always call Clear() after use.</summary>
[StructLayout(LayoutKind.Explicit)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(8)] public IntPtr pointerValue;
    [FieldOffset(8)] public uint uintValue;
    [FieldOffset(8)] public int intValue;
    [FieldOffset(8)] public long longValue;
    [FieldOffset(8)] public short boolValue;
    [FieldOffset(8)] public Blob blob;

    public const ushort VT_EMPTY = 0, VT_I4 = 3, VT_BOOL = 11, VT_UI4 = 19, VT_UI8 = 21,
        VT_LPWSTR = 31, VT_BLOB = 65, VT_CLSID = 72, VT_INT = 22, VT_UINT = 23;

    public object? ToObject()
    {
        switch (vt)
        {
            case VT_EMPTY: return null;
            case VT_LPWSTR: return Marshal.PtrToStringUni(pointerValue);
            case VT_UI4: case VT_UINT: return uintValue;
            case VT_I4: case VT_INT: return intValue;
            case VT_UI8: return (ulong)longValue;
            case VT_BOOL: return boolValue != 0;
            case VT_CLSID: return pointerValue == IntPtr.Zero ? null : Marshal.PtrToStructure<Guid>(pointerValue);
            case VT_BLOB:
                var bytes = new byte[blob.cbSize];
                if (blob.cbSize > 0) Marshal.Copy(blob.pBlobData, bytes, 0, (int)blob.cbSize);
                return bytes;
            default: return $"<vt {vt}>";
        }
    }

    public void Clear() => Native.PropVariantClear(ref this);
}

internal static class Native
{
    [DllImport("ole32.dll")]
    public static extern int PropVariantClear(ref PropVariant pvar);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr CreateEventW(IntPtr attributes, bool manualReset, bool initialState, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr handle);

    public const uint WAIT_OBJECT_0 = 0, WAIT_TIMEOUT = 0x102;

    [DllImport("avrt.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr AvSetMmThreadCharacteristicsW(string taskName, ref uint taskIndex);

    [DllImport("avrt.dll", SetLastError = true)]
    public static extern bool AvRevertMmThreadCharacteristics(IntPtr avrtHandle);
}

/// <summary>Registers the calling thread with MMCSS for the lifetime of the object.</summary>
internal sealed class MmcssScope : IDisposable
{
    private IntPtr _handle;
    public MmcssScope(string task = "Pro Audio")
    {
        uint index = 0;
        try { _handle = Native.AvSetMmThreadCharacteristicsW(task, ref index); } catch { _handle = IntPtr.Zero; }
    }
    public void Dispose()
    {
        if (_handle != IntPtr.Zero) { Native.AvRevertMmThreadCharacteristics(_handle); _handle = IntPtr.Zero; }
    }
}

/// <summary>Auto-reset Win32 event owned by an audio stream.</summary>
internal sealed class AutoResetEventHandle : IDisposable
{
    public IntPtr Handle { get; private set; }
    public AutoResetEventHandle()
    {
        Handle = Native.CreateEventW(IntPtr.Zero, false, false, null);
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("CreateEvent failed: " + Marshal.GetLastWin32Error());
    }
    public bool Wait(uint ms) => Native.WaitForSingleObject(Handle, ms) == Native.WAIT_OBJECT_0;
    public void Dispose()
    {
        if (Handle != IntPtr.Zero) { Native.CloseHandle(Handle); Handle = IntPtr.Zero; }
    }
}

public sealed class AudioException : Exception
{
    public int HResult32 { get; }
    public AudioException(string message, int hr) : base($"{message} (0x{hr:X8}{Hr.Describe(hr)})") { HResult32 = hr; HResult = hr; }
    public bool IsDeviceInvalidated => HResult32 == Hr.AUDCLNT_E_DEVICE_INVALIDATED || HResult32 == Hr.AUDCLNT_E_SERVICE_NOT_RUNNING;
}

public static class Hr
{
    public const int S_OK = 0;
    public const int AUDCLNT_E_DEVICE_INVALIDATED = unchecked((int)0x88890004);
    public const int AUDCLNT_E_DEVICE_IN_USE = unchecked((int)0x8889000A);
    public const int AUDCLNT_E_UNSUPPORTED_FORMAT = unchecked((int)0x88890008);
    public const int AUDCLNT_E_SERVICE_NOT_RUNNING = unchecked((int)0x88890010);
    public const int AUDCLNT_E_BUFFER_SIZE_NOT_ALIGNED = unchecked((int)0x88890019);
    public const int AUDCLNT_E_RESOURCES_INVALIDATED = unchecked((int)0x88890026);
    public const int E_NOTFOUND = unchecked((int)0x80070490);
    public const int E_ACCESSDENIED = unchecked((int)0x80070005);

    public static void Check(int hr, string what)
    {
        if (hr < 0) throw new AudioException(what, hr);
    }

    public static string Describe(int hr) => hr switch
    {
        AUDCLNT_E_DEVICE_INVALIDATED => " device invalidated",
        AUDCLNT_E_DEVICE_IN_USE => " device in use (exclusive mode by another app)",
        AUDCLNT_E_UNSUPPORTED_FORMAT => " unsupported format",
        AUDCLNT_E_SERVICE_NOT_RUNNING => " audio service not running",
        AUDCLNT_E_RESOURCES_INVALIDATED => " resources invalidated",
        E_NOTFOUND => " not found",
        E_ACCESSDENIED => " access denied",
        _ => ""
    };
}
