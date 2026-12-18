using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AudioFlow.Protocol;

public enum ParseErrorCode { TooLarge, NotJson, InvalidEnvelope, UnsupportedVersion, UnknownType, InvalidMessage, UnsupportedAction }

/// <summary>
/// Why a message was refused. <see cref="Path"/> uses PROTOCOL.md §5 syntax. For
/// <see cref="ParseErrorCode.UnsupportedAction"/>, <see cref="CommandId"/> lets the receiver send a rejected ack.
/// </summary>
public sealed record ParseError(ParseErrorCode Code, string Path, string Detail, string? MessageId = null, string? CommandId = null)
{
    public string WireCode => Wire.ToSnake(Code.ToString());
    public override string ToString() => $"{WireCode} at '{Path}': {Detail}";
}

public sealed record ParseResult(Envelope? Message, ParseError? Error)
{
    public bool Ok => Message is not null;
}

public sealed class ProtocolException(string message) : Exception(message);

/// <summary>Parses and writes AudioFlow protocol v1 messages (protocol/PROTOCOL.md).</summary>
public static partial class ProtocolCodec
{
    public const string ProtocolName = "audioflow";
    public const int CurrentVersion = 1;
    public const int MaxMessageBytes = 262_144;
    public const int MaxDevices = 256;
    public static IReadOnlyList<int> SupportedVersions { get; } = [1];

    [GeneratedRegex("^[A-Za-z0-9._:{}/-]{1,160}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string? s) => s is not null && IdPattern().IsMatch(s);

    /// <summary>Highest version both sides support, or null (then send error unsupported_version and close).</summary>
    public static int? Negotiate(IEnumerable<int> theirs)
    {
        var common = theirs.Intersect(SupportedVersions).ToList();
        return common.Count == 0 ? null : common.Max();
    }

    // ───────────────────────────── writing ─────────────────────────────

    /// <summary>Writes the canonical form. Throws <see cref="ProtocolException"/> if the message breaks a rule.</summary>
    public static string Serialize(Envelope e)
    {
        var w = new CanonicalWriter();
        w.BeginObject();
        w.Name("protocol").String(ProtocolName);
        w.Name("v").Number(e.Version);
        w.Name("type").String(Wire.Name(e.Type));
        w.Name("id").String(e.Id);
        w.Name("ts").Number(e.Ts);
        w.Name("from").String(e.From);
        w.Name("body");
        WriteBody(w, e.Body);
        w.EndObject();
        string json = w.ToString();

        // Never send what we would refuse to receive.
        var check = Parse(json);
        if (!check.Ok) throw new ProtocolException($"Refusing to send an invalid message: {check.Error}");
        return json;
    }

    private static void WriteBody(CanonicalWriter w, MessageBody body)
    {
        w.BeginObject();
        switch (body)
        {
            case Hello h:
                w.Name("node_name").String(h.NodeName);
                w.Name("platform").String(Wire.Name(h.Platform));
                w.Name("app_version").String(h.AppVersion);
                w.Name("protocol_versions"); w.BeginArray(); foreach (var v in h.ProtocolVersions) w.Number(v); w.EndArray();
                w.Name("features"); w.BeginArray(); foreach (var f in Wire.Canonical(h.Features)) w.String(Wire.Name(f)); w.EndArray();
                break;
            case Inventory inv:
                w.Name("revision").Number(inv.Revision);
                w.Name("complete").Bool(inv.Complete);
                w.Name("devices"); w.BeginArray(); foreach (var d in inv.Devices) WriteDevice(w, d); w.EndArray();
                w.Name("removed"); w.BeginArray(); foreach (var r in inv.Removed) w.String(r); w.EndArray();
                break;
            case Command c:
                w.Name("command_id").String(c.CommandId);
                w.Name("action").String(Wire.Name(c.Action));
                w.Name("target"); w.BeginObject();
                if (c.Target.DeviceId is not null) w.Name("device_id").String(c.Target.DeviceId);
                if (c.Target.SessionId is not null) w.Name("session_id").String(c.Target.SessionId);
                w.EndObject();
                w.Name("args"); w.BeginObject();
                if (c.Level is not null) w.Name("level").Number(c.Level.Value);
                if (c.Muted is not null) w.Name("muted").Bool(c.Muted.Value);
                if (c.PositionMs is not null) w.Name("position_ms").Number(c.PositionMs.Value);
                if (c.Enabled is not null) w.Name("enabled").Bool(c.Enabled.Value);
                if (c.DisconnectBluetooth is not null) w.Name("disconnect_bluetooth").Bool(c.DisconnectBluetooth.Value);
                w.EndObject();
                break;
            case Ack a:
                w.Name("command_id").String(a.CommandId);
                w.Name("status").String(Wire.Name(a.Status));
                w.Name("reason_code").StringOrNull(a.ReasonCode is { } rc ? Wire.Name(rc) : null);
                w.Name("message").StringOrNull(a.Message);
                w.Name("device"); if (a.Device is null) w.Null(); else WriteDevice(w, a.Device);
                w.Name("session"); if (a.Session is null) w.Null(); else WriteSession(w, a.Session);
                break;
            case Event ev:
                if (ev.Kind == EventKind.Unknown) throw new ProtocolException("An event of kind 'unknown' can't be sent.");
                w.Name("kind").String(Wire.Name(ev.Kind));
                switch (ev.Kind)
                {
                    case EventKind.DeviceChanged: w.Name("device"); if (ev.Device is null) w.Null(); else WriteDevice(w, ev.Device); break;
                    case EventKind.DeviceRemoved: w.Name("device_id").StringOrNull(ev.DeviceId); break;
                    case EventKind.MediaSessionChanged: w.Name("session"); if (ev.Session is null) w.Null(); else WriteSession(w, ev.Session); break;
                    case EventKind.MediaSessionRemoved: w.Name("session_id").StringOrNull(ev.SessionId); break;
                    case EventKind.StreamState: w.Name("stream"); if (ev.Stream is null) w.Null(); else WriteStream(w, ev.Stream); break;
                    case EventKind.AppState: w.Name("app"); if (ev.App is null) w.Null(); else WriteApp(w, ev.App); break;
                }
                break;
            case Heartbeat hb:
                w.Name("seq").Number(hb.Seq);
                w.Name("uptime_ms").Number(hb.UptimeMs);
                break;
            case ErrorBody er:
                w.Name("code").String(Wire.Name(er.Code));
                w.Name("message").StringOrNull(er.Message);
                w.Name("ref_id").StringOrNull(er.RefId);
                break;
            default:
                throw new ProtocolException($"Unknown body type {body.GetType().Name}.");
        }
        w.EndObject();
    }

    private static void WriteApp(CanonicalWriter w, AppGroupState a)
    {
        w.BeginObject();
        w.Name("playing").Bool(a.Playing);
        w.Name("master_volume").Number(a.MasterVolume);
        w.Name("master_muted").Bool(a.MasterMuted);
        w.Name("outputs"); w.BeginArray();
        foreach (var o in a.Outputs)
        {
            w.BeginObject();
            w.Name("device_id").String(o.DeviceId);
            w.Name("name").String(o.Name);
            w.Name("enabled").Bool(o.Enabled);
            w.Name("playing").Bool(o.Playing);
            w.Name("is_main").Bool(o.IsMain);
            w.Name("volume"); if (o.Volume is int v) w.Number(v); else w.Null();
            w.Name("muted").Bool(o.Muted);
            w.EndObject();
        }
        w.EndArray();
        w.EndObject();
    }

    private static void WriteDevice(CanonicalWriter w, DeviceRecord d)
    {
        w.BeginObject();
        w.Name("device_id").String(d.DeviceId);
        w.Name("owner_id").String(d.OwnerId);
        w.Name("platform").String(Wire.Name(d.Platform));
        w.Name("display_name").String(d.DisplayName);
        w.Name("manufacturer").StringOrNull(d.Manufacturer);
        w.Name("model").StringOrNull(d.Model);
        w.Name("device_category").String(Wire.Name(d.Category));
        w.Name("connection_type").String(Wire.Name(d.ConnectionType));
        w.Name("connection_status").String(Wire.Name(d.ConnectionStatus));
        w.Name("battery_level").NumberOrNull(d.BatteryLevel);
        w.Name("volume").NumberOrNull(d.Volume);
        w.Name("muted").BoolOrNull(d.Muted);
        w.Name("capabilities"); w.BeginArray(); foreach (var c in Wire.Canonical(d.Capabilities)) w.String(Wire.Name(c)); w.EndArray();
        w.Name("last_updated").Number(d.LastUpdated);
        w.Name("compatibility_status").String(Wire.Name(d.Compatibility));
        w.Name("compatibility_note").StringOrNull(d.CompatibilityNote);
        w.EndObject();
    }

    private static void WriteSession(CanonicalWriter w, MediaSession s)
    {
        w.BeginObject();
        w.Name("session_id").String(s.SessionId);
        w.Name("app_name").String(s.AppName);
        w.Name("title").String(s.Title);
        w.Name("artist").String(s.Artist);
        w.Name("album").String(s.Album);
        w.Name("state").String(Wire.Name(s.State));
        w.Name("position_ms").NumberOrNull(s.PositionMs);
        w.Name("duration_ms").NumberOrNull(s.DurationMs);
        w.Name("can_play").Bool(s.CanPlay);
        w.Name("can_pause").Bool(s.CanPause);
        w.Name("can_next").Bool(s.CanNext);
        w.Name("can_previous").Bool(s.CanPrevious);
        w.Name("can_seek").Bool(s.CanSeek);
        w.EndObject();
    }

    private static void WriteStream(CanonicalWriter w, StreamInfo s)
    {
        w.BeginObject();
        w.Name("stream_id").String(s.StreamId);
        w.Name("device_id").String(s.DeviceId);
        w.Name("state").String(Wire.Name(s.State));
        w.Name("delivered_frames").Number(s.DeliveredFrames);
        w.Name("underruns").Number(s.Underruns);
        w.Name("latency_ms").NumberOrNull(s.LatencyMs);
        w.Name("audible").String(Wire.Name(s.Audible));
        w.EndObject();
    }

    // ───────────────────────────── reading ─────────────────────────────

    public static ParseResult Parse(string json) => Parse(Encoding.UTF8.GetBytes(json));

    public static ParseResult Parse(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length > MaxMessageBytes)
            return Fail(ParseErrorCode.TooLarge, "", $"{utf8.Length} bytes; the limit is {MaxMessageBytes}.");

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(utf8.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException ex)
        {
            return Fail(ParseErrorCode.NotJson, "", ex.Message);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Fail(ParseErrorCode.NotJson, "", "The message is not a JSON object.");
            var r = new Reader();
            try
            {
                return new ParseResult(r.ReadEnvelope(root), null);
            }
            catch (ParseFailure f)
            {
                return new ParseResult(null, f.Error with { MessageId = r.MessageId, CommandId = f.Error.CommandId ?? r.CommandId });
            }
        }
    }

    private static ParseResult Fail(ParseErrorCode code, string path, string detail) => new(null, new ParseError(code, path, detail));

    private sealed class ParseFailure(ParseError error) : Exception(error.ToString())
    {
        public ParseError Error { get; } = error;
    }

    /// <summary>Walks the document in the order PROTOCOL.md defines, failing at the first broken rule.</summary>
    private sealed class Reader
    {
        public string? MessageId { get; private set; }
        public string? CommandId { get; private set; }
        private ParseErrorCode _bodyCode = ParseErrorCode.InvalidEnvelope;

        private ParseFailure Bad(string path, string detail, ParseErrorCode? code = null) =>
            new(new ParseError(code ?? _bodyCode, path, detail));

        public Envelope ReadEnvelope(JsonElement root)
        {
            // protocol
            if (!root.TryGetProperty("protocol", out var p) || TextOrNull(p, "protocol") != ProtocolName)
                throw Bad("protocol", $"must be \"{ProtocolName}\"");

            // v
            if (!root.TryGetProperty("v", out var vEl) || vEl.ValueKind != JsonValueKind.Number || !vEl.TryGetInt64(out long v) || v < 1)
                throw Bad("v", "must be an integer ≥ 1");
            if (!SupportedVersions.Contains((int)Math.Min(v, int.MaxValue)))
                throw Bad("v", $"version {v} is not supported (supported: {string.Join(", ", SupportedVersions)})", ParseErrorCode.UnsupportedVersion);

            // type
            string? tn = root.TryGetProperty("type", out var tEl) ? TextOrNull(tEl, "type") : null;
            if (tn is null) throw Bad("type", "must be a string");
            if (!Wire.TryParse(tn, out MessageType type))
                throw Bad("type", $"unknown type \"{tn}\"", ParseErrorCode.UnknownType);

            string id = Id(root, "id", "id");
            MessageId = id;
            long ts = Long(root, "ts", "ts", 0, long.MaxValue);
            string from = Id(root, "from", "from");
            var body = Obj(root, "body", "body");

            _bodyCode = ParseErrorCode.InvalidMessage;
            MessageBody b = type switch
            {
                MessageType.Hello => ReadHello(body),
                MessageType.Inventory => ReadInventory(body),
                MessageType.Command => ReadCommand(body),
                MessageType.Ack => ReadAck(body),
                MessageType.Event => ReadEvent(body),
                MessageType.Heartbeat => new Heartbeat(Long(body, "seq", "body.seq", 0, long.MaxValue), Long(body, "uptime_ms", "body.uptime_ms", 0, long.MaxValue)),
                MessageType.Error => ReadError(body),
                _ => throw Bad("type", "unhandled type", ParseErrorCode.UnknownType),
            };
            return new Envelope((int)v, id, ts, from, b);
        }

        private Hello ReadHello(JsonElement b)
        {
            string name = Str(b, "node_name", "body.node_name", 1, 128);
            var platform = EnumOr(b, "platform", "body.platform", Platform.Other);
            string ver = Str(b, "app_version", "body.app_version", 1, 32);
            var arr = Arr(b, "protocol_versions", "body.protocol_versions");
            var versions = new List<int>();
            int i = 0;
            foreach (var e in arr.EnumerateArray())
            {
                string path = $"body.protocol_versions[{i++}]";
                if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt64(out long n) || n < 1 || n > int.MaxValue)
                    throw Bad(path, "must be an integer ≥ 1");
                versions.Add((int)n);
            }
            if (versions.Count == 0) throw Bad("body.protocol_versions", "must not be empty");
            var features = FlagList<Feature>(b, "features", "body.features");
            return new Hello(name, platform, ver, versions, features);
        }

        private Inventory ReadInventory(JsonElement b)
        {
            long rev = Long(b, "revision", "body.revision", 0, long.MaxValue);
            bool complete = Bool(b, "complete", "body.complete");
            var arr = Arr(b, "devices", "body.devices");
            if (arr.GetArrayLength() > MaxDevices) throw Bad("body.devices", $"at most {MaxDevices} devices");
            var devices = new List<DeviceRecord>();
            int i = 0;
            foreach (var e in arr.EnumerateArray()) devices.Add(ReadDevice(e, $"body.devices[{i++}]"));
            var rem = Arr(b, "removed", "body.removed");
            var removed = new List<string>();
            i = 0;
            foreach (var e in rem.EnumerateArray())
            {
                string path = $"body.removed[{i++}]";
                string? rid = TextOrNull(e, path);
                if (!IsValidId(rid)) throw Bad(path, "must be an id string");
                removed.Add(rid!);
            }
            if (complete && removed.Count > 0) throw Bad("body.removed", "must be empty when complete is true");
            return new Inventory(rev, complete, devices, removed);
        }

        private Command ReadCommand(JsonElement b)
        {
            string cid = Id(b, "command_id", "body.command_id");
            CommandId = cid;
            string an = Str(b, "action", "body.action", 1, 64);
            if (!Wire.TryParse(an, out CommandAction action))
                throw new ParseFailure(new ParseError(ParseErrorCode.UnsupportedAction, "body.action", $"unknown action \"{an}\"", CommandId: cid));

            var t = Obj(b, "target", "body.target");
            bool hasDev = Present(t, "device_id"), hasSes = Present(t, "session_id");
            var kind = TargetKind(action);
            CommandTarget target;
            switch (kind)
            {
                case 'd':
                    if (hasSes) throw Bad("body.target.session_id", "not allowed for this action");
                    target = CommandTarget.Device(Id(t, "device_id", "body.target.device_id"));
                    break;
                case 's':
                    if (hasDev) throw Bad("body.target.device_id", "not allowed for this action");
                    target = CommandTarget.Session(Id(t, "session_id", "body.target.session_id"));
                    break;
                default:
                    if (hasDev) throw Bad("body.target.device_id", "not allowed for this action");
                    if (hasSes) throw Bad("body.target.session_id", "not allowed for this action");
                    target = CommandTarget.None;
                    break;
            }

            var a = Obj(b, "args", "body.args");
            return action switch
            {
                CommandAction.SetVolume => new Command(cid, action, target, Level: (int)Long(a, "level", "body.args.level", 0, 100)),
                CommandAction.SetMute => new Command(cid, action, target, Muted: Bool(a, "muted", "body.args.muted")),
                CommandAction.MediaSeek => new Command(cid, action, target, PositionMs: Long(a, "position_ms", "body.args.position_ms", 0, long.MaxValue)),
                CommandAction.SetEnabled => new Command(cid, action, target, Enabled: Bool(a, "enabled", "body.args.enabled")),
                CommandAction.SetMasterVolume => new Command(cid, action, target, Level: (int)Long(a, "level", "body.args.level", 0, 100)),
                CommandAction.SetMasterMute => new Command(cid, action, target, Muted: Bool(a, "muted", "body.args.muted")),
                CommandAction.AppShutdown => new Command(cid, action, target, DisconnectBluetooth: Bool(a, "disconnect_bluetooth", "body.args.disconnect_bluetooth")),
                _ => new Command(cid, action, target),
            };
        }

        private static char TargetKind(CommandAction a) => a switch
        {
            CommandAction.SetVolume or CommandAction.SetMute or CommandAction.Connect or CommandAction.Disconnect or CommandAction.PlayTestTone
                or CommandAction.SetEnabled => 'd',
            CommandAction.RefreshInventory or CommandAction.SetMasterVolume or CommandAction.SetMasterMute
                or CommandAction.PlaybackStart or CommandAction.PlaybackStop or CommandAction.AppShutdown => 'n',
            _ => 's',
        };

        private Ack ReadAck(JsonElement b)
        {
            string cid = Id(b, "command_id", "body.command_id");
            var status = EnumStrict<AckStatus>(b, "status", "body.status");
            ReasonCode? reason = NullableEnumOr(b, "reason_code", "body.reason_code", ReasonCode.Other);
            bool negative = status is AckStatus.Rejected or AckStatus.Failed;
            if (negative && reason is null) throw Bad("body.reason_code", "required when status is rejected or failed");
            if (!negative && reason is not null) throw Bad("body.reason_code", "must be null when status is accepted or completed");
            string? msg = NullableStr(b, "message", "body.message", 0, 512);
            DeviceRecord? dev = IsNullOrAbsent(b, "device") ? null : ReadDevice(Obj(b, "device", "body.device"), "body.device");
            MediaSession? ses = IsNullOrAbsent(b, "session") ? null : ReadSession(Obj(b, "session", "body.session"), "body.session");
            return new Ack(cid, status, reason, msg, dev, ses);
        }

        private AppGroupState ReadApp(JsonElement a)
        {
            var outs = new List<GroupOutput>();
            var arr = Arr(a, "outputs", "body.app.outputs");
            if (arr.GetArrayLength() > 64) throw Bad("body.app.outputs", "at most 64 outputs");
            int i = 0;
            foreach (var o in arr.EnumerateArray())
            {
                string at = $"body.app.outputs[{i++}]";
                if (o.ValueKind != JsonValueKind.Object) throw Bad(at, "must be an object");
                outs.Add(new GroupOutput(Id(o, "device_id", at + ".device_id"), Str(o, "name", at + ".name", 1, 128),
                    Bool(o, "enabled", at + ".enabled"), Bool(o, "playing", at + ".playing"), Bool(o, "is_main", at + ".is_main"),
                    NullableInt(o, "volume", at + ".volume", 0, 100), Bool(o, "muted", at + ".muted")));
            }
            return new AppGroupState(Bool(a, "playing", "body.app.playing"), (int)Long(a, "master_volume", "body.app.master_volume", 0, 100),
                Bool(a, "master_muted", "body.app.master_muted"), outs);
        }

        private Event ReadEvent(JsonElement b)
        {
            string kn = Str(b, "kind", "body.kind", 1, 64);
            if (!Wire.TryParse(kn, out EventKind kind) || kind == EventKind.Unknown) return new Event(EventKind.Unknown);
            return kind switch
            {
                EventKind.DeviceChanged => new Event(kind, Device: ReadDevice(Obj(b, "device", "body.device"), "body.device")),
                EventKind.DeviceRemoved => new Event(kind, DeviceId: Id(b, "device_id", "body.device_id")),
                EventKind.MediaSessionChanged => new Event(kind, Session: ReadSession(Obj(b, "session", "body.session"), "body.session")),
                EventKind.MediaSessionRemoved => new Event(kind, SessionId: Id(b, "session_id", "body.session_id")),
                EventKind.AppState => new Event(kind, App: ReadApp(Obj(b, "app", "body.app"))),
                _ => new Event(kind, Stream: ReadStream(Obj(b, "stream", "body.stream"), "body.stream")),
            };
        }

        private ErrorBody ReadError(JsonElement b) => new(
            EnumOr(b, "code", "body.code", ErrorCode.Other),
            NullableStr(b, "message", "body.message", 0, 512),
            NullableId(b, "ref_id", "body.ref_id"));

        private DeviceRecord ReadDevice(JsonElement d, string at)
        {
            if (d.ValueKind != JsonValueKind.Object) throw Bad(at, "must be an object");
            var rec = new DeviceRecord(
                Id(d, "device_id", at + ".device_id"),
                Id(d, "owner_id", at + ".owner_id"),
                EnumOr(d, "platform", at + ".platform", Platform.Other),
                Str(d, "display_name", at + ".display_name", 1, 128),
                NullableStr(d, "manufacturer", at + ".manufacturer", 0, 128),
                NullableStr(d, "model", at + ".model", 0, 128),
                EnumOr(d, "device_category", at + ".device_category", DeviceCategory.Other),
                EnumOr(d, "connection_type", at + ".connection_type", ConnectionType.Other),
                EnumOr(d, "connection_status", at + ".connection_status", ConnectionStatus.Unknown),
                NullableInt(d, "battery_level", at + ".battery_level", 0, 100),
                NullableInt(d, "volume", at + ".volume", 0, 100),
                NullableBool(d, "muted", at + ".muted"),
                FlagList<Capability>(d, "capabilities", at + ".capabilities"),
                Long(d, "last_updated", at + ".last_updated", 0, long.MaxValue),
                EnumOr(d, "compatibility_status", at + ".compatibility_status", CompatibilityStatus.Unknown),
                NullableStr(d, "compatibility_note", at + ".compatibility_note", 0, 512));
            if (rec.BatteryLevel is not null && !rec.Has(Capability.BatteryStatus)) throw Bad(at + ".battery_level", "requires capability battery_status");
            if (rec.Volume is not null && !rec.Has(Capability.VolumeControl)) throw Bad(at + ".volume", "requires capability volume_control");
            if (rec.Muted is not null && !rec.Has(Capability.MuteControl)) throw Bad(at + ".muted", "requires capability mute_control");
            return rec;
        }

        private MediaSession ReadSession(JsonElement s, string at) => new(
            Id(s, "session_id", at + ".session_id"),
            Str(s, "app_name", at + ".app_name", 1, 128),
            Str(s, "title", at + ".title", 0, 512),
            Str(s, "artist", at + ".artist", 0, 512),
            Str(s, "album", at + ".album", 0, 512),
            EnumOr(s, "state", at + ".state", MediaState.Unknown),
            NullableLong(s, "position_ms", at + ".position_ms"),
            NullableLong(s, "duration_ms", at + ".duration_ms"),
            Bool(s, "can_play", at + ".can_play"),
            Bool(s, "can_pause", at + ".can_pause"),
            Bool(s, "can_next", at + ".can_next"),
            Bool(s, "can_previous", at + ".can_previous"),
            Bool(s, "can_seek", at + ".can_seek"));

        private StreamInfo ReadStream(JsonElement s, string at) => new(
            Id(s, "stream_id", at + ".stream_id"),
            Id(s, "device_id", at + ".device_id"),
            EnumOr(s, "state", at + ".state", StreamState.Unknown),
            Long(s, "delivered_frames", at + ".delivered_frames", 0, long.MaxValue),
            Long(s, "underruns", at + ".underruns", 0, long.MaxValue),
            NullableLong(s, "latency_ms", at + ".latency_ms"),
            EnumOr(s, "audible", at + ".audible", Audible.Unverified));

        // ── field helpers ──

        private static bool Present(JsonElement o, string name) => o.TryGetProperty(name, out _);
        private static bool IsNullOrAbsent(JsonElement o, string name) =>
            !o.TryGetProperty(name, out var e) || e.ValueKind == JsonValueKind.Null;

        /// <summary>
        /// A JSON string's value, or null when the element is not a string. Text that is not valid Unicode
        /// (for example an unpaired surrogate escape) is refused here instead of crashing the receiver.
        /// </summary>
        private string? TextOrNull(JsonElement e, string path)
        {
            if (e.ValueKind != JsonValueKind.String) return null;
            try { return e.GetString(); }
            catch (InvalidOperationException) { throw Bad(path, "is not valid Unicode text"); }
        }

        private JsonElement Get(JsonElement o, string name, string path)
        {
            if (!o.TryGetProperty(name, out var e)) throw Bad(path, "is missing");
            return e;
        }

        private JsonElement Obj(JsonElement o, string name, string path)
        {
            var e = Get(o, name, path);
            if (e.ValueKind != JsonValueKind.Object) throw Bad(path, "must be an object");
            return e;
        }

        private JsonElement Arr(JsonElement o, string name, string path)
        {
            var e = Get(o, name, path);
            if (e.ValueKind != JsonValueKind.Array) throw Bad(path, "must be an array");
            return e;
        }

        private string Str(JsonElement o, string name, string path, int min, int max)
        {
            string s = TextOrNull(Get(o, name, path), path) ?? throw Bad(path, "must be a string");
            if (s.Length < min || s.Length > max) throw Bad(path, $"length must be {min}–{max}");
            return s;
        }

        private string? NullableStr(JsonElement o, string name, string path, int min, int max) =>
            IsNullOrAbsent(o, name) ? null : Str(o, name, path, min, max);

        private string Id(JsonElement o, string name, string path)
        {
            string? s = TextOrNull(Get(o, name, path), path);
            if (!IsValidId(s)) throw Bad(path, "must be an id string (1–160 of A–Z a–z 0–9 . _ : { } / -)");
            return s!;
        }

        private string? NullableId(JsonElement o, string name, string path) =>
            IsNullOrAbsent(o, name) ? null : Id(o, name, path);

        private long Long(JsonElement o, string name, string path, long min, long max)
        {
            var e = Get(o, name, path);
            if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt64(out long n)) throw Bad(path, "must be an integer");
            if (n < min || n > max) throw Bad(path, max == long.MaxValue ? $"must be ≥ {min}" : $"must be {min}–{max}");
            return n;
        }

        private int? NullableInt(JsonElement o, string name, string path, int min, int max) =>
            IsNullOrAbsent(o, name) ? null : (int)Long(o, name, path, min, max);

        private long? NullableLong(JsonElement o, string name, string path) =>
            IsNullOrAbsent(o, name) ? null : Long(o, name, path, 0, long.MaxValue);

        private bool Bool(JsonElement o, string name, string path)
        {
            var e = Get(o, name, path);
            return e.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw Bad(path, "must be true or false"),
            };
        }

        private bool? NullableBool(JsonElement o, string name, string path) =>
            IsNullOrAbsent(o, name) ? null : Bool(o, name, path);

        private T EnumOr<T>(JsonElement o, string name, string path, T fallback) where T : struct, Enum
        {
            string s = Str(o, name, path, 1, 64);
            return Wire.TryParse(s, out T v) ? v : fallback;
        }

        private T? NullableEnumOr<T>(JsonElement o, string name, string path, T fallback) where T : struct, Enum =>
            IsNullOrAbsent(o, name) ? null : EnumOr(o, name, path, fallback);

        private T EnumStrict<T>(JsonElement o, string name, string path) where T : struct, Enum
        {
            string s = Str(o, name, path, 1, 64);
            if (!Wire.TryParse(s, out T v)) throw Bad(path, $"unknown value \"{s}\"");
            return v;
        }

        private IReadOnlyList<T> FlagList<T>(JsonElement o, string name, string path) where T : struct, Enum
        {
            var arr = Arr(o, name, path);
            var list = new List<T>();
            int i = 0;
            foreach (var e in arr.EnumerateArray())
            {
                string s = TextOrNull(e, $"{path}[{i}]") ?? throw Bad($"{path}[{i}]", "must be a string");
                if (Wire.TryParse(s, out T v)) list.Add(v);
                i++;
            }
            return Wire.Canonical(list);
        }
    }
}
