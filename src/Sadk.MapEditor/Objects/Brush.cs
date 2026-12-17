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
/// A brush of the brush list (docs/remake/map-editor.md §4.2): its id, its name, the group the list shows it in, the biomes it
/// belongs to, how it paints, the scatter distance, and what it paints, per category (the object list's section an entry belongs
/// to: textures, deposits, blocking doodads, doodads, animals, …) which entries and how much of each, and each category's strength
/// (Spread: the share of the places in the circle that get one of its entries). A mod ships brushes as
/// <c>mapeditor/brushes/*.xml</c> (core.mapeditor its 68; the original's five scatter presets of <c>scripts\editor\scatter.lua</c>
/// are not brushes, the tester's wish: these cover them); the user's are kept in the user folder (<see cref="BrushStore"/>), each a file of this form,
/// which a mod can ship as it is:
/// <code><![CDATA[
/// <Brush id="mymod.birches" name="Birches" group="Forests" form="spread">
///   <Entry kind="deposit" key="tree_birch_a" weight="2"/>
///   <Entry kind="pattern" key="pattern_meadow" weight="1"/>
///   <Category section="core.mapeditor.objects.deposits" strength="6"/>
///   <Category section="core.mapeditor.objects.textures" strength="70"/>
/// </Brush>
/// ]]></code>
/// <c>group</c> (a text key such as <c>!mymod.brushes.forests</c>, or plain text) and <c>biomes</c> (the object list's biome ids,
/// separated by spaces) may be left out: the list then shows the brush in its source's group and in the biomes of its entries
/// (<see cref="BrushListing"/>).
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

    /// <summary>
    /// The brush's id. A brush of the user's own follows its name (<see cref="BrushStore.Save"/>): <c>user.</c> and the name in
    /// lower case with every run of other characters than letters and digits one <c>_</c> (<see cref="BrushStore.Slug"/>).
    /// </summary>
    public string Id { get; internal set; }

    public string Name { get; set; }

    /// <summary>
    /// The group the brush list shows it in: a text key (<c>!…</c>, looked up) or plain text; null for its source's group
    /// (<see cref="BrushListing.GroupOf"/>).
    /// </summary>
    public string? Group { get; set; }

    /// <summary>
    /// The biomes it belongs to (the object list's biome ids, <see cref="ObjectData.Biomes"/>); empty: those its entries belong to
    /// (<see cref="BrushListing.BiomesOf(EditorContext, Brush)"/>).
    /// </summary>
    public List<string> Biomes { get; } = new();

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
    /// Where it comes from: a mod, the user.
    /// </summary>
    public BrushSource Source { get; set; }

    /// <summary>
    /// The registry entry of a brush entry, or null when the registry has none.
    /// </summary>
    public static RegistryEntry? Resolve(Registry registry, BrushEntry e) => registry.TryGet(e.Kind, e.Key, out var r) ? r : null;

    public Brush Copy(string id, string name, BrushSource source)
    {
        var b = new Brush(id, name, source) { Form = Form, Size = Size, Group = Group };
        b.Biomes.AddRange(Biomes);
        b.Entries.AddRange(Entries);
        foreach (var (section, strength) in Strengths) b.Strengths[section] = strength;
        return b;
    }

    public XElement ToXml() => new("Brush", new XAttribute("id", Id), new XAttribute("name", Name),
        Group is { Length: > 0 } g ? new XAttribute("group", g) : null,
        Biomes.Count > 0 ? new XAttribute("biomes", string.Join(' ', Biomes)) : null,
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
            Group = (string?)x.Attribute("group") is { Length: > 0 } g ? g.Trim() : null,
        };
        if ((string?)x.Attribute("biomes") is { } biomes)
            b.Biomes.AddRange(biomes.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal));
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
    /// A mod's <c>mapeditor/brushes/*.xml</c> (core.mapeditor's own included).
    /// </summary>
    Mod,

    /// <summary>
    /// The user's, in the user folder (also a changed copy of a mod's brush, which then wins).
    /// </summary>
    User,
}

/// <summary>
/// The brush list (docs/remake/map-editor.md §4.2): the mods' brushes and the user's, the later covering an earlier one of the same
/// id. The user's are files in <c>&lt;user data&gt;/mapeditor/brushes/</c>, one per brush, so they can be shared; a changed mod
/// brush is kept there as the user's.
/// <para>
/// A brush of the user's own (<see cref="IsOwn"/>) is named by its name: its id is <c>user.</c> and <see cref="Slug"/> of its name
/// (with <c>_2</c>, <c>_3</c>, … when another brush has it), its file that id with <c>.xml</c>. Renaming it moves it to such an id
/// and file when it is saved (<see cref="Save"/>), and a brush of an older list whose id does not fit its name (the placeholder
/// <c>user.new_brush_3</c> of a brush named "Mushrooms") is moved when the list is read (<see cref="Load"/>); each move is announced
/// (<see cref="Moved"/>) and followed by <see cref="Follow"/>. The user's changed copy of the game's or a mod's brush keeps their id,
/// which it covers.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class BrushStore
{
    /// <summary>
    /// The folder of the mods' brushes in the virtual file system.
    /// </summary>
    public const string ModFolder = "mapeditor/brushes/";

    /// <summary>
    /// The start of the id of a brush of the user's own.
    /// </summary>
    public const string UserPrefix = "user.";

    readonly List<Brush> brushes = new();
    // the original and the mods' brushes as they came, which a deleted user's copy gives way to
    readonly Dictionary<string, Brush> pristine = new(StringComparer.Ordinal);
    // the file each of the user's brushes was read from or written to, by its id
    readonly Dictionary<string, string> files = new(StringComparer.Ordinal);
    // the ids brushes were moved away from, with the id they were moved to
    readonly Dictionary<string, string> moved = new(StringComparer.Ordinal);

    public BrushStore(string folder) => Folder = folder;

    /// <summary>
    /// The user's folder of brushes.
    /// </summary>
    public string Folder { get; }

    public IReadOnlyList<Brush> All => brushes;

    /// <summary>
    /// The list changed (a brush made, changed, moved, deleted).
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// A brush of the user's own was moved to the id of its name: the old id, the new one.
    /// </summary>
    public event Action<string, string>? Moved;

    public Brush? Get(string? id) => id is null ? null : brushes.Find(b => b.Id == id);

    /// <summary>
    /// The id a brush has now that had <paramref name="id"/> (a kept choice of an earlier session): the id it was moved to, or
    /// <paramref name="id"/> itself.
    /// </summary>
    public string? Follow(string? id)
    {
        for (int n = 0; id is not null && n < 64 && moved.TryGetValue(id, out var next); n++) id = next;
        return id;
    }

    /// <summary>
    /// Whether a brush is the user's changed copy of an original or a mod's brush (its id is theirs; deleting it brings theirs back).
    /// </summary>
    public bool IsChangedCopy(Brush b) => b.Source == BrushSource.User && pristine.ContainsKey(b.Id);

    /// <summary>
    /// Whether a brush is the user's own: the user's, and not a changed copy of an original or a mod's brush. Its id follows its name.
    /// </summary>
    public bool IsOwn(Brush b) => b.Source == BrushSource.User && !pristine.ContainsKey(b.Id);

    /// <summary>
    /// The original or mod's brush a brush of the same id covers, as it came; null when there is none.
    /// </summary>
    public Brush? Below(string id) => pristine.GetValueOrDefault(id);

    /// <summary>
    /// A name as the part of an id: lower case, every run of characters other than letters and digits one <c>_</c>, none at the
    /// ends; <c>brush</c> for a name without letters or digits.
    /// </summary>
    public static string Slug(string name)
    {
        var s = new System.Text.StringBuilder(name.Length);
        foreach (char ch in name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) s.Append(ch);
            else if (s.Length > 0 && s[^1] != '_') s.Append('_');
        }
        while (s.Length > 0 && s[^1] == '_') s.Length--;
        return s.Length > 0 ? s.ToString() : "brush";
    }

    /// <summary>
    /// Whether a brush's id fits its name: <c>user.</c> and the name's <see cref="Slug"/>, alone or with <c>_2</c>, <c>_3</c>, ….
    /// </summary>
    public static bool FitsName(Brush b)
    {
        string stem = UserPrefix + Slug(b.Name);
        if (b.Id == stem) return true;
        return b.Id.Length > stem.Length + 1 && b.Id.StartsWith(stem + "_", StringComparison.Ordinal)
               && int.TryParse(b.Id.AsSpan(stem.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 2
               && b.Id[(stem.Length + 1)..] == n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The list of an installation: the mods' files, then the user's files. A brush of the user's own whose id
    /// does not fit its name is moved to one that does (its file renamed).
    /// </summary>
    public static BrushStore Load(VirtualFileSystem vfs, Registry registry, string folder, Action<string> log)
    {
        var store = new BrushStore(folder) { log = log };
        foreach (var e in vfs.EnumerateFiles().Where(e => e.Path.StartsWith(ModFolder, StringComparison.OrdinalIgnoreCase)
                                                          && e.Path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Path, StringComparer.Ordinal))
            store.Read(() => vfs.Open(e), e.Path, BrushSource.Mod, log);
        if (Directory.Exists(folder))
            foreach (var f in Directory.GetFiles(folder, "*.xml").OrderBy(f => f, StringComparer.Ordinal))
                store.Read(() => File.OpenRead(f), f, BrushSource.User, log);
        foreach (var b in store.brushes.Where(b => store.IsOwn(b) && !FitsName(b)).ToList())
            store.Save(b);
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
                if (Brush.FromXml(x, source, Path.GetFileNameWithoutExtension(path)) is { } b)
                {
                    Put(b);
                    if (source == BrushSource.User) files[b.Id] = path;
                }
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
    /// A new brush of the user's with the id of its name.
    /// </summary>
    public Brush Create(string name)
    {
        var b = new Brush(FreeId(name, null), name, BrushSource.User);
        brushes.Add(b);
        Save(b);
        return b;
    }

    /// <summary>
    /// A copy of a brush as a new brush of the user's, with the id of its name.
    /// </summary>
    public Brush Duplicate(Brush brush, string name)
    {
        var b = brush.Copy(FreeId(name, null), name, BrushSource.User);
        brushes.Insert(brushes.IndexOf(brush) + 1, b);
        Save(b);
        return b;
    }

    /// <summary>
    /// Keeps a changed brush in the user's folder (an original or a mod's brush becomes the user's copy of it). A brush of the user's
    /// own whose name changed moves to the id of its new name (<see cref="Slug"/>), its old file goes, and <see cref="Moved"/> says so.
    /// </summary>
    public void Save(Brush b)
    {
        b.Source = BrushSource.User;
        string old = b.Id;
        if (IsOwn(b) && !FitsName(b)) b.Id = FreeId(b.Name, b);
        string file = FileOf(b.Id);
        if (!TryWrite("save", file, () =>
            {
                Directory.CreateDirectory(Folder);
                new XDocument(b.ToXml()).Save(file);
                if (files.Remove(old, out var before) && !SamePath(before, file) && File.Exists(before)) File.Delete(before);
            }))
        {
            b.Id = old;
            return;
        }
        files[b.Id] = file;
        if (old != b.Id)
        {
            moved[old] = b.Id;
            moved.Remove(b.Id);
            Moved?.Invoke(old, b.Id);
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Deletes the user's brush: its file goes; a copy of an original or a mod's brush gives way to that brush again. False for an
    /// original or a mod's brush the user has not changed, and when the file cannot be deleted (the brush stays, the reason is
    /// logged).
    /// </summary>
    public bool Delete(Brush b)
    {
        if (b.Source != BrushSource.User) return false;
        var file = files.TryGetValue(b.Id, out var read) ? read : FileOf(b.Id);
        if (!TryWrite("delete", file, () =>
            {
                if (File.Exists(file)) File.Delete(file);
            }))
            return false;
        files.Remove(b.Id);
        int at = brushes.IndexOf(b);
        if (at >= 0)
        {
            if (pristine.TryGetValue(b.Id, out var below)) brushes[at] = below.Copy(below.Id, below.Name, below.Source);
            else brushes.RemoveAt(at);
        }
        Changed?.Invoke();
        return true;
    }

    // the one place the store writes its folder: an IO or permission failure is logged (the status bar's line of the log callback)
    // and answered with false, never thrown into the interface
    bool TryWrite(string what, string file, Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log($"core.mapeditor: the brush file {file} could not be {what}d: {e.Message}");
            return false;
        }
    }

    Action<string> log = _ => { };

    static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    string FileOf(string id) => Path.Combine(Folder, string.Concat(id.Select(ch => InvalidNameChars.Contains(ch) ? '_' : ch)) + ".xml");

    static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b),
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // the id of a name that no other brush than self has
    string FreeId(string name, Brush? self)
    {
        var stem = UserPrefix + Slug(name);
        bool Taken(string id) => brushes.Exists(b => b != self && b.Id == id) || pristine.ContainsKey(id);
        if (!Taken(stem)) return stem;
        for (int n = 2; ; n++)
            if (!Taken($"{stem}_{n}")) return $"{stem}_{n}";
    }
}
