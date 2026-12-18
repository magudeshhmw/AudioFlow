using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using AudioFlow.Core.Devices;
using AudioFlow.Core.Diagnostics;
using AudioFlow.Core.Network;
using AudioFlow.Protocol;
using AudioFlow.Sync;

namespace AudioFlow.App.Services;

/// <summary>
/// The PC end of the phone link: TLS server (pairing + sessions, protocol/PAIRING.md), the local-network
/// "find my PC" responder, and playback of audio the phone sends. Keys stay on this PC: the PC's private
/// key is encrypted for the current Windows user (DPAPI).
/// </summary>
public sealed class PhoneLink : IAsyncDisposable
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioFlow");
    private readonly PcIdentity _identity;
    private DiscoveryResponder? _discovery;
    public SyncServer Server { get; }
    public PairedDevices Paired { get; }
    public PhoneAudioPlayer Audio { get; }
    public string? StartError { get; private set; }

    public PhoneLink(DeviceDiscovery devices, string nodeId, string pcName)
    {
        Directory.CreateDirectory(Folder);
        _identity = LoadOrCreateIdentity();
        Paired = new PairedDevices(Path.Combine(Folder, "paired-phones.json"));
        Server = new SyncServer(_identity, Paired, nodeId, pcName);
        Audio = new PhoneAudioPlayer(devices);
        Server.AudioReceived += (_, data) => Audio.Push(data);
        Server.Log += m => Log.Info("Phone link: " + m);
    }

    public async Task StartAsync(string nodeId, Func<string> name)
    {
        try
        {
            await Server.StartAsync();
            _discovery = new DiscoveryResponder(Server.Port, nodeId, name);
            Log.Info($"Phone link listening on port {Server.Port}");
        }
        catch (Exception ex)
        {
            StartError = ex is SocketException ? "Another program is using AudioFlow's network port, so phones can't connect." : ex.Message;
            Log.Warn("Phone link didn't start: " + ex.Message);
        }
    }

    /// <summary>This PC's local IPv4 addresses (what a phone would type if finding the PC automatically doesn't work).</summary>
    public static IReadOnlyList<string> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            // virtual adapters (WSL, Hyper-V, VMware, VirtualBox) can't be reached from a phone
            .Where(n => !new[] { "Hyper-V", "Virtual", "VMware", "VirtualBox", "WSL", "vEthernet" }.Any(v =>
                n.Description.Contains(v, StringComparison.OrdinalIgnoreCase) || n.Name.Contains(v, StringComparison.OrdinalIgnoreCase)))
            // the network with a router (your Wi-Fi) first; a PC hotspot (no gateway) after
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any)))
            .ThenByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && WsChannel.IsLocalNetwork(a) && !IPAddress.IsLoopback(a))
            .Select(a => a.ToString()).Distinct().ToList();

    private static PcIdentity LoadOrCreateIdentity()
    {
        string path = Path.Combine(Folder, "pc-key.bin");
        try
        {
            if (File.Exists(path)) return PcIdentity.FromPkcs8(Dpapi.Unprotect(File.ReadAllBytes(path)));
        }
        catch (Exception ex) { Log.Warn("PC key unreadable, making a new one (phones must pair again): " + ex.Message); }
        var id = PcIdentity.Create();
        File.WriteAllBytes(path, Dpapi.Protect(id.ExportPkcs8()));
        return id;
    }

    public async ValueTask DisposeAsync()
    {
        _discovery?.Dispose();
        Audio.Dispose();
        try { await Server.DisposeAsync(); } catch { }
        _identity.Dispose();
    }

    /// <summary>Windows data protection for the current user (CryptProtectData), without extra packages.</summary>
    private static class Dpapi
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Blob { public int Size; public IntPtr Data; }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref Blob dataIn, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob dataOut);
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref Blob dataIn, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob dataOut);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr p);
        private const int UiForbidden = 0x1;

        public static byte[] Protect(byte[] data) => Run(data, true);
        public static byte[] Unprotect(byte[] data) => Run(data, false);

        private static byte[] Run(byte[] data, bool protect)
        {
            var h = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var input = new Blob { Size = data.Length, Data = h.AddrOfPinnedObject() };
                bool ok = protect
                    ? CryptProtectData(ref input, "AudioFlow PC key", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
                if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                try { var r = new byte[output.Size]; Marshal.Copy(output.Data, r, 0, output.Size); return r; }
                finally { LocalFree(output.Data); }
            }
            finally { h.Free(); }
        }
    }
}
