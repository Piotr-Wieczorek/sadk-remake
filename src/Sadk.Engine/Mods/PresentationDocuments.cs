using System.Collections.Concurrent;
using System.Xml.Linq;
using System.Xml.XPath;
using Sadk.Engine.Assets;

namespace Sadk.Engine.Mods;

/// <summary>
/// One patch operation of a mod's <c>patches/*.xml</c> (docs/remake/mods.md §6.6, the RimWorld model).
/// </summary>
public sealed record PatchOperation(string ModId, string Source, string File, string Op, string XPath, XElement Element, bool Optional);

/// <summary>
/// Presentation data is XML that mods extend and patch (mods.md §6.6): visual descriptors, layouts, UI parts, the
/// original's settings XML the presentation reads.
/// <list type="number">
/// <item><description><b>Merge</b>: every layer's file with the logical path, bottom to top. The root elements' children are
/// concatenated; a child with the same element name and key attribute (<c>id</c>, <c>name</c> or <c>key</c>, the first one the
/// element has) as an earlier one replaces it in place.</description></item>
/// <item><description><b>Patch</b>: every mod's <c>patches/*.xml</c> in load order, file name order within a mod:</description></item>
/// </list>
/// <code><![CDATA[
/// <Patches>
///   <Patch file="game/settings/buildings.xml">
///     <Add xpath="/Buildings"> new children </Add>
///     <Insert xpath="//Building[@name='x']" position="after"> siblings </Insert>
///     <Replace xpath="..."> replacement </Replace>
///     <Remove xpath="..."/>
///     <SetAttribute xpath="..." name="a" value="v"/>
///     <RemoveAttribute xpath="..." name="a"/>
///   </Patch>
/// </Patches>
/// ]]></code>
/// <code><![CDATA[
/// An operation that matches nothing is a warning unless it says `optional="true"`.
/// ]]></code>
/// <para>
/// Documents are merged and patched on first use and cached; the cache goes with the mod set.
/// </para>
/// </summary>
public sealed class PresentationDocuments
{
    static readonly string[] KeyAttributes = { "id", "name", "key" };
    static readonly HashSet<string> Ops = new(StringComparer.Ordinal) { "Add", "Insert", "Replace", "Remove", "SetAttribute", "RemoveAttribute" };

    readonly VirtualFileSystem vfs;
    readonly Dictionary<string, List<PatchOperation>> patchesByFile = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, Lazy<XDocument?>> cache = new(StringComparer.Ordinal);
    readonly Action<string> log;

    /// <summary>
    /// What is wrong with the patches (unreadable files, unknown operations, targets that are not there), as errors of the mod
    /// that wrote them; patches that miss their target are added when the document is built (<see cref="BuildPatched"/>, at
    /// the load).
    /// </summary>
    public Diagnostics Problems { get; } = new();

    /// <summary>
    /// <c>mods</c>: the loaded mods in load order with their files (for <c>patches/</c>).
    /// </summary>
    public PresentationDocuments(VirtualFileSystem vfs, IEnumerable<(string ModId, VfsLayer Files)> mods, Action<string> log)
    {
        this.vfs = vfs;
        this.log = log;
        foreach (var (id, files) in mods)
            foreach (var e in files.Entries.Where(e => e.Key.StartsWith("patches/", StringComparison.Ordinal) && e.Key.EndsWith(".xml", StringComparison.Ordinal))
                                           .OrderBy(e => e.Key, StringComparer.Ordinal))
                ReadPatches(id, files, e);
    }

    void ReadPatches(string modId, VfsLayer files, VfsEntry entry)
    {
        XDocument doc;
        try
        {
            using var s = files.Open(entry);
            doc = XDocument.Load(s);
        }
        catch (System.Xml.XmlException e) { Problems.Error(modId, e.Message, entry.Path); return; }
        foreach (var patch in doc.Root?.Name.LocalName == "Patch" ? new[] { doc.Root } : doc.Root?.Elements("Patch") ?? Enumerable.Empty<XElement>())
        {
            var file = (string?)patch.Attribute("file");
            if (file is null) { Problems.Error(modId, "<Patch> without file", entry.Path); continue; }
            foreach (var op in patch.Elements())
            {
                var name = op.Name.LocalName;
                var xpath = (string?)op.Attribute("xpath");
                if (!Ops.Contains(name) || xpath is null) { Problems.Error(modId, $"unknown operation <{name}> or no xpath", entry.Path); continue; }
                var key = LogicalPath.Key(file);
                if (!patchesByFile.TryGetValue(key, out var list)) patchesByFile[key] = list = new List<PatchOperation>();
                list.Add(new PatchOperation(modId, entry.Path, file, name, xpath, op, (bool?)op.Attribute("optional") ?? false));
            }
        }
    }

    /// <summary>
    /// The merged and patched document at a logical path, or null when no layer has it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public XDocument? Get(string logicalPath) =>
        cache.GetOrAdd(LogicalPath.Key(logicalPath), key => new Lazy<XDocument?>(() => Build(key))).Value;

    /// <summary>
    /// Builds every patched document now (<see cref="PatchedFiles"/>), so a patch whose xpath is bad or matches nothing, or a
    /// layer of the file that does not parse, is a problem of the load (<see cref="Problems"/>) rather than of the first
    /// screen that asks for the document. The documents stay cached for <see cref="Get"/>.
    /// </summary>
    public void BuildPatched()
    {
        foreach (var file in PatchedFiles.ToList())
            try { Get(file); }
            catch (System.Xml.XmlException e)
            {
                cache.TryRemove(file, out _);
                var owners = patchesByFile[file].Select(op => op.ModId).Distinct();
                lock (Problems)
                    foreach (var mod in owners) Problems.Error(mod, $"the patched document does not parse: {e.Message}", file);
            }
    }

    /// <summary>
    /// Every logical path a patch names, for reports.
    /// </summary>
    public IEnumerable<string> PatchedFiles => patchesByFile.Keys.Where(k => k != LogicalPath.Key(Intents.IntentTable.FileName));

    /// <summary>
    /// Applies the patches of a file that is merged elsewhere (the mods' <c>intents.xml</c>, mods.md §11a) to its merged
    /// document.
    /// </summary>
    public void Patch(string logicalPath, XDocument doc)
    {
        if (patchesByFile.TryGetValue(LogicalPath.Key(logicalPath), out var ops))
            foreach (var op in ops) Apply(doc, op);
    }

    XDocument? Build(string key)
    {
        XDocument? merged = null;
        foreach (var entry in vfs.FindAll(key))
        {
            XDocument doc;
            using (var s = vfs.Open(entry)) doc = XDocument.Load(s);
            if (merged?.Root is null) { merged = doc; continue; }
            if (doc.Root is null) continue;
            Merge(merged.Root, doc.Root);
        }
        if (merged?.Root is null) return merged;
        if (patchesByFile.TryGetValue(key, out var ops))
            foreach (var op in ops) Apply(merged, op);
        return merged;
    }

    static void Merge(XElement into, XElement from)
    {
        foreach (var child in from.Elements().ToList())
        {
            var (attr, value) = KeyOf(child);
            var existing = attr is null ? null
                : into.Elements(child.Name).FirstOrDefault(e => (string?)e.Attribute(attr) == value);
            if (existing is not null) existing.ReplaceWith(new XElement(child));
            else into.Add(new XElement(child));
        }
    }

    static (string? Attr, string? Value) KeyOf(XElement e)
    {
        foreach (var a in KeyAttributes)
            if (e.Attribute(a) is { } attr) return (a, attr.Value);
        return (null, null);
    }

    void Apply(XDocument doc, PatchOperation op)
    {
        List<XObject> targets;
        try { targets = ((IEnumerable<object>)doc.XPathEvaluate(op.XPath)).OfType<XObject>().ToList(); }
        catch (XPathException e) { Report(op, $"bad xpath: {e.Message}"); return; }
        if (targets.Count == 0)
        {
            if (!op.Optional) Report(op, "matches nothing");
            return;
        }
        var content = op.Element.Nodes().Select(n => n is XElement x ? new XElement(x) : n).ToList();
        foreach (var target in targets)
        {
            if (target is not XElement el) { Report(op, "matches no element"); continue; }
            switch (op.Op)
            {
                case "Add": el.Add(content.Select(Clone)); break;
                case "Insert":
                    if ((string?)op.Element.Attribute("position") == "before") el.AddBeforeSelf(content.Select(Clone));
                    else el.AddAfterSelf(content.Select(Clone));
                    break;
                case "Replace": el.ReplaceWith(content.Select(Clone)); break;
                case "Remove": el.Remove(); break;
                case "SetAttribute": el.SetAttributeValue((string?)op.Element.Attribute("name") ?? "", (string?)op.Element.Attribute("value") ?? ""); break;
                case "RemoveAttribute": el.Attribute((string?)op.Element.Attribute("name") ?? "")?.Remove(); break;
            }
        }
    }

    static object Clone(object node) => node is XElement x ? new XElement(x) : node;

    void Report(PatchOperation op, string what)
    {
        var problem = new Diagnostic(op.ModId, DiagnosticSeverity.Error, op.Source, $"{op.Op} {op.XPath} on {op.File}: {what}");
        lock (Problems) Problems.Add(problem);
        log(problem.ToString());
    }
}
