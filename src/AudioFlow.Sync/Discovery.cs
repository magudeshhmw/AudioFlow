using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AudioFlow.Sync;

/// <summary>
/// Lets the phone find this PC on the local network without typing an address. The phone broadcasts
/// "AUDIOFLOW-DISCOVER 1" to UDP <see cref="Port"/>; the PC answers (to the sender only) with
/// "AUDIOFLOW-PC 1 &lt;port&gt; &lt;node id&gt; &lt;name&gt;". Only answers senders on private (local) addresses. The
/// answer reveals only what the PC's pairing screen already shows; trust still comes from pairing.
/// </summary>
public sealed class DiscoveryResponder : IDisposable
{
    public const int Port = 47821;
    public const string Request = "AUDIOFLOW-DISCOVER 1";
    private readonly UdpClient _udp;
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<string> _answer;

    /// <summary>The UDP port actually listened on (tests pass listenPort 0 to get a free one).</summary>
    public int LocalPort => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;

    public DiscoveryResponder(int syncPort, string nodeId, Func<string> name, int listenPort = Port)
    {
        _answer = () => $"AUDIOFLOW-PC 1 {syncPort} {nodeId} {name().Replace('\n', ' ')}";
        _udp = new UdpClient(AddressFamily.InterNetwork);
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, listenPort));
        _ = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var r = await _udp.ReceiveAsync(_cts.Token);
                if (!WsChannel.IsLocalNetwork(r.RemoteEndPoint.Address)) continue;
                if (Encoding.ASCII.GetString(r.Buffer).Trim() != Request) continue;
                var bytes = Encoding.UTF8.GetBytes(_answer());
                await _udp.SendAsync(bytes, r.RemoteEndPoint, _cts.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) { await Task.Delay(200); }
        }
    }

    public void Dispose() { _cts.Cancel(); _udp.Dispose(); }
}
