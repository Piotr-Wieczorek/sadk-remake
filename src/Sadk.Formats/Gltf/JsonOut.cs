using System.Globalization;
using System.Text;

namespace Sadk.Formats.Gltf;

/// <summary>
/// A minimal JSON writer with deterministic output: no whitespace, properties in the order written, strings as UTF-8
/// with only the escapes JSON requires, numbers culture-invariant. A float is written as the shortest text of its
/// exact double value ("0.10000000149011612"), which reads back as the same float and equals the binary data's value
/// when a reader compares in double precision (the Khronos validator checks accessor min/max that way).
/// </summary>
sealed class JsonOut
{
    readonly StringBuilder sb = new();
    readonly Stack<int> items = new();
    bool afterName;

    public override string ToString() => sb.ToString();

    void Item()
    {
        if (afterName) { afterName = false; return; }
        if (items.Count > 0)
        {
            int n = items.Pop();
            if (n > 0) sb.Append(',');
            items.Push(n + 1);
        }
    }

    public JsonOut BeginObject() { Item(); sb.Append('{'); items.Push(0); return this; }
    public JsonOut EndObject() { items.Pop(); sb.Append('}'); return this; }
    public JsonOut BeginArray() { Item(); sb.Append('['); items.Push(0); return this; }
    public JsonOut EndArray() { items.Pop(); sb.Append(']'); return this; }

    public JsonOut Name(string name)
    {
        Item();
        Str(name);
        sb.Append(':');
        afterName = true;
        return this;
    }

    public JsonOut Value(string s) { Item(); Str(s); return this; }
    public JsonOut Value(int v) { Item(); sb.Append(v.ToString(CultureInfo.InvariantCulture)); return this; }
    public JsonOut Value(long v) { Item(); sb.Append(v.ToString(CultureInfo.InvariantCulture)); return this; }
    public JsonOut Value(bool v) { Item(); sb.Append(v ? "true" : "false"); return this; }

    public JsonOut Value(float v)
    {
        if (!float.IsFinite(v)) throw new InvalidDataException($"JSON cannot hold the number {v}");
        Item();
        sb.Append(((double)v).ToString("R", CultureInfo.InvariantCulture));
        return this;
    }

    public JsonOut Prop(string name, string v) => Name(name).Value(v);
    public JsonOut Prop(string name, int v) => Name(name).Value(v);
    public JsonOut Prop(string name, long v) => Name(name).Value(v);
    public JsonOut Prop(string name, float v) => Name(name).Value(v);
    public JsonOut Prop(string name, bool v) => Name(name).Value(v);

    public JsonOut Prop(string name, IEnumerable<int> values)
    {
        Name(name).BeginArray();
        foreach (var v in values) Value(v);
        return EndArray();
    }

    public JsonOut Prop(string name, IEnumerable<float> values)
    {
        Name(name).BeginArray();
        foreach (var v in values) Value(v);
        return EndArray();
    }

    public JsonOut Prop(string name, IEnumerable<string> values)
    {
        Name(name).BeginArray();
        foreach (var v in values) Value(v);
        return EndArray();
    }

    void Str(string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }
}
