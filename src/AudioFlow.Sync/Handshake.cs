using System.Text.Json;
using System.Text.Json.Nodes;

namespace AudioFlow.Sync;

/// <summary>Builds and reads the af_pair handshake messages (protocol/PAIRING.md).</summary>
public static class Handshake
{
    public static string Msg(string step, params (string Key, string Value)[] fields)
    {
        var o = new JsonObject { ["af_pair"] = 1, ["step"] = step };
        foreach (var (k, v) in fields) o[k] = v;
        return o.ToJsonString();
    }

    /// <summary>Parsed handshake message, or null if it isn't one.</summary>
    public static JsonObject? Read(string? text)
    {
        if (text == null) return null;
        try
        {
            if (JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = 8 }) is not JsonObject o) return null;
            if (o["af_pair"] is not JsonValue v || !v.TryGetValue<int>(out int ver) || ver != 1) return null;
            return o["step"] is JsonValue s && s.TryGetValue<string>(out _) ? o : null;
        }
        catch (JsonException) { return null; }
    }

    public static string? Step(this JsonObject o) => o["step"] is JsonValue s && s.TryGetValue<string>(out var r) ? r : null;

    public static string? Str(this JsonObject o, string key, int max = 512) =>
        o[key] is JsonValue s && s.TryGetValue<string>(out var r) && r.Length <= max ? r : null;
}
