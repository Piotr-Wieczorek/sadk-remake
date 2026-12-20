using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Text;

namespace Core.MapEditor.Dialogs;

/// <summary>
/// A preset of an Edit or Generate dialog (docs/remake/map-editor.md §3.6, §3.7: a list of swaps or of rules "saved under a name
/// and loaded for the next map"; a generator's settings): its id, its name (a text key or plain text), where it comes from, and its
/// element, <c>&lt;Preset id=… name=…&gt;</c> with what the dialog wrote into it. The dialog that owns the kind reads the element.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record EditorPreset(string Id, string Name, PresetSource Source, XElement Body)
{
    /// <summary>
    /// The name as shown (a text key fetched).
    /// </summary>
    public string DisplayName => Name.StartsWith('!') ? Locale.Fetch(Name) : Name;
}

/// <summary>
/// Where a preset comes from.
/// </summary>
[ModApi(Since = "0.3")]
public enum PresetSource
{
    /// <summary>
    /// A mod's <c>mapeditor/presets/&lt;kind&gt;/*.xml</c> (core.mapeditor's own included).
    /// </summary>
    Mod,

    /// <summary>
    /// The user's, in <c>&lt;user data&gt;/mapeditor/presets/&lt;kind&gt;/</c> (also a changed copy of a mod's preset, which then
    /// wins).
    /// </summary>
    User,
}

/// <summary>
/// The presets of one kind (docs/remake/map-editor.md §3: the swap lists, the logical editor's rule lists, the generators'
/// settings, …), as the brush list keeps brushes (<see cref="Objects.BrushStore"/>): the mods' files
/// <c>mapeditor/presets/&lt;kind&gt;/*.xml</c> of the virtual file system, then the user's files in
/// <c>&lt;user data&gt;/mapeditor/presets/&lt;kind&gt;/</c>, one per preset so they can be shared; a later one covers an earlier one
/// of the same id. A file holds one <c>&lt;Preset&gt;</c> or a <c>&lt;Presets&gt;</c> element with several. Deleting the user's copy
/// of a mod's preset brings the mod's back.
/// <code><![CDATA[
/// <Presets>
///   <Preset id="core.mapeditor.logic.fish" name="!core.mapeditor.logic.preset.fish"> ... the dialog's own elements ... </Preset>
/// </Presets>
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditorPresets
{
    /// <summary>
    /// The folder of the mods' presets in the virtual file system; each kind is a folder under it.
    /// </summary>
    public const string ModFolder = "mapeditor/presets/";

    readonly List<EditorPreset> presets = new();
    // the mods' presets as they came, which a deleted user's copy gives way to
    readonly Dictionary<string, EditorPreset> pristine = new(StringComparer.Ordinal);

    public EditorPresets(string kind, string folder)
    {
        Kind = CheckKind(kind);
        Folder = folder;
    }

    /// <summary>
    /// The kind: a folder name of letters, digits, <c>.</c>, <c>_</c> and <c>-</c> (<c>swap</c>, <c>logic</c>,
    /// <c>generator.noise</c>).
    /// </summary>
    public string Kind { get; }

    /// <summary>
    /// The user's folder of this kind.
    /// </summary>
    public string Folder { get; }

    public IReadOnlyList<EditorPreset> All => presets;

    /// <summary>
    /// The list changed (a preset saved or deleted).
    /// </summary>
    public event Action? Changed;

    public EditorPreset? Get(string? id) => id is null ? null : presets.Find(p => p.Id == id);

    /// <summary>
    /// The user's folder of a kind: <c>&lt;user data&gt;/mapeditor/presets/&lt;kind&gt;/</c>.
    /// </summary>
    public static string UserFolder(string kind) => Path.Combine(UserData.Root, "mapeditor", "presets", CheckKind(kind));

    /// <summary>
    /// The readers of preset files of another form than XML (docs/remake/mods.md §14.5; the environment's from the original's
    /// <c>.bin</c>, as DnG-AdK-Mapedit's presets are, docs/remake/map-editor.md §3.3), by <c>&lt;kind&gt;/&lt;extension&gt;</c>
    /// (<see cref="ReaderName"/>): a file of the kind's folder with the extension (with its dot, <c>.bin</c>) is one preset,
    /// its id and name the file's name without the extension, its body what the reader makes of its bytes (null: not a preset,
    /// reported).
    /// <code><![CDATA[
    /// ctx.Register(EditorPresets.Readers, EditorPresets.ReaderName("environment", ".bin"), EnvironmentPresets.FromBin);
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<Func<byte[], XElement?>> Readers = new("core.mapeditor.presetReaders");

    /// <summary>
    /// The name of a kind's reader of an extension in <see cref="Readers"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static string ReaderName(string kind, string extension) => CheckKind(kind) + "/" + extension.ToLowerInvariant();

    /// <summary>
    /// The presets of a kind: the mods' files, then the user's (each XML, or of a form a reader was registered for,
    /// <see cref="Readers"/>).
    /// </summary>
    public static EditorPresets Load(VirtualFileSystem vfs, string kind, string folder, Action<string> log)
    {
        var store = new EditorPresets(kind, folder);
        var prefix = ModFolder + store.Kind + "/";
        var others = new Dictionary<string, Func<byte[], XElement?>>(StringComparer.Ordinal);
        foreach (var r in Readers.Current.Entries)
            if (r.Name.StartsWith(store.Kind + "/", StringComparison.Ordinal)) others[r.Name[(store.Kind.Length + 1)..]] = r.Value;
        bool Takes(string path) => path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || others.ContainsKey(Path.GetExtension(path).ToLowerInvariant());
        foreach (var e in vfs.EnumerateFiles().Where(e => e.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Takes(e.Path))
                     .OrderBy(e => e.Path, StringComparer.Ordinal))
            store.Read(() => vfs.Open(e), e.Path, PresetSource.Mod, log, others);
        if (Directory.Exists(folder))
            foreach (var f in Directory.GetFiles(folder).Where(Takes).OrderBy(f => f, StringComparer.Ordinal))
                store.Read(() => File.OpenRead(f), f, PresetSource.User, log, others);
        return store;
    }

    void Read(Func<Stream> open, string path, PresetSource source, Action<string> log, Dictionary<string, Func<byte[], XElement?>>? others = null)
    {
        try
        {
            if (others is not null && others.TryGetValue(Path.GetExtension(path).ToLowerInvariant(), out var read))
            {
                using var raw = open();
                using var bytes = new MemoryStream();
                raw.CopyTo(bytes);
                var name = Path.GetFileNameWithoutExtension(path);
                if (read(bytes.ToArray()) is not { } body)
                {
                    log($"core.mapeditor: the preset file {path} is not a preset of {Kind}");
                    return;
                }
                Put(new EditorPreset(name, name, source, new XElement("Preset", new XAttribute("id", name), new XAttribute("name", name),
                    body.Attributes().Where(a => a.Name != "id" && a.Name != "name"), body.Nodes())));
                return;
            }
            using var s = open();
            var root = XDocument.Load(s).Root;
            var elements = root?.Name == "Preset" ? [root] : root?.Elements("Preset").ToList() ?? [];
            foreach (var x in elements)
            {
                var id = (string?)x.Attribute("id") ?? (elements.Count == 1 ? Path.GetFileNameWithoutExtension(path) : null);
                if (id is not { Length: > 0 }) continue;
                Put(new EditorPreset(id, (string?)x.Attribute("name") ?? id, source, new XElement(x)));
            }
        }
        catch (Exception e) when (e is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            log($"core.mapeditor: the preset file {path}: {e.Message}");
        }
    }

    void Put(EditorPreset p)
    {
        if (p.Source != PresetSource.User) pristine[p.Id] = p;
        int at = presets.FindIndex(x => x.Id == p.Id);
        if (at >= 0) presets[at] = p;
        else presets.Add(p);
    }

    /// <summary>
    /// Keeps a preset of the user's: <paramref name="body"/>'s attributes and content under <paramref name="name"/>; with the id of
    /// a preset there (the user's own, or a mod's, of which it becomes the user's copy) that one is replaced, else a new id is made
    /// from the name.
    /// </summary>
    public EditorPreset Save(string name, XElement body, string? id = null)
    {
        id ??= FreeId(name);
        var x = new XElement("Preset", new XAttribute("id", id), new XAttribute("name", name),
            body.Attributes().Where(a => a.Name != "id" && a.Name != "name"), body.Nodes());
        var p = new EditorPreset(id, name, PresetSource.User, x);
        Directory.CreateDirectory(Folder);
        new XDocument(x).Save(FileOf(id));
        Put(p);
        Changed?.Invoke();
        return p;
    }

    /// <summary>
    /// Deletes the user's preset: its file goes; a copy of a mod's preset gives way to that preset again. False for a mod's preset
    /// the user has not changed.
    /// </summary>
    public bool Delete(EditorPreset p)
    {
        if (p.Source != PresetSource.User) return false;
        var file = FileOf(p.Id);
        if (File.Exists(file)) File.Delete(file);
        int at = presets.FindIndex(x => x.Id == p.Id);
        if (at < 0) return false;
        if (pristine.TryGetValue(p.Id, out var below)) presets[at] = below;
        else presets.RemoveAt(at);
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

    static string CheckKind(string kind)
    {
        if (kind.Length == 0 || kind.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-')) || kind.StartsWith('.'))
            throw new ArgumentException($"a preset kind is a folder name of letters, digits, '.', '_' and '-': '{kind}'", nameof(kind));
        return kind;
    }
}
