using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using Core.MapEditor.Objects;

namespace Core.MapEditor.Shaping;

/// <summary>
/// What a copy's heights do where it is put down (docs/remake/map-editor.md §4.3, Copy: Height); the original's
/// <c>EditorListItem.heightMode</c> (map-editor-devtools.md §2.4: 0 leave, 2 add, 3 subtract, any other set).
/// </summary>
[ModApi(Since = "0.3")]
public enum HeightPaste
{
    /// <summary>0: the heights are not copied.</summary>
    Off,

    /// <summary>1 (any value but 0, 2, 3): the copied heights as they are ("Copy"; the maintainer's tester, 2026-12-11).</summary>
    Copy,

    /// <summary>2: the copied heights added to the ground where it is put down.</summary>
    Add,

    /// <summary>3: the copied heights taken away from the ground where it is put down.</summary>
    Subtract,
}

/// <summary>
/// A type a copy holds (<see cref="MapCopy.Contents"/>): its section (<see cref="ObjectSection.Id"/>), its registry entry and how
/// often it is there (cells; vertices for the doodads).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct CopyContent(string Section, RegistryEntry Entry, int Count);

/// <summary>
/// What a copy puts down (docs/remake/map-editor.md §4.3, Copy), the original's paste preset (<c>ai::editor::EditorListItem</c>,
/// 0x28 bytes, map-editor-devtools.md §2.4: <c>usePattern</c>, <c>useDeposit</c>, <c>useAnimal</c>, <c>useBuilding</c>,
/// <c>useDoodad</c>, <c>useAmbient</c>, <c>invertX</c>, <c>invertY</c>, <c>heightMode</c>). Each section of the object list that copies
/// (<see cref="ObjectSection.CopyText"/>) is switched on or off (<see cref="Uses"/>); the original's flags are the switches of
/// core.mapeditor's sections. The remake splits the doodads into blocking and other ones and adds the ground resources, the animal
/// caves, the ships, the chests and every mod's section.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class PasteOptions
{
    /// <summary>The preset's name (compared without case), or empty for the mode's own options.</summary>
    public string Name { get; set; } = "";

    /// <summary><c>usePattern</c>: the cells' ground patterns (textures).</summary>
    public bool Patterns { get => Uses(TextureSection.SectionId); set => Use(TextureSection.SectionId, value); }

    /// <summary><c>useDeposit</c>: the cells' deposits.</summary>
    public bool Deposits { get => Uses(DepositSection.SectionId); set => Use(DepositSection.SectionId, value); }

    /// <summary><c>useAnimal</c>: the cells' first animals.</summary>
    public bool Animals { get => Uses(AnimalSection.SectionId); set => Use(AnimalSection.SectionId, value); }

    /// <summary><c>useDoodad</c> for the doodads that do not block.</summary>
    public bool Doodads { get => Uses(DoodadSection.SectionId); set => Use(DoodadSection.SectionId, value); }

    /// <summary><c>useDoodad</c> for the blocking doodads (the remake's split).</summary>
    public bool BlockingDoodads { get => Uses(DoodadSection.BlockingId); set => Use(DoodadSection.BlockingId, value); }

    /// <summary>The cells' ground resources (the remake's: the original's copy keeps none).</summary>
    public bool Resources { get => Uses(ResourceSection.SectionId); set => Use(ResourceSection.SectionId, value); }

    /// <summary><c>useAmbient</c>: the cells' ambient sounds.</summary>
    public bool Ambients { get => Uses(AmbientSection.SectionId); set => Use(AmbientSection.SectionId, value); }

    /// <summary>The cells' animal caves (spawn points of animals; the remake's).</summary>
    public bool Caves { get => Uses(SpawnSection.CavesId); set => Use(SpawnSection.CavesId, value); }

    /// <summary>
    /// The cliffs drawn between the copied cells (the remake's Cliff mode, docs/remake/map-editor.md §4.3; <see cref="MapCopy.Edges"/>):
    /// put down between the cells they land on; with <see cref="Replace"/> those cells lose their own first. Not one of the layers of
    /// "What is copied" (the original's presets know no cliffs and leave it as it is).
    /// </summary>
    public bool Cliffs { get; set; } = true;

    /// <summary><c>invertX</c>: turned over from left to right.</summary>
    public bool FlipX { get; set; }

    /// <summary><c>invertY</c>: turned over from top to bottom.</summary>
    public bool FlipY { get; set; }

    /// <summary><c>heightMode</c>.</summary>
    public HeightPaste Height { get; set; } = HeightPaste.Copy;

    /// <summary>
    /// Whether the paste replaces what is there (the remake's; the maintainer's tester, 2026-12-11): the target's objects of every
    /// layer the paste puts down and of every type not switched off (<see cref="Skipped"/>) are taken away first, so the target
    /// holds what the source holds, and what the source does not have is gone. Off (at first), the paste only adds, where the
    /// target is free, as the original's does.
    /// </summary>
    public bool Replace { get; set; }

    /// <summary>
    /// The types left out of their layers (<see cref="SkipKey"/>): a layer puts down only the types it takes (the remake's; the
    /// maintainer's tester, 2026-12-11: a very fine choice of what is copied over). Kept while the editor runs, across copies and
    /// presets, so a type switched off stays off for the next copy.
    /// </summary>
    public HashSet<string> Skipped { get; private set; } = new(StringComparer.Ordinal);

    // the sections switched otherwise than OnAtFirst, by their id
    Dictionary<string, bool> switches = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether a section that is not switched (<see cref="Use"/>) is put down: on for the mode's own options, off for a preset of
    /// <c>copypaste.lua</c> (<see cref="Preset"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool OnAtFirst { get; set; } = true;

    /// <summary>
    /// Whether a section's objects are put down (<see cref="ObjectSection.Id"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool Uses(string section) => switches.TryGetValue(section, out bool on) ? on : OnAtFirst;

    /// <summary>
    /// Switches a section on or off.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Use(string section, bool on) => switches[section] = on;

    /// <summary>
    /// Whether a type is taken (not <see cref="Skipped"/>); its section decides on its own.
    /// </summary>
    public bool Takes(RegistryEntry type) => !Skipped.Contains(SkipKey(type));

    /// <summary>
    /// Takes a type again or leaves it out.
    /// </summary>
    public void Take(RegistryEntry type, bool on)
    {
        if (on) Skipped.Remove(SkipKey(type));
        else Skipped.Add(SkipKey(type));
    }

    /// <summary>
    /// Whether a type of a section is put down: the section is on and the type is taken.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool Puts(string section, RegistryEntry type) => Uses(section) && Takes(type);

    /// <summary>
    /// A type's key in <see cref="Skipped"/>: its registry kind and key.
    /// </summary>
    public static string SkipKey(RegistryEntry type) => $"{type.Kind.Name}:{type.Key}";

    /// <summary>
    /// The options of a preset of <c>copypaste.lua</c>: everything off and the heights left, as
    /// <c>nMenu::Debug::FindOrAddPasteSetting</c> S 00608f50 makes a preset, until the script's calls set them.
    /// </summary>
    public static PasteOptions Preset(string name) => new() { Name = name, OnAtFirst = false, Height = HeightPaste.Off };

    /// <summary>
    /// A copy of the options.
    /// </summary>
    public PasteOptions Clone()
    {
        var c = (PasteOptions)MemberwiseClone();
        c.Skipped = new HashSet<string>(Skipped, StringComparer.Ordinal);
        c.switches = new Dictionary<string, bool>(switches, StringComparer.Ordinal);
        return c;
    }

    /// <summary>
    /// The original's <c>heightMode</c> as the paste reads it (<c>MapEditor_PasteCell</c> S 00601300): 0 off, 2 add, 3 subtract,
    /// any other value sets the heights.
    /// </summary>
    public static HeightPaste HeightOf(int mode) => mode switch
    {
        0 => HeightPaste.Off,
        2 => HeightPaste.Add,
        3 => HeightPaste.Subtract,
        _ => HeightPaste.Copy,
    };
}

/// <summary>
/// The original editor's paste presets (docs/remake/map-editor.md §4.3, Copy: the original's copy and paste presets come first):
/// <c>scripts\editor\copypaste.lua</c> of the converted installation run once in a recording state against the <c>editor</c>
/// table's paste functions (<see cref="PasteLibrary"/>), as the original runs it when its CopyPaste mode is chosen
/// (<c>RefillElementList</c> S 00608160). The shipped script makes <c>Height</c>, <c>HeightAdd</c>, <c>HeightSub</c>,
/// <c>Doodads</c> and <c>Deposit</c>.
/// </summary>
[ModApi(Since = "0.3")]
public static class PastePresets
{
    /// <summary>
    /// The script in the virtual file system.
    /// </summary>
    public const string File = "game/scripts/editor/copypaste.lua";

    /// <summary>
    /// The presets of the installation's script; none when it has none.
    /// </summary>
    public static List<PasteOptions> Read(VirtualFileSystem vfs, Action<string> log) =>
        vfs.Find(File) is { } entry ? Read(vfs.ReadAllBytes(entry), log) : [];

    /// <summary>
    /// The presets a script records, in the order they were made.
    /// </summary>
    /// <param name="latin1">the converted Lua chunk</param>
    /// <param name="log">where errors go</param>
    public static List<PasteOptions> Read(ReadOnlySpan<byte> latin1, Action<string> log)
    {
        var library = new PasteLibrary();
        using (var lua = LuaState.Create(LuaContext.Recording, LuaProfile.Original, null, log))
        {
            lua.Install(library);
            var r = lua.RunChunk(latin1, "copypaste.lua");
            if (!r.Ok && r.Error is { } e) log(e);
        }
        return library.Presets;
    }
}

/// <summary>
/// The paste half of the original's <c>editor</c> table (map-editor-devtools.md §3.8; <c>Lua_editor_paste_*</c> S 006098d0 ..
/// S 00609b50): each call finds the preset by its name without case or makes it (<c>FindOrAddPasteSetting</c> S 00608f50,
/// everything off) and sets one option. <c>paste_useDoodad</c> sets both kinds of doodads.
/// </summary>
[LuaLibrary("editor")]
public sealed class PasteLibrary : LuaLibrary
{
    /// <summary>
    /// The presets in the order they were made.
    /// </summary>
    public List<PasteOptions> Presets { get; } = new();

    PasteOptions Preset(string name)
    {
        foreach (var p in Presets)
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
        var made = PasteOptions.Preset(name);
        Presets.Add(made);
        return made;
    }

    LuaResult Set(LuaArgs a, Action<PasteOptions, bool> set)
    {
        set(Preset(a.String(0)), a.Int(1) != 0);
        return LuaResult.None;
    }

    /// <summary><c>editor.paste_usePattern(preset, flag)</c> S 006098d0.</summary>
    [LuaFunction("paste_usePattern", Class = BindingClass.Ui)]
    public LuaResult UsePattern(LuaArgs a) => Set(a, (p, on) => p.Patterns = on);

    /// <summary><c>editor.paste_useDeposit(preset, flag)</c> S 00609920.</summary>
    [LuaFunction("paste_useDeposit", Class = BindingClass.Ui)]
    public LuaResult UseDeposit(LuaArgs a) => Set(a, (p, on) => p.Deposits = on);

    /// <summary><c>editor.paste_useAnimal(preset, flag)</c> S 00609970.</summary>
    [LuaFunction("paste_useAnimal", Class = BindingClass.Ui)]
    public LuaResult UseAnimal(LuaArgs a) => Set(a, (p, on) => p.Animals = on);

    /// <summary><c>editor.paste_useBuilding(preset, flag)</c> S 006099c0.</summary>
    [LuaFunction("paste_useBuilding", Class = BindingClass.Ui)]
    public LuaResult UseBuilding(LuaArgs a) => Set(a, (p, on) => p.Buildings = on);

    /// <summary><c>editor.paste_useDoodad(preset, flag)</c> S 00609a10.</summary>
    [LuaFunction("paste_useDoodad", Class = BindingClass.Ui)]
    public LuaResult UseDoodad(LuaArgs a) => Set(a, (p, on) => p.Doodads = p.BlockingDoodads = on);

    /// <summary><c>editor.paste_useAmbient(preset, flag)</c> S 00609a60.</summary>
    [LuaFunction("paste_useAmbient", Class = BindingClass.Ui)]
    public LuaResult UseAmbient(LuaArgs a) => Set(a, (p, on) => p.Ambients = on);

    /// <summary><c>editor.paste_invertX(preset, flag)</c> S 00609ab0.</summary>
    [LuaFunction("paste_invertX", Class = BindingClass.Ui)]
    public LuaResult InvertX(LuaArgs a) => Set(a, (p, on) => p.FlipX = on);

    /// <summary><c>editor.paste_invertY(preset, flag)</c> S 00609b00.</summary>
    [LuaFunction("paste_invertY", Class = BindingClass.Ui)]
    public LuaResult InvertY(LuaArgs a) => Set(a, (p, on) => p.FlipY = on);

    /// <summary><c>editor.paste_heightMode(preset, mode)</c> S 00609b50.</summary>
    [LuaFunction("paste_heightMode", Class = BindingClass.Ui)]
    public LuaResult HeightMode(LuaArgs a)
    {
        Preset(a.String(0)).Height = PasteOptions.HeightOf(a.Int(1));
        return LuaResult.None;
    }
}

/// <summary>
/// The kept copies (docs/remake/map-editor.md §4.3, Copy: a copy kept under a name and taken up again later): one file per copy
/// (<see cref="MapCopy.ToXml"/>) in the user folder's <c>mapeditor/copies</c>, and the original editor's copy buffer
/// <c>copypaste.dat</c> (<see cref="MapCopy.FromCopyPasteDat"/>) first when the installation or the user folder holds one (the
/// original writes it at every copy, beside its executable, S 006015f0; the installation ships none).
/// </summary>
[ModApi(Since = "0.3")]
public static class KeptCopies
{
    /// <summary>
    /// The folder of the kept copies.
    /// </summary>
    public static string Folder => Path.Combine(UserData.Root, "mapeditor", "copies");

    /// <summary>
    /// The kept copies: the original's buffer first when there is one, then the user's by name.
    /// </summary>
    public static List<MapCopy> Read(VirtualFileSystem vfs, Sadk.Engine.Registry.Registry registry, Action<string> log)
    {
        var copies = new List<MapCopy>();
        byte[]? dat = vfs.Find("copypaste.dat") is { } e ? vfs.ReadAllBytes(e) : null;
        string userDat = Path.Combine(UserData.Root, "mapeditor", "copypaste.dat");
        if (dat is null && System.IO.File.Exists(userDat)) dat = System.IO.File.ReadAllBytes(userDat);
        if (dat is not null && MapCopy.FromCopyPasteDat(dat, registry, "copypaste.dat") is { } original) copies.Add(original);
        if (!Directory.Exists(Folder)) return copies;
        foreach (var file in Directory.GetFiles(Folder, "*.xml").Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                copies.Add(MapCopy.FromXml(XElement.Load(file), registry));
            }
            catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
            {
                log($"core.mapeditor: kept copy {Path.GetFileName(file)} not read: {ex.Message}");
            }
        }
        return copies;
    }

    /// <summary>
    /// Keeps a copy under its name (a file named after it; one of the same name is replaced).
    /// </summary>
    public static void Keep(MapCopy copy)
    {
        Directory.CreateDirectory(Folder);
        string safe = string.Concat(copy.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        copy.ToXml().Save(Path.Combine(Folder, (safe.Length == 0 ? "copy" : safe) + ".xml"));
    }
}
