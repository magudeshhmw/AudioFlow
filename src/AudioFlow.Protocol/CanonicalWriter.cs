using System.Globalization;
using System.Text;

namespace AudioFlow.Protocol;

/// <summary>
/// Minimal JSON writer producing the canonical form of PROTOCOL.md §1: compact, fields in the order they
/// are written, only the mandatory string escapes. The Kotlin writer follows the same rules byte for byte.
/// </summary>
internal sealed class CanonicalWriter
{
    private readonly StringBuilder _sb = new(512);
    private bool _needComma;

    public void BeginObject() { Separator(); _sb.Append('{'); _needComma = false; }
    public void EndObject() { _sb.Append('}'); _needComma = true; }
    public void BeginArray() { Separator(); _sb.Append('['); _needComma = false; }
    public void EndArray() { _sb.Append(']'); _needComma = true; }

    public CanonicalWriter Name(string name)
    {
        Separator();
        WriteString(name);
        _sb.Append(':');
        _needComma = false;
        return this;
    }

    public void String(string value) { Separator(); WriteString(value); _needComma = true; }
    public void Number(long value) { Separator(); _sb.Append(value.ToString(CultureInfo.InvariantCulture)); _needComma = true; }
    public void Bool(bool value) { Separator(); _sb.Append(value ? "true" : "false"); _needComma = true; }
    public void Null() { Separator(); _sb.Append("null"); _needComma = true; }

    public void StringOrNull(string? v) { if (v is null) Null(); else String(v); }
    public void NumberOrNull(long? v) { if (v is null) Null(); else Number(v.Value); }
    public void BoolOrNull(bool? v) { if (v is null) Null(); else Bool(v.Value); }

    public override string ToString() => _sb.ToString();

    private void Separator()
    {
        if (_needComma) _sb.Append(',');
        _needComma = false;
    }

    private void WriteString(string s)
    {
        _sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': _sb.Append("\\\""); break;
                case '\\': _sb.Append("\\\\"); break;
                case '\b': _sb.Append("\\b"); break;
                case '\f': _sb.Append("\\f"); break;
                case '\n': _sb.Append("\\n"); break;
                case '\r': _sb.Append("\\r"); break;
                case '\t': _sb.Append("\\t"); break;
                default:
                    if (c < 0x20) _sb.Append("\\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                    else _sb.Append(c);
                    break;
            }
        }
        _sb.Append('"');
    }
}
