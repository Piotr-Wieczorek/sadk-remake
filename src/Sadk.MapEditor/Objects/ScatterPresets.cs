using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Core.MapEditor.Objects;

/// <summary>
/// The original editor's scatter presets as the first brushes (docs/remake/map-editor.md §4.2): <c>scripts\editor\scatter.lua</c>
/// of the converted installation run once in a recording state (lua.md §6.2) against the <c>editor</c> table
/// (<see cref="ScatterLibrary"/>), as the original runs it when its Scatter mode is chosen (<c>RefillElementList</c> S 00608160).
/// Each preset becomes a brush of the form <see cref="BrushForm.Scatter"/> with the id <c>original.&lt;name&gt;</c>: its elements in
/// order, then its patterns, each with its weight.
/// </summary>
[ModApi(Since = "0.3")]
public static class ScatterPresets
{
    /// <summary>
    /// The script in the virtual file system.
    /// </summary>
    public const string File = "game/scripts/editor/scatter.lua";

    /// <summary>
    /// The presets of the installation's script; none when it has none.
    /// </summary>
    public static List<Brush> Read(VirtualFileSystem vfs, Registry registry, Action<string> log)
    {
        if (vfs.Find(File) is not { } entry) return [];
        return Read(vfs.ReadAllBytes(entry), registry, log);
    }

    /// <summary>
    /// The presets a script records.
    /// </summary>
    /// <param name="latin1">the converted Lua chunk</param>
    /// <param name="registry">the registry the names are looked up in</param>
    /// <param name="log">where errors and names without an entry go</param>
    public static List<Brush> Read(ReadOnlySpan<byte> latin1, Registry registry, Action<string> log)
    {
        var library = new ScatterLibrary(registry);
        using (var lua = LuaState.Create(LuaContext.Recording, LuaProfile.Original, null, log))
        {
            lua.Install(library);
            var r = lua.RunChunk(latin1, "scatter.lua");
            if (!r.Ok && r.Error is { } e) log(e);
        }
        if (library.Unknown.Count > 0)
            log($"core.mapeditor: scatter.lua names {string.Join(", ", library.Unknown.Select(n => $"'{n}'"))}, which no entry has (the original's id −1, which its scatter never places; left out)");
        return library.Presets.Select(p =>
        {
            var b = new Brush("original." + p.Name.ToLowerInvariant(), p.Name, BrushSource.Original) { Form = BrushForm.Scatter, Size = p.Size };
            b.Entries.AddRange(p.Elements.Concat(p.Patterns).Select(x => new BrushEntry(x.Entry.Kind.Name, x.Entry.Key, x.Weight)));
            return b;
        }).ToList();
    }
}

/// <summary>
/// A scatter preset as the script records it (<c>ai::editor::EditorSetting</c>, map-editor-devtools.md §2.4): its name, its
/// elements and patterns with their weights, its size.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ScatterPreset(string name)
{
    public string Name { get; } = name;
    public List<(RegistryEntry Entry, float Weight)> Elements { get; } = new();
    public List<(RegistryEntry Entry, float Weight)> Patterns { get; } = new();

    /// <summary>
    /// <c>EditorSetting.size</c>, 7 at first (S 00605c60).
    /// </summary>
    public int Size { get; set; } = Brush.DefaultSize;
}

/// <summary>
/// The scatter half of the original's <c>editor</c> table (map-editor-devtools.md §3.8; <c>Lua_editor_*</c> S 0060a080..0060a280),
/// recording the presets a script makes. A name is looked up as <c>PropertiesDb::FindIdByNameAnyTable</c> S 00546100 does: the
/// first entry with that display name in the order building, deposit, good, pattern, remains, doodad, animal, sound, ai,
/// harbour, tribe, sacrifice, spawn point. A name no entry has gives the original's id −1, which its scatter can never place;
/// the remake leaves it out and lists it (<see cref="Unknown"/>; the shipped script names <c>stone05</c> .. <c>stone08</c>, which
/// no doodad has). The paste functions (<c>paste_*</c>, for <c>copypaste.lua</c>) are not part of this
/// table.
/// </summary>
[LuaLibrary("editor")]
public sealed class ScatterLibrary : LuaLibrary
{
    static readonly string[] NameOrder =
    [
        BaseKinds.Building, BaseKinds.Deposit, BaseKinds.Good, BaseKinds.Pattern, BaseKinds.Remains, BaseKinds.Doodad,
        BaseKinds.Animal, BaseKinds.Sound, BaseKinds.AiProfile, BaseKinds.Harbour, BaseKinds.Tribe, BaseKinds.Sacrifice,
        BaseKinds.SpawnPointType,
    ];

    readonly Registry registry;

    public ScatterLibrary(Registry registry) => this.registry = registry;

    /// <summary>
    /// The presets in the order they were made.
    /// </summary>
    public List<ScatterPreset> Presets { get; } = new();

    /// <summary>
    /// <c>editor.scatter_addElement(preset, elementName, weight)</c> S 00609e80: the preset found or made (name without case),
    /// the element appended unless its id is listed already.
    /// </summary>
    [LuaFunction("scatter_addElement", Class = BindingClass.Ui)]
    public LuaResult AddElement(LuaArgs a)
    {
        Add(Preset(a.String(0)).Elements, a.String(1), a.Float(2));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>editor.scatter_addPattern(preset, patternName, weight)</c> S 00609f20: the same for the pattern list.
    /// </summary>
    [LuaFunction("scatter_addPattern", Class = BindingClass.Ui)]
    public LuaResult AddPattern(LuaArgs a)
    {
        Add(Preset(a.String(0)).Patterns, a.String(1), a.Float(2));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>editor.scatter_removeElement(preset, elementName)</c> S 00609fd0: the first element with that id erased (the preset made
    /// when missing).
    /// </summary>
    [LuaFunction("scatter_removeElement", Class = BindingClass.Ui)]
    public LuaResult RemoveElement(LuaArgs a)
    {
        var p = Preset(a.String(0));
        if (Find(a.String(1)) is { } e && p.Elements.FindIndex(x => x.Entry == e) is var i and >= 0) p.Elements.RemoveAt(i);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>editor.scatter_setSize(preset, size)</c>: the preset's size (an integer).
    /// </summary>
    [LuaFunction("scatter_setSize", Class = BindingClass.Ui)]
    public LuaResult SetSize(LuaArgs a)
    {
        Preset(a.String(0)).Size = a.Int(1);
        return LuaResult.None;
    }

    // FindOrCreateSetting S 00609ce0: by name without case; a new one has size 7
    ScatterPreset Preset(string name)
    {
        var p = Presets.Find(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (p is null) Presets.Add(p = new ScatterPreset(name));
        return p;
    }

    /// <summary>
    /// The names the script used that no entry has, in the order first used (left out of the presets).
    /// </summary>
    public List<string> Unknown { get; } = new();

    void Add(List<(RegistryEntry Entry, float Weight)> list, string name, float weight)
    {
        if (Find(name) is not { } e)
        {
            if (!Unknown.Contains(name)) Unknown.Add(name);
            return;
        }
        if (!list.Exists(x => x.Entry == e)) list.Add((e, weight));
    }

    RegistryEntry? Find(string name)
    {
        foreach (var kind in NameOrder)
        {
            if (!registry.TryGetKind(kind, out _)) continue;
            foreach (var e in registry.Entries(kind))
                if (DisplayName(e.Definition) == name) return e;
        }
        return null;
    }

    // the display name of the original's property records (each table's name field)
    static string? DisplayName(Def d) => d switch
    {
        BuildingDef x => x.Name, DepositDef x => x.Name, GoodDef x => x.Name, PatternDef x => x.Name, RemainsDef x => x.Name,
        DoodadDef x => x.Name, AnimalDef x => x.Name, SoundDef x => x.Name, AiProfileDef x => x.Name, HarbourDef x => x.Name,
        TribeDef x => x.Name, SacrificeDef x => x.Name, SpawnPointTypeDef x => x.Name, _ => null,
    };
}
