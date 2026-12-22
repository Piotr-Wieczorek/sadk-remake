using Sadk.Engine.Content;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// One terrain block of 4 × 4 cells: block coordinates, world bounds of its terrain, its lowest and highest height
/// samples (map units) and the map pattern ids of its cells.
/// </summary>
public sealed record TerrainBlock(int X, int Y, Aabb Bounds, int LowestHeight, int HighestHeight, IReadOnlySet<int> PatternIds);

/// <summary>
/// One map as the renderer draws it: the package (docs/remake/assets.md §7), the parsed <c>.s2m</c>, its environment
/// (<c>world/environment.xml</c>), the water preset it names, its geometry and the terrain patterns it uses. While it
/// is open, the package's <c>assets/</c> folder is a layer of the game's file system (assets.md §5.1 layer 5); disposing
/// the map takes the layer away.
/// <para>
/// The map view reads the map itself; a match makes it from the map its simulation loaded (the grids as the world holds
/// them after its build) with the objects from the world's events (renderer.md §23 step 2).
/// </para>
/// </summary>
public sealed class MapData : IDisposable
{
    const int BlockCells = MapGeometry.BlockCells;

    readonly VirtualFileSystem vfs;
    readonly VfsLayer? assetsLayer;
    readonly Dictionary<int, TerrainPattern?> patterns = new();

    public MapPackage? Package { get; init; }
    public required S2mMap Map { get; init; }
    public required MapGeometry Geometry { get; init; }
    /// <summary>
    /// The map's environment (<c>world/environment.xml</c>, else <c>local_enviroment.xml</c>); null when neither gives one. The
    /// map editor replaces it while it edits the environment (docs/remake/map-editor.md §3.3) and tells the environment layer
    /// (<see cref="Core.Game.Rendering.IMapEnvironment.Refresh"/>); the default of <c>local_enviroment.xml</c> is shared, so
    /// it is never changed in place.
    /// </summary>
    public required EnvData? Environment { get; set; }

    /// <summary>
    /// The water preset the map names (<c>graphics.xml &lt;WaterProperty&gt;</c>); null when there is none. A preset may
    /// be incomplete (<see cref="WaterPreset.IsComplete"/>): the files give no value for some field, and the original has
    /// no default for it. The map editor replaces it when the map's water preset is chosen (Edit, Water shader) and tells the
    /// water and terrain layers (<see cref="Core.Game.Rendering.WaterLayer.SetPreset"/>,
    /// <see cref="Core.Game.Rendering.Terrain.TerrainLayer.SetWater"/>).
    /// </summary>
    public required WaterPreset? Water { get; set; }
    public required GameSettings Settings { get; init; }
    public required Sadk.Engine.Registry.Registry Registry { get; init; }

    /// <summary>
    /// The package's logical path (<c>maps/MP_2P_steinfjord.sadkmap</c>), or the map path given when no package was found.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Problems met while loading (a pattern without a <c>&lt;Pattern&gt;</c>, a missing environment), each once.
    /// </summary>
    public List<string> Log { get; } = new();

    MapData(VirtualFileSystem vfs, VfsLayer? assetsLayer)
    {
        this.vfs = vfs;
        this.assetsLayer = assetsLayer;
    }

    /// <summary>
    /// Where the map objects come from: null for the map's own lists (the map view), the simulation's entities in a match
    /// (<see cref="Objects.SimulationObjects"/>).
    /// </summary>
    public Objects.IMapObjectSource? Objects { get; init; }

    /// <summary>
    /// The players' colours (a match's; null in the map view, where owned things are white).
    /// </summary>
    public PlayerColours? Players { get; init; }

    /// <summary>
    /// The street kinds of the shown world's mod set (a match's; the base game's four elsewhere): what a street's number is,
    /// by which its look is found (<see cref="Streets.StreetLookTable"/>).
    /// </summary>
    public Core.Game.Net.StreetKindSet StreetKinds { get; set; } = Core.Game.Net.StreetKindSet.Base;

    /// <summary>
    /// The player whose exploration the fog of war shows (a match's local player, slot 0..7; renderer.md §4.5); −1 for none
    /// (the map view), where the whole map is shown. <see cref="S2mMap.Exploration"/> holds that player's explored cells as
    /// the world has them when the map is shown, and the map changes keep it current (<see cref="MapChangeRelay"/>).
    /// </summary>
    public int ViewingPlayer { get; set; } = -1;

    /// <summary>
    /// The ground the refined terrain keeps at the fine grid at every distance, where houses stand on levelled height samples:
    /// the plots' boxes, claimed by the layers that lay them and read by the terrain layer (renderer.md §10.3).
    /// </summary>
    public Terrain.KeptGround KeptGround { get; } = new();

    /// <summary>
    /// The ground the house decals cover: the shapes of the building sites' and the harbour places' plots, claimed by the
    /// layers that lay them and read by the plot cover layer, which the streets are cut off by (renderer.md §8.2).
    /// </summary>
    public Buildings.PlotCover PlotCover { get; } = new();

    /// <summary>
    /// Opens a map package by logical path or name (<c>MP_2P_steinfjord</c> finds <c>maps/MP_2P_steinfjord.sadkmap</c>). A match
    /// passes the map as its simulation holds it (<c>parsed</c>, read once) and the source of its objects; when no package is
    /// found for a pre-parsed map (such as a save whose map name is missing), <see cref="Package"/> is null and the default
    /// environment applies without per-map assets.
    /// </summary>
    public static MapData Load(RenderContext rc, string map, S2mMap? parsed = null, Objects.IMapObjectSource? objects = null,
        PlayerColours? players = null)
    {
        var entry = rc.Vfs.Resolve(map, AssetKinds.Map) ?? rc.Vfs.Resolve("maps/" + map, AssetKinds.Map);
        if (entry is null && parsed is null) throw new FileNotFoundException($"no map package {map}");
        var package = entry is null ? null : MapPackage.Open(rc.Vfs, entry);
        try
        {
            var registry = rc.Registry;
            IReadOnlyList<Sadk.Engine.Simulation.MapContentRow> leftOut = [];
            if (parsed is null)
            {
                var s2m = package!.Files.Find($"world/{package.Name}.s2m")
                          ?? package.Files.EnumerateFiles().FirstOrDefault(e => e.Path.StartsWith("world/", StringComparison.OrdinalIgnoreCase)
                                                                                 && e.Path.EndsWith(".s2m", StringComparison.OrdinalIgnoreCase))
                          ?? throw new InvalidDataException($"{entry!.Path}: no world/*.s2m");
                var content = Sadk.Engine.Simulation.MapContent.Read(package.Manifest.Root);
                parsed = Sadk.Engine.Simulation.MatchMaps.Parse(package.Files.ReadAllBytes(s2m), registry, content);
                // a view has no sections: what they hold is not drawn either way
                leftOut = content.LeftOut(registry, _ => true);
            }
            var settings = rc.GameSettings();
            var scaling = settings.MapScaling ?? throw new InvalidDataException("graphics.xml gives no <Map scaling>: the map has no geometry");
            var geometry = new MapGeometry(parsed, scaling);
            var log = new List<string>(settings.Problems);
            log.AddRange(leftOut.Select(r => $"not on the map, its mod is not loaded: {r.Count} × {r.Name} (mod {r.Mod})"));
            EnvData? env = null;
            if (package?.Files.Find("world/environment.xml") is { } envEntry)
            {
                using var s = package.Files.Open(envEntry);
                env = EnvData.FromXml(System.Xml.Linq.XDocument.Load(s).Root!);
            }
            else if (settings.DefaultEnvironment is { } defaults)
            {
                env = defaults;
                log.Add(package is null
                    ? $"no map package {map}: the default environment of local_enviroment.xml"
                    : "no world/environment.xml: the default environment of local_enviroment.xml");
            }
            else log.Add("no world/environment.xml and no complete default environment: no environment");
            // the map's preset index; out of range is preset 0 (SetWaterPreset S 006a66e0); none at all: no water
            WaterPreset? water = settings.WaterPresets.Count == 0 ? null
                : settings.WaterPresets[parsed.Info.WaterPreset >= 0 && parsed.Info.WaterPreset < settings.WaterPresets.Count ? parsed.Info.WaterPreset : 0];
            if (water is null) log.Add("graphics.xml has no <WaterProperty>: no water");
            else if (!water.IsComplete) log.Add($"water preset {water.Name} is incomplete (see the problems above): no water");
            var layer = package is not null && package.Files.EnumerateFiles().Any(e => e.Path.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
                ? package.AssetsLayer()
                : null;
            if (layer is not null) rc.Vfs.Mount(layer);
            var data = new MapData(rc.Vfs, layer)
            {
                Package = package, Path = entry?.Path ?? map, Map = parsed, Geometry = geometry, Environment = env,
                Water = water, Settings = settings, Registry = registry, Objects = objects, Players = players,
            };
            data.Log.AddRange(log);
            return data;
        }
        catch
        {
            package?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The patterns the content can put on the map during a match and the map may not hold yet: every deposit type's
    /// underground patterns (<see cref="DepositDef.UndergroundPatterns"/>, sown under a field or a growing stone:
    /// <c>NMovie::Working::Update</c> S 0077ebf0), as map pattern ids in definition order, each once. The terrain loads their
    /// pictures with the map's, so the first sown field uploads nothing in the middle of play; a pattern a script or a mod
    /// sets beyond these goes into a free layer of its picture array (<see cref="Terrain.TerrainLayer.PictureSpareLayers"/>).
    /// </summary>
    public IReadOnlyList<int> LaterPatterns() => LaterPatterns(Registry);

    /// <inheritdoc cref="LaterPatterns()"/>
    public static IReadOnlyList<int> LaterPatterns(Sadk.Engine.Registry.Registry registry)
    {
        var ids = new List<int>();
        if (!registry.TryGetKind(BaseKinds.Deposit, out _)) return ids;
        foreach (var e in registry.Entries(BaseKinds.Deposit))
            if (e.Definition is DepositDef d)
                foreach (var r in d.UndergroundPatterns)
                    if (r.Entry?.Id is { } id && !ids.Contains(id)) ids.Add(id);
        return ids;
    }

    /// <summary>
    /// The registry's pattern for a map pattern id (<c>pa_*</c>, <c>PatternDef</c>), or null.
    /// </summary>
    public PatternDef? PatternDefOf(int mapPatternId) =>
        Registry.TryGetById(BaseKinds.Pattern, mapPatternId, out var e) ? e.Definition as PatternDef : null;

    /// <summary>
    /// The terrain pattern (<c>terrain_static_data.xml &lt;Pattern&gt;</c>) a map pattern id draws with, by its gfx name;
    /// null (reported once) when it has none, and the cells are not drawn, as in the original.
    /// </summary>
    public TerrainPattern? PatternOf(int mapPatternId)
    {
        if (patterns.TryGetValue(mapPatternId, out var p)) return p;
        var gfx = PatternDefOf(mapPatternId)?.GfxName;
        p = gfx is null ? null : Settings.Patterns.Find(x => x.Name == gfx);
        if (p is null) Log.Add($"pattern {(uint)mapPatternId:x8} ({gfx ?? "not in the registry"}) has no <Pattern>: not drawn");
        patterns[mapPatternId] = p;
        return p;
    }

    /// <summary>
    /// The pattern whose textures an aliased pattern uses (<c>alias</c>), or the pattern itself.
    /// </summary>
    public TerrainPattern TextureSource(TerrainPattern p) =>
        p.Alias is not null && Settings.Patterns.Find(x => x.Name == p.Alias) is { } a ? a : p;

    /// <summary>
    /// The terrain blocks of 4 × 4 cells (the original's culling, LOD and reveal unit, rendering.md §2.1), row by row:
    /// their world bounds, lowest and highest height samples and the map pattern ids of their cells. Layers decide from
    /// these what a block needs — the water whether it lies at or below the water level, the terrain which of its
    /// patterns' materials read the mirror picture — so nothing here knows a particular material.
    /// </summary>
    public IReadOnlyList<TerrainBlock> Blocks => blocks ??= ComputeBlocks();
    List<TerrainBlock>? blocks;

    /// <summary>
    /// The blocks across a row of <see cref="Blocks"/>.
    /// </summary>
    public int BlockColumns => (Map.Width + BlockCells - 1) / BlockCells;

    List<TerrainBlock> ComputeBlocks()
    {
        var list = new List<TerrainBlock>();
        for (int by = 0; by * BlockCells < Map.Height; by++)
            for (int bx = 0; bx * BlockCells < Map.Width; bx++) list.Add(ComputeBlock(bx, by));
        return list;
    }

    // a block's vertex rectangle: its cells' sample vertices and the next block's first ones
    (int Vx0, int Vy0, int Vx1, int Vy1) BlockVertices(int bx, int by) =>
        BlockVertices(Map.Width, Map.Height, Map.VertexWidth, Map.VertexHeight, bx, by);

    /// <summary>
    /// The inclusive rectangle of grid vertices of the block in column <paramref name="bx"/> and row <paramref name="by"/> of
    /// <see cref="Blocks"/> on a map of <paramref name="width"/> × <paramref name="height"/> cells and
    /// <paramref name="vertexWidth"/> × <paramref name="vertexHeight"/> vertices: its cells' sample vertices and the next
    /// block's first ones.
    /// </summary>
    public static (int Vx0, int Vy0, int Vx1, int Vy1) BlockVertices(int width, int height, int vertexWidth, int vertexHeight, int bx, int by)
    {
        int x0 = bx * BlockCells, y0 = by * BlockCells, x1 = Math.Min(x0 + BlockCells, width - 1), y1 = Math.Min(y0 + BlockCells, height - 1);
        return (4 * x0 + 2 * (y0 & 1), 4 * y0, Math.Min(4 * x1 + 2 * (y1 & 1), vertexWidth - 1), Math.Min(4 * y1, vertexHeight - 1));
    }

    /// <summary>
    /// Fills <paramref name="into"/> (cleared first) with the indices into <see cref="Blocks"/> of the blocks whose vertex
    /// rectangle (<see cref="BlockVertices(int, int, int, int, int, int)"/>) overlaps the inclusive rectangle of grid vertices
    /// <paramref name="x0"/>, <paramref name="y0"/> .. <paramref name="x1"/>, <paramref name="y1"/>, ascending. A block's
    /// vertex rectangle starts at least <c>4 × BlockCells</c> vertices per column and row further on and reaches at most two
    /// past the next block's start, so only a band of rows and columns around the rectangle can overlap; each block of the band
    /// is tested as a walk of every block tested it (65,536 on a 1,024 × 1,024 map, for each height change).
    /// </summary>
    public static void BlocksOverlapping(int width, int height, int vertexWidth, int vertexHeight, int x0, int y0, int x1, int y1,
        List<int> into)
    {
        into.Clear();
        if (x1 < 0 || y1 < 0) return;
        const int span = 4 * BlockCells;
        int columns = (width + BlockCells - 1) / BlockCells, rows = (height + BlockCells - 1) / BlockCells;
        int c0 = Math.Max(0, FloorDiv(x0 - 2, span) - 1), c1 = Math.Min(columns - 1, x1 / span);
        int r0 = Math.Max(0, FloorDiv(y0, span) - 1), r1 = Math.Min(rows - 1, y1 / span);
        for (int by = r0; by <= r1; by++)
            for (int bx = c0; bx <= c1; bx++)
            {
                var (vx0, vy0, vx1, vy1) = BlockVertices(width, height, vertexWidth, vertexHeight, bx, by);
                if (vx1 < x0 || vx0 > x1 || vy1 < y0 || vy0 > y1) continue;
                into.Add(by * columns + bx);
            }
    }

    static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    // the blocks a height change lays again (HeightsChanged, on the main thread): kept, filled per change
    readonly List<int> overlapping = new();

    // a block's bounds, heights and the pattern ids of its cells, these refilled into the block's set before when it is given
    // (a height change makes no new set)
    TerrainBlock ComputeBlock(int bx, int by, IReadOnlySet<int>? patternIds = null)
    {
        var m = Map;
        var g = Geometry;
        int x0 = bx * BlockCells, y0 = by * BlockCells, x1 = Math.Min(x0 + BlockCells, m.Width - 1), y1 = Math.Min(y0 + BlockCells, m.Height - 1);
        var (vx0, vy0, vx1, vy1) = BlockVertices(bx, by);
        int lo = int.MaxValue, hi = int.MinValue;
        for (int vy = vy0; vy <= vy1; vy++)
            for (int vx = vx0; vx <= vx1; vx++) { int h = m.HeightAt(vx, vy); lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
        var ids = patternIds as HashSet<int> ?? new HashSet<int>();
        ids.Clear();
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++) ids.Add(m.Patterns[m.CellIndex(x, y)]);
        var a = g.Vertex(vx0, vy0);
        var b = g.Vertex(vx1, vy1);
        var min = new Vector3(Math.Min(a.X, b.X) - g.StepX, lo * g.HeightScale, Math.Min(a.Z, b.Z));
        var max = new Vector3(Math.Max(a.X, b.X) + g.StepX, hi * g.HeightScale, Math.Max(a.Z, b.Z));
        return new TerrainBlock(bx, by, new Aabb(min, max - min), lo, hi, ids);
    }

    /// <summary>
    /// The map's heights changed over an inclusive rectangle of grid vertices (<c>MapChanged(Heights)</c>; the caller has
    /// written them into <see cref="Map"/>): the surface takes them (<see cref="Terrain.TerrainSurface.UpdateHeights"/>) and
    /// the blocks whose samples lie in the rectangle get their bounds and heights again. Returns the rectangle of grid
    /// vertices around which the drawn surface may have changed.
    /// </summary>
    public (int X0, int Y0, int X1, int Y1) HeightsChanged(int x0, int y0, int x1, int y1)
    {
        var changed = Geometry.Surface.UpdateHeights(Map.Heights, x0, y0, x1, y1);
        if (blocks is null) return changed;
        BlocksOverlapping(Map.Width, Map.Height, Map.VertexWidth, Map.VertexHeight, x0, y0, x1, y1, overlapping);
        foreach (int i in overlapping) blocks[i] = ComputeBlock(blocks[i].X, blocks[i].Y, blocks[i].PatternIds);
        return changed;
    }

    /// <summary>
    /// Unit Z rotated by yaw = heading and pitch = |elevation| [known]: MapEnvData::ApplyToDevice S 006ae3a0 calls
    /// Matrix44::RotationYawPitchRoll S 006e90c0 (the D3DX layout: m[8] = cos p sin y, m[9] = −sin p, m[10] = cos p cos y)
    /// and takes row 2, the transformed unit Z, as the directional light's direction, in the original's axes. The original
    /// multiplies the integer degrees by the float 0.017453292 and runs the CRT's sin and cos on the x87 (presentation only).
    /// </summary>
    public static Vector3 LightDirectionD3D(EnvData env)
    {
        float h = Mathf.DegToRad(env.Heading), e = MathF.Abs(Mathf.DegToRad(env.Elevation));
        return new Vector3(MathF.Cos(e) * MathF.Sin(h), -MathF.Sin(e), MathF.Cos(e) * MathF.Cos(h));
    }

    public void Dispose()
    {
        if (assetsLayer is not null) vfs.Unmount(assetsLayer);
        Package?.Dispose();
    }
}
