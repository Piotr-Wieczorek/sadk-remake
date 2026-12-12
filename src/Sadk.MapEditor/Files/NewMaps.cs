using System.Security.Cryptography;
using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor;

/// <summary>
/// File, New (docs/remake/map-editor.md §3): an empty map of a chosen size and ground. The original's editor has no New (it edits
/// the running world, map-editor-devtools.md §3.9); the map info of a new map is the original's defaults
/// (<c>NLogic::MapInfo::Reset</c> S 0052b8d0) with the starting goods and the sacrifices every tribe gives
/// (<c>ResetInitialGoodsFromTribes</c> S 0052b550, <c>ResetSacrificesFromTribes</c> S 0052bb40), since a version-15 map info must
/// carry both (map-format.md §4.2, §7 X17), and its own UUID (X18). Every height is the same, every cell has the ground's
/// pattern; the grid bits, the continents and the construction flags are derived as the editor derives them (the pattern bits
/// S 00673050, the water and cliff passes S 00672f30, the continents), so the new map is consistent before its first edit.
/// </summary>
[ModApi(Since = "0.3")]
public static class NewMaps
{
    /// <summary>
    /// The water level of a new map: the <c>ElevationMap</c>'s constructor default (map-format.md §4.5, [known]), which every
    /// shipped map stores.
    /// </summary>
    public const int WaterLevel = -100;

    /// <summary>
    /// The pattern the original's "Fill with gras" tool paints (<c>pattern_meadow</c> 0xBFE4E8E3, S 00601120): the ground a new map
    /// offers first when the registry has it.
    /// </summary>
    public const int MeadowPattern = unchecked((int)0xBFE4E8E3);

    /// <summary>
    /// The patterns a new map can be made of: every pattern of the registry, the original's meadow first when there is one, then
    /// by key.
    /// </summary>
    public static IReadOnlyList<RegistryEntry> Grounds(Registry registry) => registry.Entries(BaseKinds.Pattern)
        .OrderBy(e => e.Definition is PatternDef && e.Id == MeadowPattern ? 0 : 1)
        .ThenBy(e => e.Key, StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// An empty map: <paramref name="width"/> × <paramref name="height"/> cells of the pattern <paramref name="ground"/>, every vertex
    /// at <paramref name="elevation"/>, no objects, no start positions. The map info is <c>MapInfo::Reset</c>'s (S 0052b8d0: every
    /// slot closed with no tribe, its colour the slot's index, no team, AI level 0, named as the text <c>!AI</c>; win condition 0,
    /// water preset 0, save generation 1) with the starting goods and sacrifices of every tribe (with <paramref name="setup"/>
    /// the editor's defaults, <see cref="TribeSetup"/>), a new UUID, and the map type of a free game (0, the type every shipped free
    /// map stores; <c>Reset</c>'s 110 is overwritten by the loader anyway).
    /// </summary>
    public static S2mMap Create(Registry registry, string name, int width, int height, int ground, int elevation = 0, TribeSetup? setup = null)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), "a map needs at least one cell");
        int cells = width * height, vw = 4 * width + 1, vh = 4 * height + 1;
        var m = new S2mMap
        {
            GameFileVersion = 1,
            UidCounter = 1,
            Running = true,
            TickCounter = 0xFFFFFFFF,
            Width = width,
            Height = height,
            MinHeight = WaterLevel,
            VertexWidth = vw,
            VertexHeight = vh,
            Heights = Enumerable.Repeat(elevation, vw * vh).ToArray(),
            Patterns = Enumerable.Repeat(ground, cells).ToArray(),
            GridStates = new uint[cells],
            GroundResources = Enumerable.Repeat(new GroundResource(0, -1), cells).ToArray(),
            Territory = Enumerable.Repeat(-1, cells).ToArray(),
            Exploration = Enumerable.Range(0, 8).Select(_ => new byte[cells]).ToArray(),
            Continent = Enumerable.Repeat(-1, cells).ToArray(),
            ResourcesVersion = 6,
        };
        Reset(m.Info, registry);
        setup?.Apply(m.Info, registry);
        m.Info.Name = name;
        m.Info.Width = width;
        m.Info.Height = height;
        m.Info.MapType = 0;
        m.Info.GuidValid = true;
        m.Info.Guid = NewGuid();
        return m;
    }

    /// <summary>
    /// <c>NLogic::MapInfo::Reset</c> S 0052b8d0, then <c>ResetSacrificesFromTribes</c> S 0052bb40 (which <c>Reset</c> leaves to the
    /// loader of old maps; a new map needs the list, map-format.md §7 X17).
    /// </summary>
    public static void Reset(MapInfo info, Registry registry)
    {
        string ai = Locale.Fetch("!AI");
        for (int i = 0; i < 8; i++)
        {
            info.PlayerController[i] = 0;
            info.Players[i] = (-1, i, -1, 0);
            info.PlayerNames[i] = ai;
        }
        info.StartPositions.Clear();
        info.ChestPositions.Clear();
        info.Name = "<invalid>";
        info.WinCondition = 0;
        info.Width = 0;
        info.Height = 0;
        info.WaterPreset = 0;
        info.MapType = 0x6e;
        info.GuidValid = false;
        info.NetworkGame = false;
        info.SaveGeneration = 1;
        ResetInitialGoodsFromTribes(info, registry);
        ResetSacrificesFromTribes(info, registry);
    }

    /// <summary>
    /// <c>MapInfo::ResetInitialGoodsFromTribes</c> S 0052b550: the map's starting goods emptied, then every tribe's
    /// <c>tp_addStartResources</c> list (<see cref="TribeDef.StartResources"/>) copied in under its tribe id, in the order of the
    /// tribes' ids.
    /// </summary>
    public static void ResetInitialGoodsFromTribes(MapInfo info, Registry registry)
    {
        info.InitialGoods.Clear();
        foreach (var e in registry.EntriesById(BaseKinds.Tribe))
            if (e.Definition is TribeDef t)
                info.InitialGoods[e.Id] = t.StartResources.Where(g => g.Good?.Entry is not null).Select(g => (g.Good!.Entry!.Id, g.Amount)).ToList();
    }

    /// <summary>
    /// <c>MapInfo::ResetSacrificesFromTribes</c> S 0052bb40: the map's sacrifice lists emptied, then every tribe's
    /// <c>tp_addAllowedSacrifice</c> list (<see cref="TribeDef.AllowedSacrifices"/>) copied in under its tribe id.
    /// </summary>
    public static void ResetSacrificesFromTribes(MapInfo info, Registry registry)
    {
        info.Sacrifices.Clear();
        foreach (var e in registry.EntriesById(BaseKinds.Tribe))
            if (e.Definition is TribeDef t)
                info.Sacrifices[e.Id] = t.AllowedSacrifices.Where(s => s.Entry is not null).Select(s => s.Entry!.Id).ToList();
    }

    /// <summary>
    /// A new map's session: the empty map built into a world as the editor builds every map (<see cref="EditorWorlds.Build"/>), its
    /// derived bits computed (the pattern bits <c>MapModifier_RefreshPatternBitsAll</c> S 00673050, the water, shore and cliff
    /// bits and the construction flags <c>RefreshWaterAndCliffsAll</c> S 00672f30, the continents).
    /// </summary>
    public static EditorSession Session(SimulationCatalog catalog, Registry registry, S2mMap map)
    {
        var bytes = S2mWriter.Write(map);
        var loaded = new LoadedMap(new MapRef(EditorMaps.LogicalPath(map.Info.Name), Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()),
            map, false) { Type = EditorMaps.FreeType };
        var session = EditorSession.Open(catalog, registry, loaded);
        session.Edit.Bits.RefreshPatternBitsAll();
        session.Edit.Bits.RefreshWaterAndCliffsAll();
        session.Edit.Map.RebuildContinents();
        session.IsNew = true;
        session.Name = map.Info.Name;
        return session;
    }

    /// <summary>
    /// A new UUID in the map info's byte order (the manifest writes it as <see cref="Guid"/>, the converter's reading of it).
    /// </summary>
    public static byte[] NewGuid() => Guid.NewGuid().ToByteArray();
}
