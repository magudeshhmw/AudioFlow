using System.Text.Json;
using System.Text.Json.Serialization;

namespace AudioFlow.Sync;

public sealed record PairedPhone(
    [property: JsonPropertyName("node_id")] string NodeId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("public_key")] string PublicKeyB64,
    [property: JsonPropertyName("paired_at")] long PairedAtMs)
{
    [JsonIgnore] public byte[] Spki => Convert.FromBase64String(PublicKeyB64);
}

/// <summary>Phones this PC trusts. Removing one is revocation: its next reconnect is refused.</summary>
public sealed class PairedDevices
{
    private readonly string? _path;
    private readonly object _gate = new();
    private List<PairedPhone> _phones = [];

    public PairedDevices(string? path = null)
    {
        _path = path;
        if (path != null && File.Exists(path))
        {
            try { _phones = JsonSerializer.Deserialize<List<PairedPhone>>(File.ReadAllText(path)) ?? []; }
            catch (JsonException) { File.Copy(path, path + ".corrupt", overwrite: true); _phones = []; }
        }
    }

    public IReadOnlyList<PairedPhone> All { get { lock (_gate) return _phones.ToList(); } }

    public PairedPhone? Find(string nodeId) { lock (_gate) return _phones.FirstOrDefault(p => p.NodeId == nodeId); }

    public void AddOrReplace(PairedPhone p)
    {
        lock (_gate) { _phones.RemoveAll(x => x.NodeId == p.NodeId); _phones.Add(p); Save(); }
    }

    public bool Remove(string nodeId)
    {
        lock (_gate) { bool r = _phones.RemoveAll(x => x.NodeId == nodeId) > 0; if (r) Save(); return r; }
    }

    private void Save()
    {
        if (_path == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(_phones, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, _path, overwrite: true);
    }
}
