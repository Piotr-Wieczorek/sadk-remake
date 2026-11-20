using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;
using Core.Game.Rendering.Selection;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace SadkMcp;

/// <summary>
/// The JSON schema of a tool's arguments, built in code.
/// </summary>
public static class Schema
{
    public static JsonObject Object(params (string Name, JsonObject Type, bool Required)[] properties)
    {
        var props = new JsonObject();
        var required = new JsonArray();
        foreach (var (name, type, req) in properties)
        {
            props[name] = type;
            if (req) required.Add((JsonNode)name);
        }
        var o = new JsonObject { ["type"] = "object", ["properties"] = props };
        if (required.Count > 0) o["required"] = required;
        return o;
    }

    public static JsonObject Int(string description, int? min = null, int? max = null)
    {
        var o = new JsonObject { ["type"] = "integer", ["description"] = description };
        if (min is { } a) o["minimum"] = a;
        if (max is { } b) o["maximum"] = b;
        return o;
    }

    public static JsonObject Number(string description, double? min = null, double? max = null)
    {
        var o = new JsonObject { ["type"] = "number", ["description"] = description };
        if (min is { } a) o["minimum"] = a;
        if (max is { } b) o["maximum"] = b;
        return o;
    }

    public static JsonObject Bool(string description) => new() { ["type"] = "boolean", ["description"] = description };

    public static JsonObject String(string description, params string[] choices)
    {
        var o = new JsonObject { ["type"] = "string", ["description"] = description };
        if (choices.Length > 0) o["enum"] = new JsonArray(choices.Select(c => (JsonNode?)c).ToArray());
        return o;
    }

    public static JsonObject Array(JsonObject items, string description) =>
        new() { ["type"] = "array", ["items"] = items, ["description"] = description };
}

/// <summary>
/// Reading a tool's arguments; a missing or wrong one is a <see cref="ToolException"/> the agent reads.
/// </summary>
public static class Args
{
    public static int Int(this JsonObject a, string name) =>
        a.OptInt(name) ?? throw new ToolException($"the argument {name} is missing");

    public static int? OptInt(this JsonObject a, string name)
    {
        if (a[name] is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var d) && d == Math.Floor(d)) return (int)d;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s, out i)) return i;
        throw new ToolException($"the argument {name} is not a whole number");
    }

    public static double? OptNumber(this JsonObject a, string name)
    {
        if (a[name] is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<string>(out var s) && double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out d)) return d;
        throw new ToolException($"the argument {name} is not a number");
    }

    public static bool OptBool(this JsonObject a, string name, bool fallback = false) =>
        a[name] is JsonValue v ? v.TryGetValue<bool>(out var b) ? b : throw new ToolException($"the argument {name} is not true or false") : fallback;

    public static string? OptString(this JsonObject a, string name) =>
        a[name] is JsonValue v ? v.TryGetValue<string>(out var s) ? s : v.ToJsonString() : null;

    public static string String(this JsonObject a, string name) =>
        a.OptString(name) is { Length: > 0 } s ? s : throw new ToolException($"the argument {name} is missing");
}

/// <summary>
/// The game's model records as JSON, field by field as the game screen's models hold them: a registry entry becomes its key,
/// a definition its name, a cell <c>[x, y]</c>, an entity id its number, a text key (<c>!KEY</c>) its text in the game's
/// language; Godot values (colours, pictures) are left out, as are delegates and the fields of an object that are off or empty
/// (false, an empty text or list). Depth-limited.
/// </summary>
public static class ModelJson
{
    public static JsonNode? Of(object? value, int depth = 6)
    {
        switch (value)
        {
            case null: return null;
            case string s: return s.StartsWith('!') ? Locale.Fetch(s) : s;
            case bool b: return b;
            case int i: return i;
            case long l: return l;
            case uint u: return u;
            case ulong ul: return ul;
            case float f: return float.IsFinite(f) ? Math.Round(f, 4) : null;
            case double d: return double.IsFinite(d) ? Math.Round(d, 4) : null;
            case Enum e: return e.ToString();
            case RegistryEntry r: return r.Key;
            case Def def: return Name(def);
            case MapPos p: return p == MapPos.None ? null : new JsonArray(p.X, p.Y);
            case EntityId id: return id.IsValid ? id.Value : null;
            case Delegate: return null;
        }
        if (depth <= 0) return value.ToString();
        var type = value.GetType();
        if (type.Namespace?.StartsWith("Godot", StringComparison.Ordinal) == true) return null;
        if (value is IDictionary dict)
        {
            var o = new JsonObject();
            foreach (DictionaryEntry e in dict)
                if (Of(e.Key, 1)?.ToString() is { } key) o[key] = Of(e.Value, depth - 1);
            return o;
        }
        if (value is IEnumerable list)
        {
            var a = new JsonArray();
            foreach (var item in list) a.Add(Of(item, depth - 1));
            return a;
        }
        if (type.IsGenericType && type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal))
            return new JsonArray(type.GetFields().Select(f => Of(f.GetValue(value), depth - 1)).ToArray());
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            return new JsonArray(Of(type.GetProperty("Key")!.GetValue(value), depth - 1), Of(type.GetProperty("Value")!.GetValue(value), depth - 1));
        var obj = new JsonObject();
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.GetIndexParameters().Length > 0 || p.Name == "EqualityContract") continue;
            // a shown info box's content is its own properties; what it is wired to (its box type, view, selection, extensions) is not
            if (value is InfoBoxPart && p.Name is "Box" or "View" or "Selection" or "Extensions") continue;
            object? v;
            try { v = p.GetValue(value); }
            catch (TargetInvocationException) { continue; }
            if (v is null || v is Delegate) continue;
            if (v.GetType().Namespace?.StartsWith("Godot", StringComparison.Ordinal) == true) continue;
            // a field that says nothing (off, empty) is left out to keep the answer short; numbers stay, 0 included
            if (v is false || v is string { Length: 0 } || v is ICollection { Count: 0 }) continue;
            obj[Camel(p.Name)] = Of(v, depth - 1);
        }
        return obj;
    }

    /// <summary>
    /// A definition's name (the <c>Name</c> its data gives it), else its type's name.
    /// </summary>
    public static string Name(Def def) =>
        def.GetType().GetProperty("Name")?.GetValue(def) as string ?? def.GetType().Name;

    static string Camel(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    /// <summary>
    /// A text key's text in the game's language (map texts included); the text itself when it is no key.
    /// </summary>
    public static string Text(string key) => key.StartsWith('!') ? Locale.FetchMap(key) : key;
}
