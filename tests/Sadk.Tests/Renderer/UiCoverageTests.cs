using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The inventory of the original's UI layouts against the remake (<c>docs/ui-coverage.md</c>; its machine form
/// <c>Data/ui-coverage.tsv</c>): every element of every layout file the installation ships (<c>game/ui/layout</c>,
/// <c>lobby/ui/layout</c>) has an entry with its status, every entry names an element that still exists, and the document
/// says what the data file says. A new or overlooked element fails here instead of being found by playing.
/// <para>
/// Which elements are inventoried (the layouts' own rule, sadk-resurrected docs/sim/ingame-ui.md §3.1.2, §3.1.9): an element
/// path is the element names below the root joined by <c>/</c> (same-named siblings are one path). Every element is
/// inventoried except a <see cref="Properties">property</see> (<c>deployment</c>, <c>shape</c>, ...) and, below the root's
/// children, a <see cref="Parts">part</see> (a member a toolkit widget loads by name, such as a combo box's <c>item</c>), when
/// it carries neither <c>controltype</c> nor <c>template</c>; a part's subtree belongs to its owner's entry. An entry whose
/// path ends in <c>/*</c> covers its element and everything below it; the path <c>*</c> covers the whole file. The layout
/// cases need the converted installation.
/// </para>
/// </summary>
public sealed partial class UiCoverageTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    static string InventoryFile => Path.Combine(Repo(), "tests", "Sadk.Tests", "Data", "ui-coverage.tsv");

    static string DocumentFile => Path.Combine(Repo(), "docs", "ui-coverage.md");

    /// <summary>
    /// The folders of the converted data whose every <c>.xml</c> file is inventoried.
    /// </summary>
    public static readonly string[] Folders = { "game/ui/layout", "lobby/ui/layout" };

    /// <summary>
    /// The statuses an entry can have (<c>docs/ui-coverage.md</c>, "Statuses").
    /// </summary>
    public static readonly string[] Statuses = { "built", "partial", "missing", "dev-only", "unused" };

    /// <summary>
    /// The properties every widget reads (<c>Object::LoadFromXml</c> S 004a76c0 and the shape, tip and focus loaders;
    /// ingame-ui.md §3.1.2 step 1, §3.1.5 to §3.1.8): never widgets, at any level, also on a panel's root.
    /// </summary>
    public static readonly IReadOnlySet<string> Properties = new HashSet<string>(StringComparer.Ordinal)
    {
        "deployment", "shape", "tip", "focus", "description",
    };

    /// <summary>
    /// The members toolkit widgets load by name (<c>LoadChildFromXml</c>; ingame-ui.md §3.1.2 step 3, §3.1.9, ui-toolkit.md
    /// §3.14): the <see cref="Properties"/>; a widget's <c>text</c>; a button's pictures; a combo box's and a list box's
    /// <c>button</c>, <c>item</c>, <c>container</c>, <c>slider</c>; the sliders' and scroll bars' handles and step buttons; a
    /// progress bar's <c>bar</c>; the chat's members. Below the root only: the root's children are members of the screen's own
    /// class (the requester's <c>text</c>, the chat templates of <c>templates.xml</c>), not parts of a toolkit widget.
    /// </summary>
    public static readonly IReadOnlySet<string> Parts = new HashSet<string>(StringComparer.Ordinal)
    {
        "deployment", "shape", "text", "tip", "focus", "description",
        "background", "highlight", "highlightGreen", "highlightRed",
        "button", "item", "container", "slider",
        "throttle", "leftUp", "rightDown", "Throttle", "Increase", "Decrease", "VScroll",
        "bar",
        "ChatOutput", "ChatInput", "ChatScrollbar", "ChatMinimize", "ChatMaximize",
    };

    /// <summary>
    /// One entry of the inventory: a layout file, an element path (or <c>X/*</c>, <c>*</c>), its status and the agent building it
    /// now (or null).
    /// </summary>
    public sealed record Entry(string File, string Path, string Status, string? Agent, int Line)
    {
        /// <summary>
        /// The entry covers its element's subtree (<c>X/*</c>) or the whole file (<c>*</c>).
        /// </summary>
        public bool Subtree => Path == "*" || Path.EndsWith("/*", StringComparison.Ordinal);

        /// <summary>
        /// The element path without <c>/*</c> (empty for the whole file).
        /// </summary>
        public string Element => Path == "*" ? "" : Subtree ? Path[..^2] : Path;
    }

    /// <summary>
    /// The inventory's entries (tab separated: file, path, status, optional agent; <c>#</c> starts a comment line).
    /// </summary>
    public static IReadOnlyList<Entry> Inventory()
    {
        var entries = new List<Entry>();
        var lines = File.ReadAllLines(InventoryFile);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0 || lines[i].StartsWith('#')) continue;
            var f = lines[i].Split('\t');
            entries.Add(new Entry(f[0], f.Length > 1 ? f[1] : "", f.Length > 2 ? f[2] : "", f.Length > 3 && f[3].Length > 0 ? f[3] : null, i + 1));
        }
        return entries;
    }

    /// <summary>
    /// The inventoried element paths of a layout in document order: every element but a bare <see cref="Properties">property</see>
    /// and, below the root's children, a bare <see cref="Parts">part</see>; descending into an element only while
    /// <paramref name="descend"/> allows it.
    /// </summary>
    public static IEnumerable<string> Elements(XElement root, Func<string, bool> descend)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in Walk(root, ""))
            if (seen.Add(p)) yield return p;

        IEnumerable<string> Walk(XElement e, string at)
        {
            foreach (var c in e.Elements())
            {
                var name = c.Name.LocalName;
                if ((at.Length == 0 ? Properties : Parts).Contains(name) && c.Attribute("controltype") is null && c.Attribute("template") is null)
                    continue;
                var path = at.Length == 0 ? name : at + "/" + name;
                yield return path;
                if (!descend(path)) continue;
                foreach (var d in Walk(c, path)) yield return d;
            }
        }
    }

    // the converted layout files, by name (null without a conversion)
    static Dictionary<string, string>? LayoutFiles()
    {
        if (MatchKit.Conversion is not { } c) return null;
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in Folders)
        {
            var dir = Path.Combine(c, "data", folder);
            if (!Directory.Exists(dir)) return null;
            foreach (var f in Directory.EnumerateFiles(dir, "*.xml")) files[Path.GetFileName(f)] = f;
        }
        return files;
    }

    [Fact]
    public void TheInventoryIsWellFormed()
    {
        var problems = new List<string>();
        var keys = new HashSet<(string, string)>();
        foreach (var e in Inventory())
        {
            if (!e.File.EndsWith(".xml", StringComparison.Ordinal)) problems.Add($"line {e.Line}: '{e.File}' is no layout file");
            if (!Statuses.Contains(e.Status)) problems.Add($"line {e.Line}: status '{e.Status}' is none of {string.Join(", ", Statuses)}");
            if (e.Path.Length == 0 || e.Element.Split('/').Any(s => s.Length == 0 && e.Path != "*") || e.Element.Contains('*'))
                problems.Add($"line {e.Line}: path '{e.Path}' is no element path");
            if (!keys.Add((e.File, e.Path))) problems.Add($"line {e.Line}: {e.File} {e.Path} is listed twice");
            if (e.Agent is not null && e.Status == "built") problems.Add($"line {e.Line}: {e.File} {e.Path} is built and still names an agent");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void EveryLayoutElementHasAnEntry()
    {
        if (LayoutFiles() is not { } files) return;
        var byFile = Inventory().ToLookup(e => e.File, StringComparer.Ordinal);
        var unlisted = new List<string>();
        foreach (var (name, path) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            var entries = byFile[name].ToList();
            if (entries.Count == 0)
            {
                unlisted.Add($"{name}: the file has no entry");
                continue;
            }
            if (entries.Any(e => e.Path == "*")) continue;
            var exact = entries.Where(e => !e.Subtree).Select(e => e.Path).ToHashSet(StringComparer.Ordinal);
            var subtrees = entries.Where(e => e.Subtree).Select(e => e.Element).ToHashSet(StringComparer.Ordinal);
            foreach (var element in Elements(XDocument.Load(path).Root!, p => !subtrees.Contains(p)))
                if (!exact.Contains(element) && !subtrees.Contains(element) && !UnderSubtree(element, subtrees))
                    unlisted.Add($"{name}: {element}");
        }
        Assert.True(unlisted.Count == 0, "layout elements without an entry in Data/ui-coverage.tsv and docs/ui-coverage.md:\n" + string.Join("\n", unlisted));
    }

    static bool UnderSubtree(string element, IReadOnlySet<string> subtrees)
    {
        for (int i = element.LastIndexOf('/'); i > 0; i = element.LastIndexOf('/', i - 1))
            if (subtrees.Contains(element[..i])) return true;
        return false;
    }

    [Fact]
    public void EveryEntryNamesAnElementThatExists()
    {
        if (LayoutFiles() is not { } files) return;
        var stale = new List<string>();
        var elements = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var e in Inventory())
        {
            if (!files.TryGetValue(e.File, out var path))
            {
                stale.Add($"line {e.Line}: {e.File} is no layout file of the installation");
                continue;
            }
            if (!elements.TryGetValue(e.File, out var all))
                elements[e.File] = all = Elements(XDocument.Load(path).Root!, _ => true).ToHashSet(StringComparer.Ordinal);
            if (e.Path != "*" && !all.Contains(e.Element)) stale.Add($"line {e.Line}: {e.File} has no element {e.Element}");
        }
        Assert.True(stale.Count == 0, "inventory entries without their element:\n" + string.Join("\n", stale));
    }

    [GeneratedRegex(@"^#{2,4} +([\w.]+\.xml)\b")]
    private static partial Regex FileHeading();

    [GeneratedRegex(@"^\| *`([^`]+)` *\| *([\w-]+)(?: \(in progress: ([\w-]+)\))? *\|")]
    private static partial Regex DocumentRow();

    [Fact]
    public void TheDocumentSaysWhatTheInventorySays()
    {
        var inventory = Inventory().ToDictionary(e => (e.File, e.Path), e => (e.Status, e.Agent));
        var document = new Dictionary<(string, string), (string, string?)>();
        var problems = new List<string>();
        string? file = null;
        foreach (var line in File.ReadAllLines(DocumentFile))
        {
            if (line.StartsWith('#')) file = FileHeading().Match(line) is { Success: true } h ? h.Groups[1].Value : null;
            else if (file is not null && DocumentRow().Match(line) is { Success: true } m)
            {
                var row = (m.Groups[2].Value, m.Groups[3].Success ? m.Groups[3].Value : null);
                if (!document.TryAdd((file, m.Groups[1].Value), row)) problems.Add($"docs/ui-coverage.md: {file} {m.Groups[1].Value} is listed twice");
            }
        }
        foreach (var (key, row) in inventory)
            if (!document.TryGetValue(key, out var d)) problems.Add($"docs/ui-coverage.md lacks {key.File} {key.Path}");
            else if (d != row) problems.Add($"{key.File} {key.Path}: the document says {d.Item1} {d.Item2}, the inventory {row.Status} {row.Agent}");
        foreach (var key in document.Keys.Where(k => !inventory.ContainsKey(k)))
            problems.Add($"docs/ui-coverage.md lists {key.Item1} {key.Item2}, which Data/ui-coverage.tsv lacks");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void ThePartRuleKeepsWidgetsThatCarryAControlTypeOrATemplate()
    {
        var root = XElement.Parse("""
            <menu>
              <deployment size="1 1"/>
              <list><item/><container/><slider template="sliderV"/></list>
              <pause><bar controltype="picture"><text controltype="label"/></bar><text/></pause>
              <text/>
              <data><row/></data>
            </menu>
            """);
        Assert.Equal(new[] { "list", "list/slider", "pause", "pause/bar", "pause/bar/text", "text", "data" },
            Elements(root, p => p != "data").ToArray());
    }
}
