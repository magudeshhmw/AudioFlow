using System.Net;
using System.Security.Cryptography;
using AudioFlow.Protocol;
using AudioFlow.Sync;

namespace AudioFlow.Sync.Tests;

/// <summary>Real TLS + WebSocket over loopback: the same code paths a phone on the LAN uses.</summary>
[TestClass]
public sealed class SessionTests
{
    private static readonly TimeSpan T = TimeSpan.FromSeconds(20);

    private static (SyncServer server, PcIdentity id, PairedDevices paired) NewServer(Func<PairingRequest, Task<bool>>? confirm = null)
    {
        var id = PcIdentity.Create();
        var paired = new PairedDevices();
        var s = new SyncServer(id, paired, "pc-aaaaaaaaaaaa", "Test PC", port: 0, bind: IPAddress.Loopback);
        if (confirm != null) s.ConfirmPairing = (r, _) => confirm(r);
        return (s, id, paired);
    }

    private static async Task<PinnedPc> PairAsync(SyncServer s, ECDsa phoneKey, string node = "ph-0123456789ab")
    {
        await using var c = new SyncClient(phoneKey, node, "Test phone");
        return await c.PairAsync("127.0.0.1", s.Port, _ => Task.FromResult(true), new CancellationTokenSource(T).Token);
    }

    [TestMethod]
    public async Task PairThenReconnect_BothSidesShowSameCode()
    {
        string? pcCode = null;
        var (s, id, paired) = NewServer(r => { pcCode = r.Code; return Task.FromResult(true); });
        await using var _ = s;
        await s.StartAsync();
        s.OpenPairing();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        string? phoneCode = null;
        PinnedPc pin;
        await using (var c = new SyncClient(key, "ph-0123456789ab", "Test phone"))
            pin = await c.PairAsync("127.0.0.1", s.Port, code => { phoneCode = code; return Task.FromResult(true); }, new CancellationTokenSource(T).Token);

        Assert.IsNotNull(pcCode);
        Assert.AreEqual(pcCode, phoneCode, "both screens show the same 6 digits");
        Assert.AreEqual("pc-aaaaaaaaaaaa", pin.NodeId);
        CollectionAssert.AreEqual(id.SpkiHash, pin.SpkiSha256);
        Assert.IsNotNull(paired.Find("ph-0123456789ab"));
        Assert.IsFalse(s.IsPairingOpen, "a pairing window admits one phone");

        await using var again = new SyncClient(key, "ph-0123456789ab", "Test phone");
        await again.AuthenticateAsync("127.0.0.1", s.Port, pin, new CancellationTokenSource(T).Token);
        var hello = await again.ReceiveAsync(new CancellationTokenSource(T).Token);
        Assert.IsInstanceOfType<Hello>(hello!.Body);
        Assert.AreEqual("pc-aaaaaaaaaaaa", hello.From);
    }

    [TestMethod]
    public async Task PcUserSaysNo_NothingStored()
    {
        var (s, _, paired) = NewServer(_ => Task.FromResult(false));
        await using var _s = s;
        await s.StartAsync(); s.OpenPairing();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ex = await Assert.ThrowsExactlyAsync<PairingFailedException>(() => PairAsync(s, key));
        Assert.AreEqual("user_rejected", ex.Reason);
        Assert.IsEmpty(paired.All);
    }

    [TestMethod]
    public async Task PhoneUserSaysNo_NothingStored()
    {
        var (s, _, paired) = NewServer(_ => Task.FromResult(true));
        await using var _s = s;
        await s.StartAsync(); s.OpenPairing();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await using var c = new SyncClient(key, "ph-0123456789ab", "Test phone");
        await Assert.ThrowsExactlyAsync<PairingFailedException>(() => c.PairAsync("127.0.0.1", s.Port, _ => Task.FromResult(false), new CancellationTokenSource(T).Token));
        await Task.Delay(300);
        Assert.IsEmpty(paired.All);
    }

    [TestMethod]
    public async Task PairingWhileClosed_IsRefused()
    {
        var (s, _, paired) = NewServer(_ => Task.FromResult(true));
        await using var _s = s;
        await s.StartAsync(); // OpenPairing not called
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ex = await Assert.ThrowsExactlyAsync<PairingFailedException>(() => PairAsync(s, key));
        Assert.AreEqual("pairing_closed", ex.Reason);
        Assert.IsEmpty(paired.All);
    }

    [TestMethod]
    public async Task UnknownAndRevokedPhones_AreRefused_AndWrongKeyFailsSignature()
    {
        var (s, _, _) = NewServer(_ => Task.FromResult(true));
        await using var _s = s;
        await s.StartAsync(); s.OpenPairing();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pin = await PairAsync(s, key);

        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await using (var c = new SyncClient(other, "ph-0123456789ab", "Impostor"))
            Assert.AreEqual("bad_signature", (await Assert.ThrowsExactlyAsync<PairingFailedException>(() =>
                c.AuthenticateAsync("127.0.0.1", s.Port, pin, new CancellationTokenSource(T).Token))).Reason);

        await using (var c = new SyncClient(key, "ph-ffffffffffff", "Never paired"))
            Assert.AreEqual("unknown_device", (await Assert.ThrowsExactlyAsync<PairingFailedException>(() =>
                c.AuthenticateAsync("127.0.0.1", s.Port, pin, new CancellationTokenSource(T).Token))).Reason);

        Assert.IsTrue(s.Unpair("ph-0123456789ab"));
        await using (var c = new SyncClient(key, "ph-0123456789ab", "Revoked"))
            Assert.AreEqual("unknown_device", (await Assert.ThrowsExactlyAsync<PairingFailedException>(() =>
                c.AuthenticateAsync("127.0.0.1", s.Port, pin, new CancellationTokenSource(T).Token))).Reason);
    }

    [TestMethod]
    public async Task DifferentPcKey_FailsThePin()
    {
        var (s, _, _) = NewServer(_ => Task.FromResult(true));
        await using var _s = s;
        await s.StartAsync(); s.OpenPairing();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pin = await PairAsync(s, key);
        var forged = pin with { SpkiSha256 = SHA256.HashData([1, 2, 3]) };
        await using var c = new SyncClient(key, "ph-0123456789ab", "Test phone");
        await Assert.ThrowsExactlyAsync<System.Security.Authentication.AuthenticationException>(() =>
            c.AuthenticateAsync("127.0.0.1", s.Port, forged, new CancellationTokenSource(T).Token));
    }

    [TestMethod]
    public async Task CommandsGetTheHandlersAck_AndSpoofedSenderIsCut()
    {
        var (s, _, _) = NewServer(_ => Task.FromResult(true));
        await using var _s = s;
        Command? seen = null;
        s.CommandHandler = (_, c) => { seen = c; return Task.FromResult(new Ack(c.CommandId, AckStatus.Rejected, ReasonCode.NotSupportedByDevice, "test")); };
        await s.StartAsync(); s.OpenPairing();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pin = await PairAsync(s, key);

        await using var c = new SyncClient(key, "ph-0123456789ab", "Test phone");
        var ct = new CancellationTokenSource(T).Token;
        await c.AuthenticateAsync("127.0.0.1", s.Port, pin, ct);
        await c.SendAsync(new Hello("Test phone", Platform.Android, "0.4.0", [1], []), ct);
        await c.SendAsync(new Command("cmd-1", CommandAction.SetVolume, CommandTarget.Device("pc-aaaaaaaaaaaa/x"), Level: 40), ct);
        Envelope? e;
        do e = await c.ReceiveAsync(ct); while (e != null && e.Body is not Ack);
        var ack = (Ack)e!.Body;
        Assert.AreEqual("cmd-1", ack.CommandId);
        Assert.AreEqual(AckStatus.Rejected, ack.Status);
        Assert.AreEqual(40, seen!.Level);
        Assert.AreEqual(1, s.Sessions.Single().Version);

        // A message claiming to be from someone else ends the session.
        await c.SendRawAsync(ProtocolCodec.Serialize(new Envelope(1, "m-x", 0, "ph-ffffffffffff", new Heartbeat(1, 1))), ct);
        do e = await c.ReceiveAsync(ct); while (e != null && e.Body is not ErrorBody);
        Assert.AreEqual(ErrorCode.Unauthorized, ((ErrorBody)e!.Body).Code);
    }

    [TestMethod]
    public void LocalNetworkFilter()
    {
        foreach (var a in new[] { "127.0.0.1", "10.1.2.3", "172.16.0.1", "172.31.255.255", "192.168.1.20", "169.254.3.3", "::1", "fe80::1", "fd00::5", "::ffff:192.168.0.2" })
            Assert.IsTrue(WsChannel.IsLocalNetwork(IPAddress.Parse(a)), a);
        foreach (var a in new[] { "8.8.8.8", "172.32.0.1", "192.169.0.1", "2001:db8::1", "100.64.0.1" })
            Assert.IsFalse(WsChannel.IsLocalNetwork(IPAddress.Parse(a)), a);
    }
}
