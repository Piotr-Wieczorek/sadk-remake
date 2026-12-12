using System.Collections;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Data;

/// <summary>
/// Writes registry entries as the XML <see cref="XmlDefinitions"/> reads: every member with its value, defaults too, so the
/// text shows all a mod can change on an entry and can be copied into a mod's <c>defs/*.xml</c>:
/// <c>&lt;Update kind="building" key="bakery"&gt;</c> with the whole entry. Reading it onto an entry with nothing but its type's
/// defaults gives the same entry, to the registry checksum (<c>DefinitionReferenceTests</c>). A value XML cannot state (a text that
/// is not set, a reference to an original id no entry has) is named in a comment.
/// </summary>
public sealed class DefinitionWriter(Registry.Registry registry)
{
    /// <summary>
    /// The column a line of attributes is broken at.
    /// </summary>
    const int Width = 140;

    readonly DefWalker walker = registry.Walker;

    /// <summary>
    /// A whole <c>&lt;Defs&gt;</c> file with the entries of a kind, under a comment.
    /// </summary>
    public string File(RegistryKind kind, string comment)
    {
        var text = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n");
        text.Append("<!-- ").Append(comment.Replace("--", "- -")).Append(" -->\n<Defs>\n");
        foreach (var e in kind.Entries) Append(text, Entry(e), 1);
        return text.Append("</Defs>\n").ToString();
    }

    /// <summary>
    /// One entry as an update of it.
    /// </summary>
    public XElement Entry(RegistryEntry entry)
    {
        var el = new XElement("Update", new XAttribute("kind", entry.Kind.Name), new XAttribute("key", entry.Key));
        var type = entry.Definition.GetType();
        if (type != entry.Kind.DefinitionType) el.Add(new XComment($" a {type.Name} "));
        Members(el, entry.Definition);
        return el;
    }

    /// <summary>
    /// The members a mod can state on an object of a type, in the order they are declared, a base type's after the type's own.
    /// </summary>
    internal static IEnumerable<DefWalker.Member> Stated(DefWalker walker, Type type) =>
        walker.MembersOf(type).Where(m => m.Settable || IsFilled(m.Property.PropertyType))
            .OrderBy(m => Depth(type, m.Property.DeclaringType!)).ThenBy(m => m.Property.MetadataToken);

    static int Depth(Type type, Type declaring)
    {
        int depth = 0;
        for (var t = type; t is not null && t != declaring; t = t.BaseType) depth++;
        return depth;
    }

    /// <summary>
    /// A section, a list or a map: the reader fills the instance the member holds, so it needs no setter.
    /// </summary>
    internal static bool IsFilled(Type type) =>
        typeof(Freezable).IsAssignableFrom(type) || typeof(IDefCollection).IsAssignableFrom(type) || typeof(IDefMap).IsAssignableFrom(type);

    void Members(XElement el, object target)
    {
        foreach (var m in Stated(walker, target.GetType()))
            Value(el, m.Name, m.Property.PropertyType, m.Property.GetValue(target));
    }

    // a member of a section or a record: an attribute for a scalar, else a child element
    void Value(XElement el, string name, Type type, object? value)
    {
        if (XmlDefinitions.IsLeafType(type))
        {
            if (Leaf(value, type) is { } text) el.SetAttributeValue(name, text);
            else el.Add(new XComment($" {name}: {(value is Ref r ? $"the original's id {(uint)(r.OriginalId ?? 0):x8}, which no entry has" : "not set")} "));
            return;
        }
        if (value is null or SlotUse { Use.Length: 0 }) el.Add(new XComment($" {name}: not set "));
        else el.Add(Element(name, type, value));
    }

    XElement Element(string name, Type declared, object? value)
    {
        var el = new XElement(name);
        if (XmlDefinitions.IsLeafType(declared))
        {
            el.Value = Leaf(value, declared) ?? "";
            return el;
        }
        if (value is null) return el;
        if (value.GetType() != declared && !declared.IsValueType) el.SetAttributeValue("type", value.GetType().Name);
        switch (value)
        {
            case SlotUse use:
                el.SetAttributeValue("use", use.Use);
                Use(el, use);
                break;
            case IDefCollection list:
                foreach (var item in list)
                    el.Add(list is UseList && item is SlotUse { Use.Length: > 0 } u ? Use(new XElement(u.Use), u) : Element("Item", list.ItemType, item));
                break;
            case IDefMap map:
                foreach (var (key, item) in map.Items)
                {
                    var entry = Element("Item", map.ValueType, item);
                    entry.ReplaceAttributes(new[] { new XAttribute("key", Key(key)) }.Concat(entry.Attributes()).ToArray());
                    el.Add(entry);
                }
                break;
            case Freezable:
                Members(el, value);
                break;
            default:
                foreach (var m in XmlDefinitions.RecordMembers(value.GetType()))
                    if (m.Property is { } property) Value(el, property.Name, m.Type, property.GetValue(value));
                break;
        }
        return el;
    }

    static XElement Use(XElement el, SlotUse use)
    {
        foreach (var p in use.Parameters) el.SetAttributeValue(p.Name, p.Value);
        foreach (var child in use.Children) el.Add(Use(new XElement(child.Use), child));
        return el;
    }

    static string Key(Ref r) => r.Entry?.Key ?? r.Key ?? "";

    // a scalar's or a reference's text; null when XML cannot state it
    static string? Leaf(object? value, Type type)
    {
        switch (value)
        {
            case null:
                return type == typeof(string) ? null : "";
            case Ref r:
                if (Key(r) is not { Length: > 0 } key) return null;
                return type == typeof(Ref) ? $"{r.TargetKind}:{key}" : key;
            case bool b:
                return b ? "true" : "false";
            case float f:
                return f.ToString("R", CultureInfo.InvariantCulture);
            case double d:
                return d.ToString("R", CultureInfo.InvariantCulture);
            default:
                return Convert.ToString(value, CultureInfo.InvariantCulture);
        }
    }

    // ---- text ----

    static string Escape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;")
            .Replace("\r", "&#xD;").Replace("\n", "&#xA;").Replace("\t", "&#x9;");

    static void Append(StringBuilder text, XElement el, int depth)
    {
        var indent = new string(' ', 2 * depth);
        text.Append(indent).Append('<').Append(el.Name.LocalName);
        int start = indent.Length + 1 + el.Name.LocalName.Length, column = start;
        foreach (var a in el.Attributes())
        {
            var s = $" {a.Name.LocalName}=\"{Escape(a.Value)}\"";
            if (column > start && column + s.Length > Width)
            {
                text.Append('\n').Append(' ', start);
                column = start;
            }
            text.Append(s);
            column += s.Length;
        }
        if (!el.Nodes().Any())
        {
            text.Append("/>\n");
            return;
        }
        if (el.Nodes().All(n => n is XText))
        {
            text.Append('>').Append(Escape(el.Value)).Append("</").Append(el.Name.LocalName).Append(">\n");
            return;
        }
        text.Append(">\n");
        foreach (var n in el.Nodes())
            if (n is XElement child) Append(text, child, depth + 1);
            else if (n is XComment c) text.Append(' ', 2 * (depth + 1)).Append("<!--").Append(c.Value).Append("-->\n");
        text.Append(indent).Append("</").Append(el.Name.LocalName).Append(">\n");
    }
}
