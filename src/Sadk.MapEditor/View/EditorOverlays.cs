using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// The View menu's overlays (docs/remake/map-editor.md §3, View), each an entry of <see cref="MapEditorParts.Overlays"/> that the
/// menu's check box of the same id switches: start positions, ambient sounds, blocked heights, resources, building spots (with
/// the water a waterway may cross), the logical and the detailed grid, the deposits, the doodads, the blocking doodads, the animal
/// caves, the animals, the ghost object, the fog, and whether the overlays are drawn through the hills. A mod replaces one by
/// registering its own under the id, or adds one with a menu entry of its own (<c>core.mapeditor.addmenuitem</c> with
/// <c>check="overlay:&lt;id&gt;"</c>, emitting <c>core.mapeditor.overlay</c>); a kind of map object of its own is shown and hidden
/// with <see cref="RegisterKind"/>.
/// </summary>
[ModApi(Since = "0.3")]
public static class EditorOverlays
{
    public const string StartsId = "core.mapeditor.overlay.starts";
    public const string AmbientsId = "core.mapeditor.overlay.ambients";
    public const string BlockedHeightsId = "core.mapeditor.overlay.blockedheights";
    public const string ResourcesId = "core.mapeditor.overlay.resources";
    public const string BuildingSpotsId = "core.mapeditor.overlay.buildingspots";
    public const string LogicalGridId = "core.mapeditor.overlay.logicalgrid";
    public const string DetailedGridId = "core.mapeditor.overlay.detailedgrid";
    public const string AnimalsId = "core.mapeditor.overlay.animals";
    public const string DepositsId = "core.mapeditor.overlay.deposits";
    public const string DoodadsId = "core.mapeditor.overlay.doodads";
    public const string BlockingDoodadsId = "core.mapeditor.overlay.blockingdoodads";
    public const string CavesId = "core.mapeditor.overlay.caves";
    public const string GhostId = "core.mapeditor.overlay.ghost";
    public const string FogId = "core.mapeditor.overlay.fog";
    public const string OnTopId = "core.mapeditor.overlay.ontop";

    /// <summary>
    /// The player the building spots and the waterways are asked for (<see cref="GameQuery.AllOwnedBy"/>,
    /// <see cref="StreetNetSystem.IsWaterStreetCell"/>): slot 0, the first start position's. The rules ask the player only for
    /// the territory (which the editor's question gives every cell) and the waterway rule not at all today; a mod's rule that
    /// tells the players apart answers for slot 0.
    /// </summary>
    public const int AskedPlayer = 0;

    /// <summary>
    /// The colour of a waterway mark (map-editor.md §3, View, Building spots: "a blue line").
    /// </summary>
    public static readonly Color WaterwayColour = new(0.15f, 0.45f, 1f, 0.95f);

    internal static IDisposable Register()
    {
        var parts = new[]
        {
            Overlay(StartsId, "!core.mapeditor.item.view.starts", 500, true, c => new StartsOverlay(c)),
            Overlay(AmbientsId, "!core.mapeditor.item.view.ambients", 600, false, c => new SnapshotOverlay(c, "ambients", MapDataLayers.Ambients)),
            Overlay(BlockedHeightsId, "!core.mapeditor.item.view.blockedheights", 700, false, c => new BlockedHeightsOverlay(c)),
            Overlay(ResourcesId, "!core.mapeditor.item.view.resources", 800, false, c => new ResourcesOverlay(c)),
            Overlay(BuildingSpotsId, "!core.mapeditor.item.view.buildingspots", 900, false, c => new BuildingSpotsOverlay(c)),
            Overlay(LogicalGridId, "!core.mapeditor.item.view.logicalgrid", 1000, false, c => new LogicalGridOverlay(c)),
            Overlay(DetailedGridId, "!core.mapeditor.item.view.detailedgrid", 1100, false, c => new DetailedGridOverlay(c)),
            Overlay(AnimalsId, "!core.mapeditor.item.view.animals", 1400, true, c => new CullOverlay(c, RenderLayers.Characters)),
            Overlay(GhostId, "!core.mapeditor.item.view.ghost", 1500, true, _ => new FlagOverlay()),
            Overlay(FogId, "!core.mapeditor.item.view.fog", 1600, true, c => new FogOverlay(c)),
            Overlay(OnTopId, "!core.mapeditor.item.view.ontop", 1700, false, _ => new OnTopOverlay()),
            RegisterKind(DepositsId, "!core.mapeditor.item.view.deposits", 1200, _ => r => r.List == MapObjectList.Deposit),
            RegisterKind(DoodadsId, "!core.mapeditor.item.view.doodads", 1300, c => r => r.List == MapObjectList.Doodad && !Blocks(c, r.TypeId)),
            RegisterKind(BlockingDoodadsId, "!core.mapeditor.item.view.blockingdoodads", 1320, c => r => r.List == MapObjectList.Doodad && Blocks(c, r.TypeId)),
            RegisterKind(CavesId, "!core.mapeditor.item.view.caves", 1340, _ => r => r.List == MapObjectList.Spawn),
        };
        return new Owned(parts);
    }

    // whether a doodad type blocks its cell (the object list's split of Doodads and Blocking Doodads)
    static bool Blocks(EditorContext c, int typeId) =>
        c.Registry.TryGetById(BaseKinds.Doodad, typeId, out var e) && e.Definition is DoodadDef { Blocking: true };

    /// <summary>
    /// A View menu entry that shows a kind of map object while it is on and hides it while it is off (map-editor.md §3, View:
    /// Deposits, Doodads, Blocking doodads, Caves; to see the ground under them), on at first. The kind is a test of core.game's
    /// map object records (<see cref="ObjectLayer.Hide"/>: their list, their type's id, their element), made for each open editor
    /// by <paramref name="which"/>; nothing is drawn differently, the objects only leave their batches. Its menu entry checks
    /// <c>overlay:&lt;id&gt;</c> and emits <c>core.mapeditor.overlay</c> with the id, as every overlay's.
    /// <code><![CDATA[
    /// ctx.Own(EditorOverlays.RegisterKind("mymod.overlay.beacons", "!mymod.view.beacons", 1390,
    ///     c => r => r.Element.StartsWith("beacon", StringComparison.Ordinal)));
    /// ]]></code>
    /// </summary>
    public static IDisposable RegisterKind(string id, string text, int order, Func<EditorContext, Func<MapObjectRecord, bool>> which)
    {
        var overlay = Overlay(id, text, order, true, c => new KindOverlay(c, id));
        // hidden from the start, until the overlay is shown (on at first, or as the user left it)
        void Opened(EditorContext c)
        {
            c.KindTests[id] = which(c);
            KindOverlay.Hide(c, id);
        }
        MapEditorParts.Opened += Opened;
        return new Owned([overlay, new Unsubscribe(() => MapEditorParts.Opened -= Opened)]);
    }

    sealed class Unsubscribe(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    static IDisposable Overlay(string id, string text, int order, bool atFirst, Func<EditorContext, IEditorOverlay> create) =>
        MapEditorParts.Overlays.Register(new EditorOverlay(id, text, order, atFirst, create));

    /// <summary>
    /// The building spots' flags of a cell as the editor asks them: the construction flags the game computes for a player's
    /// cell (<c>ConstructionMap_ComputeCellFlags</c> S 00675610) with every cell that player's (<see cref="GameQuery.AllOwnedBy"/>),
    /// without the military bit 0x40 (no territory building within four cells, which a map without buildings always has: the
    /// icons are the plain sizes).
    /// </summary>
    public static uint SpotFlags(GameQuery query, MapPos cell) => query.ComputeCellFlags(cell, AskedPlayer) & ~0x40u;

    /// <summary>
    /// Whether a waterway may cross a cell: the game's own rule (<c>net.waterStreet</c>, <see cref="StreetNetSystem.IsWaterStreetCell"/>;
    /// core.game's <c>Map_IsShallowWaterCell</c> S 0052e550: 0 &lt; water level − height of the cell's sample vertex &lt;= the
    /// config's <c>cfg_setMaxWaterStreetWaterDepth</c>), so a mod that changes the rule changes the marks.
    /// </summary>
    public static bool IsWaterway(StreetNetSystem net, MapPos cell) => net.IsWaterStreetCell(cell, AskedPlayer);

    sealed class Owned(IDisposable[] parts) : IDisposable
    {
        public void Dispose()
        {
            foreach (var p in parts) p.Dispose();
        }
    }
}

/// <summary>
/// Start positions: each player's start cell marked and labelled <c>P1</c>, <c>P2</c>, … (the original's editor overlay labels them
/// with the zero-based index, <c>DrawEditorCellOverlay</c> S 006066d0; the remake counts from 1 as the Move to menu and the
/// lobby do).
/// </summary>
internal sealed class StartsOverlay : IEditorOverlay
{
    readonly EditorContext c;
    readonly OverlayNode node = new() { Name = "starts" };
    bool stale = true;

    public StartsOverlay(EditorContext c)
    {
        this.c = c;
        node.Frame = _ =>
        {
            if (stale) Draw();
        };
    }

    public Node3D Node => node;

    public void MapChanged(GridRect cells) => stale = true;

    void Draw()
    {
        stale = false;
        foreach (var child in node.GetChildren()) child.QueueFree();
        var mesh = new OverlayMesh(c.Geometry);
        var starts = c.Map.Info.StartPositions;
        for (int i = 0; i < starts.Count; i++)
        {
            var colour = OverlayMesh.Hashed("player" + i, 0.7f);
            mesh.Hex(starts[i], colour, 2.5f);
            node.AddChild(OverlayMesh.Label(mesh.OnGround(c.Geometry.CellCenter(starts[i])),
                string.Format(Locale.Fetch("!core.mapeditor.view.start"), i + 1), colour, OverlayMesh.StartLabelSize));
        }
        if (mesh.Build() is { } m) node.AddChild(m);
    }

    public void Dispose() => node.Frame = null;
}

/// <summary>
/// Blocked heights: the cells too steep to build or walk on, the cells the cliff pass marks (the cliff bit 0x40,
/// <c>RebuildCliffsAll</c> S 0067be50 from the slope; the original's editor marks them <c>X</c> in its elevation mode,
/// <c>DrawEditorCellOverlay</c> S 006066d0).
/// </summary>
internal sealed class BlockedHeightsOverlay(EditorContext c) : BlockOverlay(c, "blockedheights", 1)
{
    static readonly Color Colour = new(0.95f, 0.15f, 0.1f, 0.45f);

    protected override void Draw(MapPos cell, OverlayMesh mesh)
    {
        if (Context.Map.HasBits(cell, GridBits.Cliff)) mesh.Hex(cell, Colour);
    }
}

/// <summary>
/// Resources: every cell's ground resource, a colour per good (the same in every run), stronger the larger the amount (1..7; 1000,
/// unlimited, full). The original's editor writes a letter and the amount instead (<c>DrawEditorCellOverlay</c> S 006066d0, mode 7).
/// </summary>
internal sealed class ResourcesOverlay(EditorContext c) : BlockOverlay(c, "resources")
{
    readonly Dictionary<int, Color> colours = new();

    protected override void Draw(MapPos cell, OverlayMesh mesh)
    {
        var r = Context.Map.ResourceAt(cell);
        if (r.Type == -1 || r.Amount == 0) return;
        if (!colours.TryGetValue(r.Type, out var colour)) colours[r.Type] = colour = MapDataLayers.ResourceColour(Context, r.Type);
        colour.A = 0.3f + 0.55f * Math.Clamp(r.Amount / 7f, 0, 1);
        mesh.Hex(cell, colour, 0.8f);
    }
}

/// <summary>
/// Building spots: where a building of each size may stand, drawn by core.game's build overlay with the game's icons
/// (<see cref="BuildOverlayLayer"/>, the info map's construction icons) from the flags the game computes for a cell when the
/// cell is a player's (<see cref="EditorOverlays.SpotFlags"/>), and in blue the water cells a waterway may cross (a contributor,
/// 2026-12-10: "Knowing where a waterway can be built is very important to prevent unwanted passages"): a short blue dash beside
/// each such cell, so the shallow band along a coast reads as a dotted blue line (<see cref="EditorOverlays.IsWaterway"/>). Both
/// follow the edits: a cell's spot depends on the heights and objects up to three cells around it.
/// </summary>
internal sealed class BuildingSpotsOverlay : BlockOverlay
{
    readonly GameQuery query;
    readonly StreetNetSystem? net;
    readonly IBuildOverlay? icons;

    public BuildingSpotsOverlay(EditorContext c) : base(c, "waterways")
    {
        query = GameQuery.AllOwnedBy(c.Map, EditorOverlays.AskedPlayer);
        net = c.Session.World.TryGetSystem<StreetNetSystem>(out var n) ? n : null;
        icons = c.Renderer.Services.Get<IBuildOverlay>();
        if (icons is not null)
        {
            icons.Flags = cell => EditorOverlays.SpotFlags(query, cell);
            icons.Excluded = MapPos.None;
            icons.Alpha = 1;
        }
    }

    public override void MapChanged(GridRect cells)
    {
        base.MapChanged(cells);
        if (cells.IsEmpty) return;
        // the large buildings' slope ring reaches three cells out (GameQuery.CanPlaceBuildingAt, rule 8)
        var near = new GridRect(cells.X0 - 3, cells.Y0 - 3, cells.X1 + 3, cells.Y1 + 3).Clamp(Context.Map.Width, Context.Map.Height);
        if (!near.IsEmpty) (icons as BuildOverlayLayer)?.Refresh(near);
    }

    protected override void Draw(MapPos cell, OverlayMesh mesh)
    {
        if (net is null || !Context.Map.HasBits(cell, GridBits.Water) || !EditorOverlays.IsWaterway(net, cell)) return;
        // a dash across the cell's lower right, beside where a building spot's icon stands
        var g = Context.Geometry;
        var centre = g.CellCenter(cell);
        float step = g.StepX;
        mesh.Dash(centre + new Vector3(-0.9f * step, 0, 0.9f * step), centre + new Vector3(0.9f * step, 0, 0.9f * step), 0.45f * step,
            EditorOverlays.WaterwayColour);
    }

    public override void Dispose()
    {
        if (icons is not null)
        {
            icons.Flags = null;
            icons.Alpha = 0;
        }
        base.Dispose();
    }
}

/// <summary>
/// Logical grid: the outline of every cell (the grid of what the cells carry: patterns, resources, deposits, buildings), laid on
/// the ground.
/// </summary>
internal sealed class LogicalGridOverlay(EditorContext c) : BlockOverlay(c, "logicalgrid", 1)
{
    static readonly Color Colour = new(1, 1, 0.6f, 0.55f);

    protected override void Draw(MapPos cell, OverlayMesh mesh)
    {
        var g = Context.Geometry;
        var ctr = g.CellCenter(cell);
        float r = 4 * g.StepX / MathF.Sqrt(3);
        Vector3 Corner(int k)
        {
            float a = Mathf.DegToRad(30 + 60 * k);
            return mesh.OnGround(ctr + new Vector3(MathF.Cos(a) * r, 0, MathF.Sin(a) * r), OverlayMesh.Lift * 2);
        }
        // three edges a cell, so the neighbours' shared edges are drawn once
        for (int k = 0; k < 3; k++) mesh.Line(Corner(k), Corner(k + 1), Colour);
        if (cell.X == 0 || cell.Y == 0 || cell.X == Context.Map.Width - 1 || cell.Y == Context.Map.Height - 1)
            for (int k = 3; k < 6; k++) mesh.Line(Corner(k), Corner((k + 1) % 6), Colour);
    }
}

/// <summary>
/// Detailed grid: the triangles of the vertex grid (the heights and the doodads), around the cursor (a radius of
/// <see cref="Radius"/> vertices; the whole map's lattice would be millions of lines on a large map), following it.
/// </summary>
internal sealed class DetailedGridOverlay : IEditorOverlay
{
    /// <summary>
    /// How far around the cursor the grid is drawn, in vertices.
    /// </summary>
    public const int Radius = 28;

    static readonly Color Colour = new(0.6f, 0.95f, 1f, 0.5f);
    readonly EditorContext c;
    readonly OverlayNode node = new() { Name = "detailedgrid" };
    FinePos? drawnAt;
    bool stale;

    public DetailedGridOverlay(EditorContext c)
    {
        this.c = c;
        node.Frame = _ =>
        {
            if (c.Hover is not { } at) return;
            if (!stale && drawnAt is { } d && HexGrid.Distance(d, at.Vertex) < 4) return;
            Draw(at.Vertex);
        };
    }

    public Node3D Node => node;

    public void MapChanged(GridRect cells) => stale = true;

    void Draw(FinePos centre)
    {
        stale = false;
        drawnAt = centre;
        foreach (var child in node.GetChildren()) child.QueueFree();
        var mesh = new OverlayMesh(c.Geometry);
        var map = c.Map;
        bool In(FinePos v) => map.InVertexGrid(v) && HexGrid.Distance(v, centre) <= Radius;
        foreach (var v in HexGrid.Spiral(centre, Radius))
        {
            if (!In(v)) continue;
            for (int d = 0; d < 3; d++)
            {
                var n = HexGrid.Step(v, d);
                if (In(n)) mesh.Line(GroundMarks.At(c, v), GroundMarks.At(c, n), Colour);
            }
        }
        if (mesh.Build() is { } m) node.AddChild(m);
    }

    public void Dispose() => node.Frame = null;
}

/// <summary>
/// An overlay that shows a kind of what the renderer draws while it is on (Animals: the character layer's render layer, the
/// animals being the only characters of a world that stands still): it takes the render layer out of the map camera's mask
/// when it is switched off.
/// </summary>
internal sealed class CullOverlay : IEditorOverlay
{
    readonly EditorContext c;
    readonly uint layer;

    public CullOverlay(EditorContext c, uint layer)
    {
        this.c = c;
        this.layer = layer;
        c.Renderer.Camera.CullMask |= layer;
    }

    public Node3D Node { get; } = new() { Name = "cull" };

    public void Dispose()
    {
        if (GodotObject.IsInstanceValid(c.Renderer.Camera)) c.Renderer.Camera.CullMask &= ~layer;
    }
}

/// <summary>
/// A kind of map object shown while it is on (<see cref="EditorOverlays.RegisterKind"/>): switched on, it takes back the hide of its
/// kind; switched off (or before it was ever on), the kind's objects stay out of core.game's object layer's batches
/// (<see cref="ObjectLayer.Hide"/>).
/// </summary>
internal sealed class KindOverlay : IEditorOverlay
{
    readonly EditorContext c;
    readonly string id;

    public KindOverlay(EditorContext c, string id)
    {
        this.c = c;
        this.id = id;
        if (c.KindHides.Remove(id, out var hide)) hide.Dispose();
    }

    public Node3D Node { get; } = new() { Name = "kind" };

    /// <summary>
    /// Hides the kind of the id in the editor's object layer (nothing when it is hidden already or no editor test was made).
    /// </summary>
    public static void Hide(EditorContext c, string id)
    {
        if (c.KindHides.ContainsKey(id) || !c.KindTests.TryGetValue(id, out var test) || !GodotObject.IsInstanceValid(c.Renderer)
            || c.Renderer.Layer<ObjectLayer>() is not { } layer) return;
        c.KindHides[id] = layer.Hide(test);
    }

    public void Dispose() => Hide(c, id);
}

/// <summary>
/// An overlay that only is on or off, for a mode to ask (<see cref="EditorContext.OverlayShown"/>): Add's ghost object.
/// </summary>
internal sealed class FlagOverlay : IEditorOverlay
{
    public Node3D Node { get; } = new() { Name = "flag" };

    public void Dispose() { }
}

/// <summary>
/// Fog: the map's fog (its environment's distances, <c>world/environment.xml</c>) while on; off, the environment layer draws the
/// blended light without fog (<see cref="MapEnvironmentLayer.NoFog"/>: the layer sets the light every frame, so the switch lives
/// there).
/// </summary>
internal sealed class FogOverlay : IEditorOverlay
{
    readonly EditorContext c;

    public FogOverlay(EditorContext c)
    {
        this.c = c;
        if (c.Renderer.Layer<MapEnvironmentLayer>() is { } layer) layer.NoFog = false;
    }

    public Node3D Node { get; } = new() { Name = "fog" };

    public void Dispose()
    {
        if (!GodotObject.IsInstanceValid(c.Renderer)) return;
        if (c.Renderer.Layer<MapEnvironmentLayer>() is { } layer) layer.NoFog = true;
    }
}

/// <summary>
/// Overlays through the hills: every overlay drawn without the depth test while on.
/// </summary>
internal sealed class OnTopOverlay : IEditorOverlay
{
    public OnTopOverlay() => OverlayLook.OnTop = true;

    public Node3D Node { get; } = new() { Name = "ontop" };

    public void Dispose() => OverlayLook.OnTop = false;
}
