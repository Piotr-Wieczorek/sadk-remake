using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// A mod in "Mods of this map" (<see cref="ModsPlan.Rows"/>).
/// </summary>
/// <param name="Id">the mod</param>
/// <param name="Title">its title, or its id when nobody has it</param>
/// <param name="Use">what the map does with it</param>
/// <param name="Accepts">the versions the map accepts, when it uses it</param>
/// <param name="ContentHash">the one content the map accepts, empty for any</param>
/// <param name="Installed">the player's own, null when it is not installed</param>
/// <param name="Copy">the copy in the package, null without one</param>
/// <param name="Loaded">it is in the player's loaded set</param>
/// <param name="Uses">how many things of it are on the map</param>
[ModApi(Since = "0.3")]
public sealed record ModRow(string Id, string Title, MapModUse Use, VersionRange Accepts, string ContentHash, ModSource? Installed, ModSource? Copy,
    bool Loaded, int Uses)
{
    /// <summary>
    /// Whether its author lets it be passed on (<see cref="ModManifest.Transfer"/>: only <c>allowed</c> does; <c>manual</c> sends players to the
    /// place it comes from).
    /// </summary>
    public bool MayPassOn => (Installed ?? Copy)?.Manifest.Transfer == "allowed";

    /// <summary>
    /// Whether the map can carry it: a copy lies in the package already, or the installed one may be passed on.
    /// </summary>
    public bool CanCarry => Copy is not null || Installed is not null && MayPassOn;

    /// <summary>
    /// The map uses content of it and neither carries nor requires it.
    /// </summary>
    public bool Offered => Use == MapModUse.None && Uses > 0;

    /// <summary>
    /// The version the map was made with: the copy's, else the installed one's.
    /// </summary>
    public SemVer? Version => Use == MapModUse.Carried ? (Copy ?? Installed)?.Manifest.Version : (Installed ?? Copy)?.Manifest.Version;
}

/// <summary>
/// The choices of "Mods of this map" (docs/remake/map-editor.md §6.1) before they are applied: the mods the map carries or requires, the
/// player's loaded ones and those whose content is on the map, each not used, carried or required. The window is
/// <see cref="ModsDialog"/>; nothing here needs a screen.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ModsPlan
{
    readonly InstalledMods installed;
    readonly IReadOnlyList<MapContentRow> uses;

    /// <param name="mods">the map's mods now</param>
    /// <param name="installed">the player's</param>
    /// <param name="uses">the mods' content on the map (<see cref="ModUses.Of"/>)</param>
    public ModsPlan(MapMods mods, InstalledMods installed, IReadOnlyList<MapContentRow> uses)
    {
        this.installed = installed;
        this.uses = uses;
        Result = mods;
    }

    /// <summary>
    /// The map's mods as chosen.
    /// </summary>
    public MapMods Result { get; private set; }

    /// <summary>
    /// The mods whose copy was packed from the player's installed ones: the author's own code, which nobody asks them about.
    /// </summary>
    public IReadOnlyCollection<string> Packed => packed;

    readonly HashSet<string> packed = new(StringComparer.Ordinal);

    // the player's own mods: not the base game, not one received for a match
    ModSource? Own(string id) => installed.Catalog.Find(id) is { Origin: ModOrigin.Player or ModOrigin.Development } mod ? mod : null;

    /// <summary>
    /// The rows: those the map has, then those whose content it uses, then the others by title. The map's own textures and sounds
    /// (<see cref="Content.OwnContent"/>) are no row: they are made and removed in the object list.
    /// </summary>
    public IReadOnlyList<ModRow> Rows =>
        Result.Brings.Mods.Select(m => m.Source.Id).Concat(Result.Rows.Select(r => r.Id)).Concat(uses.Select(u => u.Mod))
            .Concat(installed.Enabled.Where(id => Own(id) is not null)).Distinct(StringComparer.Ordinal).Where(id => !Content.OwnContent.IsOwnId(id)).Select(Row)
            .OrderBy(r => r.Use == MapModUse.None).ThenBy(r => !r.Offered).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.Id, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The row of a mod.
    /// </summary>
    public ModRow Row(string id)
    {
        var copy = Result.Carried(id)?.Source;
        var own = Own(id);
        return new ModRow(id, (copy ?? own)?.Manifest.Title ?? id, Result.UseOf(id), Result.RangeOf(id), Result.Rows.FirstOrDefault(r => r.Id == id)?.ContentHash ?? "",
            own, copy, installed.Enabled.Contains(id), uses.Where(u => u.Mod == id).Sum(u => u.Count));
    }

    /// <summary>
    /// The versions accepted at first: the one the map is made with and every later one that does not break it.
    /// </summary>
    public static VersionRange FirstRange(SemVer version) => VersionRange.Parse("^" + version);

    /// <summary>
    /// Chooses what the map does with a mod. A mod that must not be passed on is required where a copy was asked for, and the mods a
    /// carried one requires come with it. Returns the mods that came along.
    /// </summary>
    public IReadOnlyList<string> Choose(string id, MapModUse use)
    {
        var along = new List<string>();
        Set(id, use, along);
        return along;
    }

    void Set(string id, MapModUse use, List<string> along)
    {
        var row = Row(id);
        if (use == MapModUse.Carried && !row.CanCarry) use = MapModUse.Required;
        if (use == row.Use) return;
        if (use == MapModUse.None)
        {
            Result = Result.Drop(id);
            packed.Remove(id);
            return;
        }
        if (row.Version is not { } version) return;
        var range = row.Use == MapModUse.None ? FirstRange(version) : row.Accepts;
        if (use == MapModUse.Required)
        {
            Result = Result.Require(id, range);
            packed.Remove(id);
            return;
        }
        if (row.Installed is not { } mod) return;
        Result = Result.Carry(mod, range);
        packed.Add(id);
        CarryAlong(mod, along);
    }

    // the mods a carried one requires that the player has and the map does not use yet come with it
    void CarryAlong(ModSource mod, List<string> along)
    {
        foreach (var d in mod.Manifest.Dependencies.Where(d => d.Kind == DependencyKind.Requires))
            if (Own(d.Id) is not null && Result.UseOf(d.Id) == MapModUse.None)
            {
                along.Add(d.Id);
                Set(d.Id, MapModUse.Carried, along);
            }
    }

    /// <summary>
    /// A mod's zip read for "Add from file…": its manifest from <c>mod.xml</c> at the top of the zip, as an installed zip mod has
    /// it, and its files kept in memory. An <c>InvalidDataException</c>, <c>IOException</c> or <c>FormatException</c> when it
    /// is no mod's zip.
    /// </summary>
    /// <param name="name">the file, for messages</param>
    /// <param name="zip">its bytes</param>
    public static ModSource ReadFile(string name, byte[] zip)
    {
        string label = $"file:{Path.GetFileName(name)}";
        using (var layer = new ZipLayer(label, zip))
        {
            if (!layer.TryGet("mod.xml", out var xml)) throw new InvalidDataException("no mod.xml at the top of the zip");
            var manifest = ModManifest.Parse(System.Text.Encoding.UTF8.GetString(layer.ReadAllBytes(xml)).TrimStart('\uFEFF'), $"{name}/mod.xml");
            return new ModSource { Manifest = manifest, Origin = ModOrigin.Map, Location = name, Files = () => new ZipLayer(label, zip) };
        }
    }

    /// <summary>
    /// "Add from file…" (docs/remake/map-editor.md §6.1): a mod the author has only as a zip (<see cref="ReadFile"/>) comes with
    /// the map, and while the map is edited it is loaded for the map alone, as every copy a map carries, without being installed
    /// and without a change to the player's mods. An installed mod of its id is used instead only in the zip's own version
    /// (<c>=</c> its version, as a copy without a row of its own). Its code counts as the author's own (<see cref="Packed"/>): the
    /// author chose the file. The mods it requires that the author has installed and may pass on come with it, as with an
    /// installed mod chosen to come with the map. Returns those.
    /// </summary>
    public IReadOnlyList<string> AddFile(ModSource mod)
    {
        var along = new List<string>();
        Result = Result.Carry(mod, VersionRange.Parse("=" + mod.Manifest.Version));
        packed.Add(mod.Id);
        CarryAlong(mod, along);
        return along;
    }

    /// <summary>
    /// The player's installed version in place of the copy in the package.
    /// </summary>
    public void TakeInstalled(string id)
    {
        if (Row(id) is not { Copy: not null, Installed: { } mod, MayPassOn: true }) return;
        Result = Result.Carry(mod, FirstRange(mod.Manifest.Version));
        packed.Add(id);
    }

    /// <summary>
    /// Whether the installed mod differs from the copy in the package, so it can be taken instead.
    /// </summary>
    public bool OtherInstalled(string id) => Row(id) is { Copy: { } copy, Installed: { } mod, MayPassOn: true } && !Equal(copy, mod);

    static bool Equal(ModSource copy, ModSource mod) =>
        copy.Manifest.Version.Equals(mod.Manifest.Version) && copy.ContentHash == mod.ContentHash && ModPack.Pack(copy).AsSpan().SequenceEqual(ModPack.Pack(mod));

    /// <summary>
    /// The versions of a mod the map accepts.
    /// </summary>
    /// <param name="id">the mod</param>
    /// <param name="range">the versions</param>
    /// <param name="exact">only the content the player has of it (a required mod)</param>
    public void Accept(string id, VersionRange range, bool exact = false) =>
        Result = Result.Accept(id, range, exact && Result.UseOf(id) == MapModUse.Required ? Own(id)?.ContentHash ?? "" : "");

    /// <summary>
    /// The choices of accepted versions for a mod of a version: those of its first range, the same minor version, it alone, it and every
    /// later one.
    /// </summary>
    public static IReadOnlyList<VersionRange> RangesOf(SemVer version) =>
        Operators.Select(op => VersionRange.Parse(op + version)).ToList();

    static readonly string[] Operators = ["^", "~", "=", ">="];
}
