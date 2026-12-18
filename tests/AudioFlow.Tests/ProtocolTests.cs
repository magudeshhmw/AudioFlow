using System.Text;
using System.Text.Json;
using AudioFlow.Protocol;

namespace AudioFlow.Tests;

/// <summary>
/// Runs the shared fixtures in protocol/fixtures (the Kotlin tests run the same files) plus C#-only checks.
/// Set AUDIOFLOW_WRITE_CANONICAL=1 to (re)write the *.canonical.json files; review them before committing.
/// </summary>
[TestClass]
public sealed class ProtocolTests
{
    private static string Root
    {
        get
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "protocol", "fixtures", "cases.json"))) return d.FullName;
            throw new InvalidOperationException("protocol/fixtures not found above " + AppContext.BaseDirectory);
        }
    }

    private static string Fixture(string rel) => Path.Combine(Root, "protocol", "fixtures", rel.Replace('/', Path.DirectorySeparatorChar));
    private static JsonElement Cases => JsonDocument.Parse(File.ReadAllText(Fixture("cases.json"))).RootElement;

    [TestMethod]
    public void ValidFixtures_ParseAndMatchCanonicalBytes()
    {
        bool write = Environment.GetEnvironmentVariable("AUDIOFLOW_WRITE_CANONICAL") == "1";
        int n = 0;
        foreach (var c in Cases.GetProperty("valid").EnumerateArray())
        {
            string file = c.GetProperty("file").GetString()!;
            var r = ProtocolCodec.Parse(File.ReadAllBytes(Fixture(file)));
            Assert.IsTrue(r.Ok, $"{file}: {r.Error}");
            Assert.AreEqual(c.GetProperty("type").GetString(), Wire.Name(r.Message!.Type), file);
            if (c.GetProperty("canonical").ValueKind == JsonValueKind.Null) { n++; continue; }

            string canonPath = Fixture(c.GetProperty("canonical").GetString()!);
            string ours = ProtocolCodec.Serialize(r.Message);
            if (write) File.WriteAllText(canonPath, ours + "\n", new UTF8Encoding(false));
            string expected = File.ReadAllText(canonPath, Encoding.UTF8).TrimEnd('\n');
            Assert.AreEqual(expected, ours, $"{file}: canonical bytes differ");

            // canonical form is a fixed point
            var again = ProtocolCodec.Parse(ours);
            Assert.IsTrue(again.Ok, $"{file} canonical: {again.Error}");
            Assert.AreEqual(ours, ProtocolCodec.Serialize(again.Message!), $"{file}: not idempotent");
            n++;
        }
        Assert.AreEqual(Cases.GetProperty("valid").GetArrayLength(), n);
    }

    [TestMethod]
    public void InvalidFixtures_ReportExactCodeAndPath()
    {
        int n = 0;
        foreach (var c in Cases.GetProperty("invalid").EnumerateArray())
        {
            byte[] input;
            string name;
            if (c.TryGetProperty("synthetic", out var syn))
            {
                Assert.AreEqual("oversize", syn.GetString());
                input = Oversize(Cases.GetProperty("oversize_bytes").GetInt32());
                name = "oversize";
            }
            else
            {
                name = c.GetProperty("file").GetString()!;
                input = File.ReadAllBytes(Fixture(name));
            }
            var r = ProtocolCodec.Parse(input);
            Assert.IsFalse(r.Ok, $"{name} parsed but should fail");
            Assert.AreEqual(c.GetProperty("code").GetString(), r.Error!.WireCode, $"{name}: {r.Error}");
            Assert.AreEqual(c.GetProperty("path").GetString(), r.Error.Path, $"{name}: {r.Error}");
            n++;
        }
        Assert.AreEqual(Cases.GetProperty("invalid").GetArrayLength(), n);
    }

    /// <summary>The shared definition: {"pad":"aaa…"} with exactly <paramref name="size"/> bytes.</summary>
    internal static byte[] Oversize(int size) => Encoding.UTF8.GetBytes("{\"pad\":\"" + new string('a', size - 10) + "\"}");

    private static Envelope Load(string name) => ProtocolCodec.Parse(File.ReadAllBytes(Fixture($"valid/{name}.json"))).Message!;

    [TestMethod]
    public void ForwardCompatibility_UnknownValuesFallBack()
    {
        var hello = (Hello)Load("hello").Body;
        CollectionAssert.AreEqual(new[] { Feature.MediaControl, Feature.RemoteVolume }, hello.Features.ToArray(), "unknown dropped, sorted, de-duplicated");

        var inv = (Inventory)Load("inventory_windows").Body;
        Assert.AreEqual(DeviceCategory.Other, inv.Devices[2].Category, "unknown category → other");
        CollectionAssert.AreEqual(new[] { Capability.VolumeControl, Capability.MuteControl, Capability.BatteryStatus, Capability.ConnectionControl, Capability.AudioOutput },
            inv.Devices[0].Capabilities.ToArray());
        Assert.AreEqual("Écran – Salon 🎧", inv.Devices[2].DisplayName);

        var part = (Inventory)Load("inventory_android_partial").Body;
        var bud = part.Devices[0];
        Assert.AreEqual(ConnectionStatus.Unknown, bud.ConnectionStatus);
        Assert.IsNull(bud.BatteryLevel, "absent nullable reads as null");
        Assert.IsNull(bud.CompatibilityNote);
        Assert.AreEqual(Platform.Android, bud.Platform);

        Assert.AreEqual(ReasonCode.Other, ((Ack)Load("ack_rejected").Body).ReasonCode);
        Assert.AreEqual(ErrorCode.Other, ((ErrorBody)Load("error").Body).Code);
        Assert.AreEqual(EventKind.Unknown, ((Event)Load("event_unknown_kind").Body).Kind);
        Assert.AreEqual(MediaState.Unknown, ((Event)Load("event_media_session").Body).Session!.State);
    }

    [TestMethod]
    public void UnsupportedAction_StillYieldsCommandId_ForRejectedAck()
    {
        var r = ProtocolCodec.Parse(File.ReadAllBytes(Fixture("invalid/command_unknown_action.json")));
        Assert.AreEqual(ParseErrorCode.UnsupportedAction, r.Error!.Code);
        Assert.AreEqual("cmd-1", r.Error.CommandId);
        Assert.AreEqual("m-0003", r.Error.MessageId);
    }

    [TestMethod]
    public void Serialize_RefusesInvalidMessages()
    {
        var dev = ((Inventory)Load("inventory_windows").Body).Devices[0];
        var noCaps = dev with { Capabilities = [Capability.AudioOutput] };   // still reports volume/battery/mute
        Assert.ThrowsExactly<ProtocolException>(() =>
            ProtocolCodec.Serialize(new Envelope(1, "m-1", 0, "pc-1", new Event(EventKind.DeviceChanged, Device: noCaps))));
        Assert.ThrowsExactly<ProtocolException>(() =>
            ProtocolCodec.Serialize(new Envelope(1, "m-1", 0, "pc-1", new Ack("c-1", AckStatus.Completed, ReasonCode.Busy, null))));
        Assert.ThrowsExactly<ProtocolException>(() =>
            ProtocolCodec.Serialize(new Envelope(1, "bad id", 0, "pc-1", new Heartbeat(1, 1))));
        Assert.ThrowsExactly<ProtocolException>(() =>
            ProtocolCodec.Serialize(new Envelope(1, "m-1", 0, "pc-1", new Command("c-1", CommandAction.MediaPlay, CommandTarget.Device("pc/1")))));
        Assert.ThrowsExactly<ProtocolException>(() =>
            ProtocolCodec.Serialize(new Envelope(1, "m-1", 0, "pc-1", new Event(EventKind.Unknown))));
    }

    [TestMethod]
    public void BuiltMessages_RoundTrip()
    {
        var msgs = new MessageBody[]
        {
            new Hello("PC", Platform.Windows, "1.0.0", [1], [Feature.SynchronizedRendering, Feature.MediaControl]),
            new Command("c-1", CommandAction.SetVolume, CommandTarget.Device("pc/a"), Level: 0),
            new Command("c-2", CommandAction.SetMute, CommandTarget.Device("pc/a"), Muted: false),
            new Command("c-3", CommandAction.RefreshInventory, CommandTarget.None),
            new Ack("c-1", AckStatus.Failed, ReasonCode.DeviceUnavailable, "Turned off"),
            new Event(EventKind.StreamState, Stream: new StreamInfo("s", "pc/a", StreamState.Stalled, 0, 3, null, Audible.ReportedSilent)),
            new Heartbeat(0, 0),
            new ErrorBody(ErrorCode.TooLarge, null, null),
        };
        foreach (var b in msgs)
        {
            string json = ProtocolCodec.Serialize(new Envelope(1, "m-x", 1766050000000, "pc-1", b));
            var r = ProtocolCodec.Parse(json);
            Assert.IsTrue(r.Ok, $"{b.Type}: {r.Error}");
            Assert.AreEqual(json, ProtocolCodec.Serialize(r.Message!));
        }
    }

    [TestMethod]
    public void VersionNegotiation()
    {
        Assert.AreEqual(1, ProtocolCodec.Negotiate([2, 1]));
        Assert.AreEqual(1, ProtocolCodec.Negotiate([1]));
        Assert.IsNull(ProtocolCodec.Negotiate([2, 3]));
        Assert.IsNull(ProtocolCodec.Negotiate([]));
    }

    [TestMethod]
    public void WireNames_AreSnakeCase()
    {
        Assert.AreEqual("tws_earbuds", Wire.Name(DeviceCategory.TwsEarbuds));
        Assert.AreEqual("built_in_speaker", Wire.Name(DeviceCategory.BuiltInSpeaker));
        Assert.AreEqual("confirmed_by_user", Wire.Name(Audible.ConfirmedByUser));
        Assert.AreEqual("media_session_removed", Wire.Name(EventKind.MediaSessionRemoved));
        Assert.AreEqual("unsupported_action", new ParseError(ParseErrorCode.UnsupportedAction, "", "").WireCode);
    }
}
