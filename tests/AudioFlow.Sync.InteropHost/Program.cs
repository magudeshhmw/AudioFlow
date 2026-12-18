// Interop host for mobile/sync LiveInteropTest. Usage: InteropHost <dir> [seconds]
// Writes <dir>/port.txt when listening, <dir>/code.txt with the 6-digit code it computed, and <dir>/received.txt
// with one line per protocol message received. Pairing is auto-confirmed HERE ONLY (test host, loopback only).
using System.Net;
using AudioFlow.Protocol;
using AudioFlow.Sync;

var dir = args.Length > 0 ? args[0] : throw new ArgumentException("usage: InteropHost <dir> [seconds]");
int seconds = args.Length > 1 ? int.Parse(args[1]) : 180;
Directory.CreateDirectory(dir);
foreach (var f in new[] { "port.txt", "code.txt", "received.txt" }) File.Delete(Path.Combine(dir, f));

using var id = PcIdentity.Create();
await using var server = new SyncServer(id, new PairedDevices(), "pc-0000000c5a17", "Interop host", port: 0, bind: IPAddress.Loopback);
server.ConfirmPairing = (r, _) => { File.WriteAllText(Path.Combine(dir, "code.txt"), r.Code); Console.WriteLine($"pairing {r.Name} code {r.Code}"); return Task.FromResult(true); };
server.CommandHandler = (_, c) => Task.FromResult(new Ack(c.CommandId, AckStatus.Rejected, ReasonCode.NotSupportedByDevice, "Interop test host: no real devices."));
server.MessageReceived += (s, e) =>
{
    string line = e.Body switch
    {
        Inventory i => $"inventory {i.Devices.Count} device(s) {string.Join(",", i.Devices.Select(d => d.DeviceId))}",
        Hello h => $"hello {h.NodeName} v{string.Join(",", h.ProtocolVersions)}",
        Command c => $"command {Wire.Name(c.Action)} {c.CommandId}",
        _ => Wire.Name(e.Type),
    };
    File.AppendAllText(Path.Combine(dir, "received.txt"), line + Environment.NewLine);
};
server.Log += m => Console.WriteLine(m);
await server.StartAsync();
server.OpenPairing(TimeSpan.FromSeconds(seconds));
File.WriteAllText(Path.Combine(dir, "port.txt"), server.Port.ToString());
Console.WriteLine($"listening on 127.0.0.1:{server.Port}");
await Task.Delay(TimeSpan.FromSeconds(seconds));
