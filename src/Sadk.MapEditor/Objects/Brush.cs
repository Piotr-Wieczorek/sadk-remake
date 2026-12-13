using System.Globalization;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Registry;

namespace Core.MapEditor.Objects;

/// <summary>
/// How a brush paints (docs/remake/map-editor.md §4.3, Brushes).
/// </summary>
[ModApi(Since = "0.3")]
public enum BrushForm
{
    /// <summary>
    /// Over the tools' circle (the draft's brush): every place in it gets, with the tools' probability times the share of it the
    /// circle covers, one entry of each category drawn by the entries' weights.
    /// </summary>
    Spread,

    /// <summary>
    /// The original editor's scatter (<c>ScatterAtCursor</c> S 00602f20): every object entry, in order and unless its weight
    /// draws it out, at one of six points <see cref="Brush.Size"/> vertices from the cursor cell, with a ground entry drawn by
    /// weight under each object placed.
    /// </summary>
    Scatter,
}

/// <summary>
/// An entry of a brush: a registry entry by its kind and key, and its weight (Spread: its share of its category; Scatter: the
/// original's weight, the chance that the element is left out and, for a ground entry, its share).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record BrushEntry(string Kind, string Key, float Weight);

/// <summary>
/// A brush of the brush list (docs/remake/map-editor.md §4.2): its id, its name, how it paints, the scatter distance, and what it
/// paints, per category (the object list's section an entry belongs to: textures, deposits, blocking doodads, doodads, animals,
/// …) which entries and how much of each, and each category's strength (Spread: the share of the places in the circle that get
/// one of its entries). The original's scatter presets (<c>scripts\editor\scatter.lua</c>) are the first brushes
/// (<see cref="ScatterPresets"/>); a mod ships brushes as <c>mapeditor/brushes/*.xml</c>; the user's are kept in the user folder
/// (<see cref="BrushStore"/>), each a file of this form, which a mod can ship as it is:
/// <code><![CDATA[
/// <Brush id="mymod.birches" name="Birches" form="spread">
///   <Entry kind="deposit" key="tree_birch_a" weight="2"/>
///   <Entry kind="pattern" key="pattern_meadow" weight="1"/>
///   <Category section="core.mapeditor.objects.deposits" strength="6"/>
///   <Category section="core.mapeditor.objects.textures" strength="70"/>
/// </Brush>
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class Brush
{
    public Brush(string id, string name, BrushSource source)
    {
        Id = id;
        Name = name;
        Source = source;
    }

    public string Id { get; }
    public string Name { get; set; }
    public BrushForm Form { get; set; }

    /// <summary>
    /// The scatter distance in vertices (Scatter): <c>EditorSetting.size</c>, 7 at first (<c>EditorSetting::ConstructNamed</c>
    /// S 00605c60).
    /// </summary>
    public int Size { get; set; } = DefaultSize;

    /// <summary>
    /// The original's default scatter distance (S 00605c60).
    /// </summary>
    public static int DefaultSize => 7;

    /// <summary>
    /// What it paints, in order.
    /// </summary>
    public List<BrushEntry> Entries { get; } = new();

    /// <summary>
    /// The categories' strengths in percent (0..100), by the object list's section id (<see cref="ObjectSection.Id"/>); a category
    /// not named paints at <see cref="FullStrength"/>. Spread multiplies the tools' probability by it; the original's scatter has none.
    /// </summary>
    public SortedDictionary<string, float> Strengths { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The strength of a category not named in <see cref="Strengths"/>: every place gets one of its entries (with the tools'
    /// probability), as a brush painted before the strengths came.
    /// </summary>
    public static float FullStrength => 100f;

    /// <summary>
    /// A category's strength in percent (<see cref="Strengths"/>).
    /// </summary>
    public float StrengthOf(string section) => Strengths.TryGetValue(section, out var s) ? s : FullStrength;

    /// <summary>
    /// Where it comes from: the original's presets, a mod, the user.
    /// </summary>
    public BrushSource Source { get; set; }

    /// <summary>
    /// The registry entry of a brush entry, or null when the registry has none.
    /// </summary>
    public static RegistryEntry? Resolve(Registry registry, BrushEntry e) => registry.TryGet(e.Kind, e.Key, out var r) ? r : null;

    public Brush Copy(string id, string name, BrushSource source)
    {
        var b = new Brush(id, name, source) { Form = Form, Size = Size };
        b.Entries.AddRange(Entries);
        foreach (var (section, strength) in Strengths) b.Strengths[section] = strength;
        return b;
    }

    public XElement ToXml() => new("Brush", new XAttribute("id", Id), new XAttribute("name", Name),
        new XAttribute("form", Form.ToString().ToLowerInvariant()), new XAttribute("size", Size),
        Entries.Select(e => new XElement("Entry", new XAttribute("kind", e.Kind), new XAttribute("key", e.Key),
            new XAttribute("weight", e.Weight.ToString(CultureInfo.InvariantCulture)))),
        Strengths.Select(s => new XElement("Category", new XAttribute("section", s.Key),
            new XAttribute("strength", s.Value.ToString(CultureInfo.InvariantCulture)))));

    /// <summary>
    /// A brush from its element; null without an id.
    /// </summary>
    public static Brush? FromXml(XElement x, BrushSource source, string? fallbackId = null)
    {
        if (((string?)x.Attribute("id") ?? fallbackId) is not { Length: > 0 } id) return null;
        var b = new Brush(id, (string?)x.Attribute("name") ?? id, source)
        {
            Form = Enum.TryParse<BrushForm>((string?)x.Attribute("form"), true, out var f) ? f : BrushForm.Spread,
            Size = (int?)x.Attribute("size") ?? DefaultSize,
        };
        foreach (var e in x.Elements("Entry"))
            if ((string?)e.Attribute("kind") is { } kind && (string?)e.Attribute("key") is { } key)
                b.Entries.Add(new BrushEntry(kind, key,
                    float.TryParse((string?)e.Attribute("weight"), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ? w : 1f));
        foreach (var c in x.Elements("Category"))
            if ((string?)c.Attribute("section") is { Length: > 0 } section
                && float.TryParse((string?)c.Attribute("strength"), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && float.IsFinite(s))
                b.Strengths[section] = Math.Clamp(s, 0f, FullStrength);
        return b;
    }
}

/// <summary>
/// Where a brush comes from.
/// </summary>
[ModApi(Since = "0.3")]
public enum BrushSource
{
    /// <summary>
    /// The original's scatter presets.
    /// </summary>
    Original,

    /// <summary>
    /// A mod's <c>mapeditor/brushes/*.xml</c> (core.mapeditor's own included).
    /// </summary>
    Mod,

    /// <summary>
    /// The user's, in the user folder (also a changed copy of an original or a mod's brush, which then wins).
    /// </summary>
    User,
}

/// <summary>
/// The brush list (docs/remake/map-editor.md §4.2): the original's scatter presets, the mods' brushes and the user's, the later
/// covering an earlier one of the same id. The user's are files in <c>&lt;user data&gt;/mapeditor/brushes/</c>, one per brush, so
/// they can be shared; a changed original or mod brush is kept there as the user's.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class BrushStore
{
    /// <summary>
    /// The folder of the mods' brushes in the virtual file system.
    /// </summary>
    public const string ModFolder = "mapeditor/brushes/";

    readonly List<Brush> brushes = new();
    // the original and the mods' brushes as they came, which a deleted user's copy gives way to
    readonly Dictionary<string, Brush> pristine = new(StringComparer.Ordinal);

    public BrushStore(string folder) => Folder = folder;

    /// <summary>
    /// The user's folder of brushes.
    /// </summary>
    public string Folder { get; }

    public IReadOnlyList<Brush> All => brushes;

    /// <summary>
    /// The list changed (a brush made, changed, deleted).
    /// </summary>
    public event Action? Changed;

    public Brush? Get(string? id) => id is null ? null : brushes.Find(b => b.Id == id);

    /// <summary>
    /// Whether a brush is the user's changed copy of an original or a mod's brush (its id is theirs; deleting it brings theirs back).
    /// </summary>
    public bool IsChangedCopy(Brush b) => b.Source == BrushSource.User && pristine.ContainsKey(b.Id);

    /// <summary>
    /// The original or mod's brush a brush of the same id covers, as it came; null when there is none.
    /// </summary>
    public Brush? Below(string id) => pristine.GetValueOrDefault(id);

    /// <summary>
    /// The list of an installation: the original's presets, the mods' files, the user's files.
    /// </summary>
    public static BrushStore Load(VirtualFileSystem vfs, Registry registry, string folder, Action<string> log)
    {
        var store = new BrushStore(folder);
        foreach (var b in ScatterPresets.Read(vfs, registry, log)) store.Put(b);
        foreach (var e in vfs.EnumerateFiles().Where(e => e.Path.StartsWith(ModFolder, StringComparison.OrdinalIgnoreCase)
                                                          && e.Path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Path, StringComparer.Ordinal))
            store.Read(() => vfs.Open(e), e.Path, BrushSource.Mod, log);
        if (Directory.Exists(folder))
            foreach (var f in Directory.GetFiles(folder, "*.xml").OrderBy(f => f, StringComparer.Ordinal))
                store.Read(() => File.OpenRead(f), f, BrushSource.User, log);
        return store;
    }

    void Read(Func<Stream> open, string path, BrushSource source, Action<string> log)
    {
        try
        {
            using var s = open();
            var root = XDocument.Load(s).Root;
            var elements = root?.Name == "Brush" ? [root] : root?.Elements("Brush").ToList() ?? [];
            foreach (var x in elements)
                if (Brush.FromXml(x, source, Path.GetFileNameWithoutExtension(path)) is { } b) Put(b);
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            log($"core.mapeditor: the brush file {path}: {e.Message}");
        }
    }

    // a brush in, covering the one of its id
    void Put(Brush b)
    {
        if (b.Source != BrushSource.User) pristine[b.Id] = b.Copy(b.Id, b.Name, b.Source);
        int at = brushes.FindIndex(x => x.Id == b.Id);
        if (at >= 0) brushes[at] = b;
        else brushes.Add(b);
    }

    /// <summary>
    /// A new brush of the user's with a free id.
    /// </summary>
    public Brush Create(string name)
    {
        var b = new Brush(FreeId(name), name, BrushSource.User);
        brushes.Add(b);
        Save(b);
        return b;
    }

    /// <summary>
    /// A copy of a brush as a new brush of the user's.
    /// </summary>
    public Brush Duplicate(Brush brush, string name)
    {
        var b = brush.Copy(FreeId(name), name, BrushSource.User);
        brushes.Insert(brushes.IndexOf(brush) + 1, b);
        Save(b);
        return b;
    }

    /// <summary>
    /// Keeps a changed brush in the user's folder (an original or a mod's brush becomes the user's copy of it).
    /// </summary>
    public void Save(Brush b)
    {
        b.Source = BrushSource.User;
        Directory.CreateDirectory(Folder);
        new XDocument(b.ToXml()).Save(FileOf(b.Id));
        Changed?.Invoke();
    }

    /// <summary>
    /// Deletes the user's brush: its file goes; a copy of an original or a mod's brush gives way to that brush again. False for an
    /// original or a mod's brush the user has not changed.
    /// </summary>
    public bool Delete(Brush b)
    {
        if (b.Source != BrushSource.User) return false;
        var file = FileOf(b.Id);
        if (File.Exists(file)) File.Delete(file);
        int at = brushes.IndexOf(b);
        if (pristine.TryGetValue(b.Id, out var below)) brushes[at] = below.Copy(below.Id, below.Name, below.Source);
        else brushes.RemoveAt(at);
        Changed?.Invoke();
        return true;
    }

    string FileOf(string id) => Path.Combine(Folder, string.Concat(id.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".xml");

    string FreeId(string name)
    {
        var stem = "user." + new string(name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
        if (Get(stem) is null) return stem;
        for (int n = 2; ; n++)
            if (Get($"{stem}_{n}") is null) return $"{stem}_{n}";
    }
}
