using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Data;

/// <summary>
/// The guide to the fields of the XML definitions: every definition type by kind with every member a mod can state
/// (<see cref="XmlDefinitions"/>), what it takes, its default and its meaning (the code's own description, from the assemblies'
/// documentation files). Made from the types alone, so it holds nothing of the game's data: <c>src/Sdk/definitions.md</c> is the
/// guide to the engine's and core.game's types (kept by <c>DefinitionReferenceTests</c>), and
/// <see cref="ModdingReference"/> writes one with the loaded mods' types.
/// </summary>
public sealed partial class DefinitionGuide
{
    readonly Registry.Registry registry;
    readonly DefWalker walker;
    readonly List<Type> types;
    readonly Dictionary<string, XElement> docs = new();
    readonly HashSet<Type> written = new();
    readonly List<Type> shared = new();

    /// <summary>
    /// A guide to the kinds of a registry and the definition types in <paramref name="assemblies"/>; the descriptions come from
    /// the <c>.xml</c> file beside each assembly and are left out where there is none.
    /// </summary>
    public DefinitionGuide(Registry.Registry registry, IEnumerable<Assembly> assemblies)
    {
        this.registry = registry;
        walker = registry.Walker;
        var all = assemblies.Distinct().ToList();
        types = all.SelectMany(a => a.GetTypes())
            .Where(t => t is { IsAbstract: false, IsPublic: true } && t.GetConstructor(Type.EmptyTypes) is not null
                && (typeof(Def).IsAssignableFrom(t) || typeof(AttachedSection).IsAssignableFrom(t)))
            .OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.FullName, StringComparer.Ordinal).ToList();
        foreach (var a in all) ReadDocs(a);
    }

    void ReadDocs(Assembly a)
    {
        if (AssemblyFiles.Of(a) is not { } at || Path.ChangeExtension(at, ".xml") is var file && !File.Exists(file)) return;
        try
        {
            foreach (var m in XDocument.Load(file).Descendants("member"))
                if ((string?)m.Attribute("name") is { } name && m.Element("summary") is { } summary) docs[name] = summary;
        }
        catch (Exception e) when (e is IOException or XmlException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The guide as Markdown.
    /// </summary>
    public string Write(string introduction)
    {
        var text = new StringBuilder(introduction.TrimEnd()).Append("\n\n## Kinds\n\n| Kind | An entry is | Fields |\n|---|---|---|\n");
        var kinds = registry.Kinds.Select(k => (Kind: k, Types: TypesOf(k))).ToList();
        foreach (var (kind, of) in kinds)
            text.Append($"| `{kind.Name}` | `<{Element(kind)} key=\"…\">`, `<Update kind=\"{kind.Name}\" key=\"…\">` | {string.Join(", ", of.Select(Link))} |\n");
        foreach (var (kind, of) in kinds)
            foreach (var type in of) Describe(text, type, $"`{kind.Name}`: {type.Name}");
        var attached = types.Where(t => typeof(AttachedSection).IsAssignableFrom(t)).ToList();
        if (attached.Count > 0)
            text.Append("\n## Attached sections\n\nItems of any definition's `Attached` list, each with its class in `type`: ")
                .Append("`<Attached><Add type=\"").Append(attached[0].Name).Append("\" …/></Attached>`.\n");
        foreach (var type in attached) Describe(text, type, type.Name);
        // the types several definitions share, described once; describing one may bring another
        if (shared.Count > 0) text.Append("\n## Parts\n\nWhat the fields above are made of.\n");
        for (int i = 0; i < shared.Count; i++) Describe(text, shared[i], shared[i].Name);
        return text.ToString();
    }

    static string Element(RegistryKind k) => char.ToUpperInvariant(k.Name[0]) + k.Name[1..];

    static string Link(Type t) => $"[{t.Name}](#{Anchor(t)})";

    static string Anchor(Type t) => t.Name.ToLowerInvariant();

    // the definition types of a kind: each type belongs to the kinds with the nearest definition type above it
    List<Type> TypesOf(RegistryKind kind)
    {
        Type? Nearest(Type t)
        {
            for (var b = t; b is not null; b = b.BaseType)
                if (registry.Kinds.Any(k => k.DefinitionType == b)) return b;
            return null;
        }
        return types.Where(t => typeof(Def).IsAssignableFrom(t) && Nearest(t) == kind.DefinitionType).ToList();
    }

    void Describe(StringBuilder text, Type type, string title)
    {
        if (!written.Add(type)) return;
        text.Append($"\n<a id=\"{Anchor(type)}\"></a>\n### {title}\n\n");
        if (Doc($"T:{Name(type)}") is { Length: > 0 } about) text.Append(about).Append("\n\n");
        if (type.IsEnum)
        {
            var values = type.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(f => (f.Name, Number: Convert.ToInt64(f.GetRawConstantValue(), CultureInfo.InvariantCulture), Meaning: Doc($"F:{Name(type)}.{f.Name}"))).ToList();
            if (values.TrueForAll(v => v.Meaning.Length == 0))
            {
                text.Append("Values: ").AppendJoin(", ", values.Select(v => $"`{v.Name}` ({v.Number})")).Append(".\n");
                return;
            }
            text.Append("| Value | Number | Meaning |\n|---|---|---|\n");
            foreach (var v in values) text.Append($"| `{v.Name}` | {v.Number} | {Cell(v.Meaning)} |\n");
            return;
        }
        text.Append("| Field | Takes | Default | Meaning |\n|---|---|---|---|\n");
        var example = type.GetConstructor(Type.EmptyTypes) is not null && !type.IsAbstract ? Activator.CreateInstance(type) : null;
        if (typeof(Freezable).IsAssignableFrom(type))
            foreach (var m in DefinitionWriter.Stated(walker, type))
                Row(text, m.Name, m.Property.PropertyType, example is null ? null : Default(m.Property.PropertyType, m.Property.GetValue(example)), DocOf(m.Property));
        else
            foreach (var m in XmlDefinitions.RecordMembers(type))
                Row(text, m.Property?.Name ?? m.Name, m.Type, m.Parameter is { HasDefaultValue: true } p ? Default(m.Type, p.DefaultValue) : "",
                    m.Property is { } property && DocOf(property) is { Length: > 0 } own ? own : Param(type, m.Name));
    }

    static void Row(StringBuilder text, string name, string takes, string? value, string meaning) =>
        text.Append($"| `{name}` | {takes} | {value} | {Cell(meaning)} |\n");

    void Row(StringBuilder text, string name, Type type, string? value, string meaning) => Row(text, name, Takes(type), value, meaning);

    static string Cell(string s) => s.Replace("|", "\\|");

    // ---- what a field takes ----

    string Takes(Type type)
    {
        var nullable = Nullable.GetUnderlyingType(type);
        var t = nullable ?? type;
        var or = nullable is null ? "" : ", or empty";
        if (t == typeof(string)) return "text";
        if (t == typeof(bool)) return "`true` or `false`" + or;
        if (t == typeof(Ref)) return "an entry as `kind:key`, or empty";
        if (typeof(Ref).IsAssignableFrom(t)) return $"key of {Article(KindNames(t.GetGenericArguments()[0]))}, or empty";
        if (t.IsEnum) return Shared(t) + or;
        if (t == typeof(float) || t == typeof(double) || t == typeof(decimal)) return "number" + or;
        if (t.IsPrimitive) return "whole number" + or;
        if (t == typeof(SlotUse)) return "a use of code by name: `use=\"…\"` with its parameters";
        if (t == typeof(UseList)) return "list of uses, each named by its element";
        if (typeof(IDefCollection).IsAssignableFrom(t) && Activator.CreateInstance(t) is IDefCollection list) return $"list of: {Takes(list.ItemType)}";
        if (typeof(IDefMap).IsAssignableFrom(t) && Activator.CreateInstance(t) is IDefMap map) return $"per {KindNames(map.KeyType)} (`key=\"…\"`): {Takes(map.ValueType)}";
        return Shared(t);
    }

    string Shared(Type t)
    {
        if (!t.IsAbstract && !shared.Contains(t)) shared.Add(t);
        return t.IsAbstract ? t == typeof(AttachedSection) ? "[attached section](#attached-sections)" : $"`{t.Name}`" : Link(t);
    }

    static string Article(string noun) => $"{("aeiou".Contains(char.ToLowerInvariant(noun[0])) ? "an" : "a")} {noun}";

    string KindNames(Type definition) =>
        registry.KindsOf(definition).Select(k => k.Name).ToList() is { Count: > 0 } names ? string.Join(" or ", names) : definition.Name;

    static string? Default(Type type, object? value) => value switch
    {
        null => "",
        "" => "",
        string s => $"`{s}`",
        bool b => b ? "`true`" : "`false`",
        Ref r => r.Key ?? "",
        float or double or decimal => $"`{Convert.ToString(value, CultureInfo.InvariantCulture)}`",
        _ when type.IsEnum || type.IsPrimitive || Nullable.GetUnderlyingType(type) is not null => $"`{Convert.ToString(value, CultureInfo.InvariantCulture)}`",
        IEnumerable list when !list.GetEnumerator().MoveNext() => "",
        _ => "",
    };

    // ---- descriptions ----

    static string Name(Type t) => (t.IsGenericType ? t.GetGenericTypeDefinition() : t).FullName!.Replace('+', '.');

    string DocOf(PropertyInfo p) => Doc($"P:{Name(p.DeclaringType!)}.{p.Name}");

    // a record's parameter is described with the record
    string Param(Type record, string name) =>
        docs.TryGetValue($"T:{Name(record)}", out var summary) && summary.Parent?.Elements("param").FirstOrDefault(p => (string?)p.Attribute("name") == name) is { } param
            ? Flat(param) : "";

    string Doc(string id) => docs.TryGetValue(id, out var summary) ? Flat(summary) : "";

    /// <summary>
    /// A description as one line of Markdown: code as code, a reference as the name it names, lists and paragraphs run on.
    /// </summary>
    static string Flat(XElement e)
    {
        var text = new StringBuilder();
        Walk(e);
        return Spaces().Replace(text.ToString(), " ").Trim();

        void Walk(XElement at)
        {
            foreach (var n in at.Nodes())
                switch (n)
                {
                    case XText t:
                        text.Append(t.Value.Replace("<", "&lt;"));
                        break;
                    case XElement { Name.LocalName: "c" or "code" } c:
                        text.Append('`').Append(Spaces().Replace(c.Value, " ").Trim()).Append('`');
                        break;
                    case XElement { Name.LocalName: "see" or "seealso" or "paramref" or "typeparamref" } see:
                        text.Append('`').Append(Target(see)).Append('`');
                        break;
                    case XElement child:
                        text.Append(' ');
                        Walk(child);
                        text.Append(' ');
                        break;
                }
        }

        static string Target(XElement see)
        {
            var to = (string?)see.Attribute("cref") ?? (string?)see.Attribute("langword") ?? (string?)see.Attribute("name") ?? see.Value;
            int args = to.IndexOf('(');
            if (args >= 0) to = to[..args];
            bool member = to.StartsWith("P:", StringComparison.Ordinal) || to.StartsWith("M:", StringComparison.Ordinal) || to.StartsWith("F:", StringComparison.Ordinal);
            var parts = to[(to.IndexOf(':') + 1)..].Split('.');
            // a member with its type (BuildingDef.Size), a type by its name
            return string.Join('.', parts.TakeLast(member ? 2 : 1)).Split('`')[0];
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
