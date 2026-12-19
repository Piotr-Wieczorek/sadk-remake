using System.IO.Compression;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// The Original format's rules that are data (<c>mapeditor/original.xml</c>, every layer's file read, the lowest first):
/// DnG-AdK-Mapedit's limits, whose reasons it does not give.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record OriginalRules
{
    /// <summary>
    /// The data file in the virtual file system.
    /// </summary>
    public const string File = "mapeditor/original.xml";

    /// <summary>
    /// The longest map name (0: no limit).
    /// </summary>
    public int NameMaxLength { get; init; }

    /// <summary>
    /// The ground resource a map should hold more cells of than of <see cref="LessResource"/> (registry keys of goods; null: no
    /// rule).
    /// </summary>
    public string? MoreResource { get; init; }

    public string? LessResource { get; init; }

    /// <summary>
    /// Reads every layer's file.
    /// </summary>
    public static OriginalRules Read(VirtualFileSystem vfs)
    {
        var rules = new OriginalRules();
        foreach (var entry in vfs.FindAll(File))
        {
            try
            {
                using var s = vfs.Open(entry);
                rules = rules.With(XDocument.Load(s).Root);
            }
            catch (Exception e) when (e is IOException or System.Xml.XmlException or FormatException)
            {
                Godot.GD.PushWarning($"core.mapeditor: {File}: {e.Message}");
            }
        }
        return rules;
    }

    /// <summary>
    /// The rules with a file's values over them.
    /// </summary>
    public OriginalRules With(XElement? root)
    {
        if (root is null) return this;
        var r = this;
        if (root.Element("Name") is { } name && (int?)name.Attribute("maxLength") is { } max) r = r with { NameMaxLength = max };
        if (root.Element("Resources") is { } res && (string?)res.Attribute("more") is { } more && (string?)res.Attribute("than") is { } than)
            r = r with { MoreResource = more, LessResource = than };
        return r;
    }
}

/// <summary>
/// Check map's rules of the Original format (docs/remake/map-editor.md §6.4): what the original's loader needs of a map file, run
/// only when the map is in the Original format (<see cref="MapCheck.Format"/>). The rules are map-format.md §7's cross-section
/// rules and what DnG-AdK-Mapedit found:
/// <list type="bullet">
/// <item><description><b>The name</b> (X2): MapInfo's name is the file's base name (Save sets it, <see cref="MapPackages.Build"/>);
/// the original asks for the environment by the name cut before its last <c>.</c> (<c>LoadMapEnvData</c> S 00685580), so a name
/// with a dot loses its <c>.bin</c>; DnG-AdK-Mapedit's longest name (<see cref="OriginalRules.NameMaxLength"/>).</description></item>
/// <item><description><b>The identity</b> (X18): a valid UUID, no other map's (the original matches maps by it,
/// <c>GameFile_FindMapByGuidAnyType</c> S 005ac2f0).</description></item>
/// <item><description><b>The map info</b> (X17): version 15 (what <c>S2mWriter</c> writes) with the starting goods and the sacrifices
/// of every tribe written out: the original fills them in at load only for older versions (<c>MapInfo::Reset</c> S 0052b8d0), so a
/// tribe without them starts with an empty store and an empty temple.</description></item>
/// <item><description><b>The colours</b>: every player's colour index one of the original's eight (<c>g_PlayerColors</c> S 0087ead8
/// has eight entries; the remake's palette has more, <see cref="Core.Game.Rendering.PlayerPalette"/>, and a colour past them would
/// be read past the table's end).</description></item>
/// <item><description><b>The id counter</b> (X5): above every stored object's id, else the first objects of a match replace the
/// map's.</description></item>
/// <item><description><b>The cells' flags</b> (X9): the bits a texture sets (0x200 building ground, 0x10 mining ground, 0x20000 ship
/// ground, as <c>MapModifier_RefreshPatternBitsAll</c> S 00673050 derives them) as the textures say; nothing recomputes them at
/// load.</description></item>
/// <item><description><b>The entries</b> (X16): every property id the map stores is one of the base game's (a mod's texture or object
/// the original does not know; File, Set map format replaces them).</description></item>
/// <item><description><b>The preview</b>: Save writes <c>&lt;name&gt;.bmp</c> (the original crashes without it, DnG-AdK-Mapedit); a
/// folder of earlier original files without it is reported.</description></item>
/// <item><description><b>Where the files go</b>: the multiplayer lobby lists only <c>MP_</c> maps of <c>data\maps\freeGameMaps</c>
/// (<c>SelectMapDialog_AppendMapFiles</c> S 00459f40, <c>ServerList::CreateGameServer</c> S 0046aaa0); the environment is found only
/// below <c>data</c> (S 00685580), not in the documents folder's user maps.</description></item>
/// <item><description><b>Salt and gold</b>: DnG-AdK-Mapedit's rule of more salt than gold (<see cref="OriginalRules"/>).</description></item>
/// </list>
/// </summary>
[ModApi(Since = "0.3")]
public static class OriginalChecks
{
    public const string Id = "core.mapeditor.check.original";

    /// <summary>
    /// The rules read from the data (set when an editor opens; the defaults: none).
    /// </summary>
    public static OriginalRules Rules { get; set; } = new();

    internal static void Register(Sadk.Engine.Mods.Registrar to) =>
        to.Register(MapChecks.Registry, new MapCheck(Id, 500, Run) { Format = MapFormat.Original });

    /// <summary>
    /// Every rule over the map.
    /// </summary>
    public static IEnumerable<MapProblem> Run(MapCheckInput input) =>
        Name(input).Concat(Identity(input)).Concat(MapInfo(input)).Concat(Colours(input)).Concat(IdCounter(input)).Concat(CellFlags(input))
            .Concat(Entries(input)).Concat(Placement(input)).Concat(SaltAndGold(input));

    /// <summary>
    /// The name: one without a dot (the environment's lookup), within DnG-AdK-Mapedit's length.
    /// </summary>
    public static IEnumerable<MapProblem> Name(MapCheckInput input)
    {
        var name = input.Name ?? input.Map.Info.Name;
        if (name.LastIndexOf('.') is >= 0 and var dot)
            yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.namedot", name, name[..dot] + ".bin"), null);
        if (Rules.NameMaxLength > 0 && name.Length > Rules.NameMaxLength)
            yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.original.namelong", name, name.Length, Rules.NameMaxLength), null);
    }

    /// <summary>
    /// The identity: valid, and not another map's.
    /// </summary>
    public static IEnumerable<MapProblem> Identity(MapCheckInput input)
    {
        var info = input.Map.Info;
        if (!info.GuidValid || info.Guid.Length != 16 || info.Guid.All(b => b == 0))
        {
            yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.noguid"), null);
            yield break;
        }
        var id = new Guid(info.Guid);
        foreach (var (other, otherId) in input.OtherMaps)
            if (otherId == id && !string.Equals(other, input.Name, StringComparison.OrdinalIgnoreCase))
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.sameguid", other), null);
    }

    /// <summary>
    /// The map info: the starting goods and sacrifices of every tribe written out.
    /// </summary>
    public static IEnumerable<MapProblem> MapInfo(MapCheckInput input)
    {
        var info = input.Map.Info;
        foreach (var tribe in input.Registry.EntriesById(BaseKinds.Tribe).Where(e => e.Definition is TribeDef && MapFormats.InOriginal(e, input.Catalog)))
        {
            string name = ((TribeDef)tribe.Definition!).Name is { Length: > 0 } n ? n : tribe.Key;
            if (!info.InitialGoods.TryGetValue(tribe.Id, out var goods) || goods.Count == 0)
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.nogoods", name), null);
            if (!info.Sacrifices.TryGetValue(tribe.Id, out var sacrifices) || sacrifices.Count == 0)
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.nosacrifices", name), null);
        }
    }

    /// <summary>
    /// The colours: every player of a start position has one of the original's eight colour indices.
    /// </summary>
    public static IEnumerable<MapProblem> Colours(MapCheckInput input)
    {
        var m = input.Map;
        for (int k = 0; k < Math.Min(m.Info.Players.Length, m.Info.StartPositions.Count); k++)
            if (m.Info.Players[k].Colour is var colour && (colour < 0 || colour >= Core.Game.Rendering.PlayerPalette.OriginalCount))
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.colour", k + 1, colour + 1,
                    Core.Game.Rendering.PlayerPalette.OriginalCount), null);
    }

    /// <summary>
    /// The id counter above every stored object's id (deposits, animals, doodads, spawns, harbours, routes).
    /// </summary>
    public static IEnumerable<MapProblem> IdCounter(MapCheckInput input)
    {
        var m = input.Map;
        var ids = m.Deposits.Select(d => d.Id).Concat(m.Animals.Select(a => a.Id)).Concat(m.Doodads.SelectMany(l => l).Select(d => d.Id))
            .Concat(m.Spawns.Select(s => s.Id)).Concat(m.Harbors.Select(h => h.Id)).Concat(m.Routes.Select(r => r.Id))
            .OfType<long>().ToList();
        if (ids.Count > 0 && ids.Max() is var max && m.UidCounter <= max)
            yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.idcounter", m.UidCounter, max), null);
    }

    /// <summary>
    /// The bits a cell's texture sets, as the texture says (<see cref="Core.Game.Editing.GridBitPasses.RefreshPatternBits(Sadk.Engine.Simulation.MapPos)"/>: 0x200
    /// iff building ground and neither mining ground nor blocked, 0x10 iff mining ground, 0x20000 iff ship ground and neither
    /// building ground nor blocked); the cells that differ, counted, the first one shown.
    /// </summary>
    public static IEnumerable<MapProblem> CellFlags(MapCheckInput input)
    {
        var m = input.Map;
        uint buildable = GridBits.Buildable, mining = GridBits.Mining, ship = GridBits.ShipGround;
        int wrong = 0;
        MapPos? first = null;
        for (int i = 0; i < m.Patterns.Length && i < m.GridStates.Length; i++)
        {
            if (!input.Registry.TryGetById(BaseKinds.Pattern, m.Patterns[i], out var e) || e.Definition is not PatternDef p) continue;
            uint want = (p.ForBuilding && !p.ForMining && !p.Blocked ? buildable : 0) | (p.ForMining ? mining : 0)
                        | (p.ForShip && !p.ForBuilding && !p.Blocked ? ship : 0);
            if ((m.GridStates[i] & (buildable | mining | ship)) == want) continue;
            wrong++;
            first ??= new MapPos(i % m.Width, i / m.Width);
        }
        if (wrong > 0) yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.cellflags", wrong), first);
    }

    /// <summary>
    /// Every property id the map stores is the base game's: the textures, the ground resources, the deposits, doodads, animals,
    /// spawn points, ambient sounds and harbours, and the map info's tribes, goods and sacrifices (one problem per entry).
    /// </summary>
    public static IEnumerable<MapProblem> Entries(MapCheckInput input)
    {
        var m = input.Map;
        var found = new Dictionary<(string Kind, int Id), (int Count, MapPos? At)>();
        void Use(string kind, int id, MapPos? at)
        {
            var key = (kind, id);
            found[key] = found.TryGetValue(key, out var was) ? (was.Count + 1, was.At ?? at) : (1, at);
        }
        for (int i = 0; i < m.Patterns.Length; i++) Use(BaseKinds.Pattern, m.Patterns[i], new MapPos(i % m.Width, i / m.Width));
        for (int i = 0; i < m.GroundResources.Length; i++)
            if (m.GroundResources[i] is { Amount: > 0 } r) Use(BaseKinds.Good, r.Type, new MapPos(i % m.Width, i / m.Width));
        foreach (var d in m.Deposits) Use(BaseKinds.Deposit, d.PropertyId, MapDataLayers.Pos(d.Cell));
        foreach (var d in m.Doodads.SelectMany(l => l)) Use(BaseKinds.Doodad, d.PropertyId, MapDataLayers.DoodadCell(m, d));
        foreach (var a in m.Animals) Use(BaseKinds.Animal, a.PropertyId, MapDataLayers.Pos(a.Home));
        foreach (var s in m.Spawns) Use(BaseKinds.SpawnPointType, s.PropertyId, MapDataLayers.Pos(s.Cell));
        foreach (var a in m.Ambients) Use(BaseKinds.Sound, a.Type, MapDataLayers.Pos(a.Cell));
        foreach (var h in m.Harbors) Use(BaseKinds.Harbour, unchecked((int)h.PropertyId), MapDataLayers.Pos(h.Cell));
        foreach (var kind in new[] { BaseKinds.Tribe, BaseKinds.Good, BaseKinds.Sacrifice })
            foreach (var id in RemakeOnly.MapInfoReferences(m, kind)) Use(kind, id, null);
        foreach (var ((kind, id), (count, at)) in found)
        {
            if (!input.Registry.TryGetById(kind, id, out var e))
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.unknown", kind, $"{(uint)id:x8}", count), at);
            else if (!MapFormats.InOriginal(e, input.Catalog))
                yield return new MapProblem(ProblemLevel.Error, T("!core.mapeditor.check.original.modentry", kind, e.Key, e.Owner, count), at);
        }
    }

    /// <summary>
    /// Where the files go: the preview of earlier original files, the multiplayer lobby's <c>MP_</c> rule, an own environment's
    /// folder.
    /// </summary>
    public static IEnumerable<MapProblem> Placement(MapCheckInput input)
    {
        var name = input.Name ?? input.Map.Info.Name;
        if (name.Length > 0 && Directory.Exists(OriginalFiles.Folder(name)) && !System.IO.File.Exists(Path.Combine(OriginalFiles.Folder(name), name + ".bmp")))
            yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.original.nopreview", name), null);
        if (input.Map.Info.StartPositions.Count > 1 && !name.StartsWith("MP_", StringComparison.Ordinal))
            yield return new MapProblem(ProblemLevel.Note, T("!core.mapeditor.check.original.mpname", name), null);
        if (HasEnvironment(input.Package))
            yield return new MapProblem(ProblemLevel.Note, T("!core.mapeditor.check.original.environment", name), null);
    }

    static bool HasEnvironment(byte[]? package)
    {
        if (package is null) return false;
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        return zip.GetEntry("world/environment.xml") is not null;
    }

    /// <summary>
    /// DnG-AdK-Mapedit's rule: more cells of one ground resource than of another (<see cref="OriginalRules"/>).
    /// </summary>
    public static IEnumerable<MapProblem> SaltAndGold(MapCheckInput input)
    {
        if (Rules.MoreResource is not { } more || Rules.LessResource is not { } less) yield break;
        if (!input.Registry.TryGet(BaseKinds.Good, more, out var a) || !input.Registry.TryGet(BaseKinds.Good, less, out var b)) yield break;
        int moreCells = input.Map.GroundResources.Count(r => r.Amount > 0 && r.Type == a.Id);
        int lessCells = input.Map.GroundResources.Count(r => r.Amount > 0 && r.Type == b.Id);
        if (lessCells > 0 && moreCells <= lessCells)
            yield return new MapProblem(ProblemLevel.Warning, T("!core.mapeditor.check.original.resources", NameOf(a), moreCells, NameOf(b), lessCells), null);
    }

    static string NameOf(RegistryEntry good) => good.Definition is GoodDef { Name.Length: > 0 } g ? g.Name : good.Key;

    /// <summary>
    /// The other maps of a file system: every map package's name and identity, but the one at <paramref name="own"/>.
    /// </summary>
    public static List<(string Name, Guid Id)> OtherMaps(VirtualFileSystem vfs, string? own, string? skipLayer = null)
    {
        var maps = new List<(string, Guid)>();
        foreach (var e in vfs.Enumerate(AssetKinds.Map))
        {
            if (e.Layer.Name == skipLayer || string.Equals(e.Path, own, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (MapFormats.Manifest(vfs.ReadAllBytes(e)) is { } manifest && Guid.TryParse((string?)manifest.Attribute("id"), out var id))
                    maps.Add((Path.GetFileNameWithoutExtension(e.Path), id));
            }
            catch (Exception x) when (x is IOException or InvalidDataException or System.Xml.XmlException) { }
        }
        return maps;
    }

    static string T(string key, params object?[] args) => string.Format(Locale.Fetch(key), args);
}
