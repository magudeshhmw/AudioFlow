using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using AudioFlow.Sync;

namespace AudioFlow.Sync.Tests;

[TestClass]
public sealed class PhoneAudioLinkTests
{
    private static readonly TimeSpan T = TimeSpan.FromSeconds(20);

    [TestMethod]
    public async Task AudioPackets_ArriveOnlyAfterAuthentication_InOrder()
    {
        var id = PcIdentity.Create();
        var paired = new PairedDevices();
        await using var s = new SyncServer(id, paired, "pc-aaaaaaaaaaaa", "Test PC", port: 0, bind: IPAddress.Loopback) { ConfirmPairing = (_, _) => Task.FromResult(true) };
        var got = new List<byte[]>();
        var three = new TaskCompletionSource();
        s.AudioReceived += (_, d) => { lock (got) { got.Add(d.ToArray()); if (got.Count == 3) three.TrySetResult(); } };
        await s.StartAsync(); s.OpenPairing();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        PinnedPc pin;
        await using (var p = new SyncClient(key, "ph-0123456789ab", "Test phone"))
            pin = await p.PairAsync("127.0.0.1", s.Port, _ => Task.FromResult(true), new CancellationTokenSource(T).Token);

        await using var c = new SyncClient(key, "ph-0123456789ab", "Test phone");
        await c.AuthenticateAsync("127.0.0.1", s.Port, pin, new CancellationTokenSource(T).Token);
        for (byte i = 1; i <= 3; i++) await c.SendAudioAsync([i, i, i, i]);
        await three.Task.WaitAsync(T);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, got.Select(g => g[0]).ToArray());
    }

    [TestMethod]
    public async Task Discovery_AnswersWithPortIdAndName()
    {
        // own free port: a real AudioFlow running on this PC also listens on 47821 and would answer instead
        using var r = new DiscoveryResponder(47820, "pc-aaaaaaaaaaaa", () => "My PC", listenPort: 0);
        using var u = new UdpClient(AddressFamily.InterNetwork);
        var req = Encoding.ASCII.GetBytes(DiscoveryResponder.Request);
        await u.SendAsync(req, new IPEndPoint(IPAddress.Loopback, r.LocalPort));
        var a = await u.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual("AUDIOFLOW-PC 1 47820 pc-aaaaaaaaaaaa My PC", Encoding.UTF8.GetString(a.Buffer));
    }
}
