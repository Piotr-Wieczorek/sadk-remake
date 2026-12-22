using Sadk.Engine.Mods;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Rendering;

/// <summary>
/// One part of a map's picture (terrain, water, the map's environment, map objects, or anything a mod adds to maps): an
/// engine world layer (<see cref="IWorldLayer"/>) that is handed the map renderer and its map. A layer adds its nodes under
/// the renderer (or its instances to <c>renderer.GetWorld3D().Scenario</c>) and asks for the mirror picture through
/// <see cref="WorldRenderer.Mirror"/> where its materials read it.
/// </summary>
[ModApi]
public interface IMapLayer : IWorldLayer
{
    /// <summary>
    /// Builds the layer's picture of a map.
    /// </summary>
    void Show(MapRenderer renderer, MapData map);

    void IWorldLayer.Show(WorldRenderer renderer)
    {
        var r = renderer as MapRenderer ?? throw new InvalidOperationException($"the layer {Name} draws maps; a {renderer.WorldKind} renderer has none");
        Show(r, r.Map ?? throw new InvalidOperationException($"the layer {Name} was shown without a map"));
    }
}

/// <summary>
/// One change of the shown map, as the simulation announced it (<c>MapChanged(layer, rect, player)</c>, docs/remake/sim-boundary.md
/// §5): for <see cref="MapLayer.Heights"/> the rectangle of grid vertices around which the drawn surface changed (the
/// simulation's rectangle grown by the surface's reach, <see cref="MapData.HeightsChanged"/>), for every other layer the
/// cells, as announced. The map's grids already hold the new values when a layer hears of it.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct MapChange(MapLayer Layer, GridRect Rect, int Player = -1);

/// <summary>
/// A map layer that follows the map's changes during a match (renderer.md §10.1, §15.2): the renderer hands it the frame's
/// changes once, after the map's grids and surface took them (<see cref="MapRenderer.ApplyMapChanges"/>). A layer updates
/// only what the rectangles touch.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IMapChangeListener
{
    /// <summary>
    /// The frame's changes of the shown map, in the order announced; a layer ignores the layers it does not draw.
    /// </summary>
    void MapChanged(IReadOnlyList<MapChange> changes);
}

/// <summary>
/// The layers every map renderer is made with (<see cref="WorldLayers"/> for the world kind <see cref="MapRenderer.Kind"/>,
/// mods.md §14.5). core.game registers its own when it loads (<see cref="RendererMod.RegisterLayers"/>: the fog of war 50,
/// environment 100, terrain 200, water 300, map objects 400, …), each with what it has to come after or before as a
/// constraint (the occlusion after the terrain and before the map objects, the goods after the characters, …); any other mod
/// adds one the same way (a grid for a map editor, a heat map), placed after or before a named layer rather than by a number,
/// or replaces one by its name; it goes with the mod:
/// <code><![CDATA[
/// ctx.Register(MapLayers.Registry, "mymod.grid", () => new GridLayer(), after: MapLayers.Terrain);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class MapLayers
{
    /// <summary>
    /// The map layer factories by name; a lower order is shown, updated and reported first, a layer's constraints
    /// (<c>after:</c>, <c>before:</c>) kept (<see cref="RegistryAnchors.Constraints"/>).
    /// </summary>
    public static RegistryKey<Func<IWorldLayer>> Registry => WorldLayers.Of(MapRenderer.Kind);

    /// <summary>
    /// core.game's map layers by name, in their order: what a mod's layer names to come after or before one, or replaces.
    /// </summary>
    public const string Fog = "core.game.fogofwar", Environment = "core.game.environment", Weather = "core.game.weather",
        Terrain = "core.game.terrain", Occlusion = "core.game.occlusion", Water = "core.game.water", Objects = "core.game.objects",
        PlotCover = "core.game.plotcover", Streets = "core.game.streets", Borders = "core.game.borders",
        Particles = "core.game.particles", Buildings = "core.game.buildings", Characters = "core.game.characters",
        Items = "core.game.items", BuildOverlay = "core.game.buildoverlay";
}

/// <summary>
/// Registers the class as a map layer (<see cref="MapLayers"/>) for the mod it belongs to, when the mod set is loaded.
/// <code><![CDATA[
/// [MapLayer("mymod.grid", Order = 500)]
/// public sealed class GridLayer : IMapLayer { … }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MapLayerAttribute(string name) : WorldLayerAttribute(MapRenderer.Kind, name);

/// <summary>
/// The services a mod puts over the map layers' (<see cref="WorldServices"/> for the world kind <see cref="MapRenderer.Kind"/>,
/// renderer.md §2.2, mods.md §14.5): core.game's layers offer the fog of war (<see cref="FogOfWar.IFogOfWar"/>), the ground
/// occlusion (<see cref="Terrain.IGroundOcclusion"/>), the particles (<see cref="Particles.IParticles"/>) and the places of the
/// buildings and characters (<see cref="Buildings.IBuildingPlaces"/>, <see cref="Characters.ICharacterPlaces"/>); a mod wraps
/// or replaces one for every map shown while its entry stands:
/// <code><![CDATA[
/// ctx.Register(MapServices.Registry, "mymod.revealAll", MapServices.Of<IFogOfWar>((renderer, fog) => new RevealAll(fog)));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class MapServices
{
    /// <summary>
    /// The map services' entries, by a name of the mod's, asked in the order registered.
    /// </summary>
    public static RegistryKey<ScopeService<WorldRenderer>> Registry => WorldServices.Of(MapRenderer.Kind);

    /// <summary>
    /// A map service: <paramref name="create"/> gets the map renderer and the service in place (null when none is) and returns
    /// the renderer's, or null to leave the one in place.
    /// </summary>
    public static ScopeService<WorldRenderer> Of<T>(Func<MapRenderer, T?, T?> create) where T : class =>
        ScopeService<WorldRenderer>.Of<T>((renderer, current) => create((MapRenderer)renderer, current));
}

/// <summary>
/// core.game's map renderer (docs/remake/renderer.md): the engine's <see cref="WorldRenderer"/> for one match map. Its
/// picture is made by the map layers (<see cref="IMapLayer"/>, <see cref="MapLayers"/>), plus any added to it. The map
/// view mode uses it, and so may any other mod (a map editor): make it with a <see cref="RenderContext"/>, add it to the
/// tree, <see cref="Show"/> a map, and move <see cref="WorldRenderer.Camera"/> (an <see cref="OrbitCamera"/> does that from
/// the input actions) with <see cref="WorldRenderer.SetView"/> telling the renderer where the camera looks.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed partial class MapRenderer : WorldRenderer
{
    /// <summary>
    /// The world kind of match maps: the key of the map layers in <see cref="WorldLayers"/>.
    /// </summary>
    public const string Kind = "core.game.map";

    /// <summary>
    /// The original's farthest eye distance: zoom step <c>zoomMax</c> 4.0 (constructor S 007876e0) at 21 world units per step,
    /// measured live (camera-input-cutscenes.md §3.2; renderer.md §11.1). The map's fog follows the zoom beyond it.
    /// </summary>
    public const float OriginalEyeDistance = 84;

    /// <summary>
    /// The map shown, or null.
    /// </summary>
    public MapData? Map { get; private set; }

    /// <summary>
    /// Raised after a map is shown.
    /// </summary>
    public event Action<MapData>? MapShown;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases; a renderer is always made with its context.
    /// </summary>
    public MapRenderer() { }

    public MapRenderer(RenderContext context, RenderSettings settings) : base(Kind, context, settings, OriginalEyeDistance)
    {
        Name = "MapRenderer";
    }

    /// <summary>
    /// Shows a map in place of the previous one. The renderer does not own the map: dispose it after <see cref="Clear"/>.
    /// </summary>
    public void Show(MapData map)
    {
        foreach (var _ in ShowStepwise(map)) { }
    }

    /// <summary>
    /// <see cref="Show"/> in steps (<see cref="WorldRenderer.ShowLayersStepwise"/>): each step is the layer that is shown
    /// next. Nothing happens until the enumeration is moved on; run it to its end.
    /// </summary>
    public IEnumerable<IWorldLayer> ShowStepwise(MapData map)
    {
        Clear();
        Map = map;
        var g = map.Geometry;
        var (x0, x1, z0, z1) = g.Extent;
        RenderGlobals.Set("sadk_height_scale", g.HeightScale);
        RenderGlobals.Set("sadk_map_rect", new Vector4(x0, x1, z0, z1));
        RenderGlobals.Set("sadk_pixel_light", Settings.PixelLight);
        // every clip's speed (g_AnimTimeScale S 00884a6c), read once per context
        RenderGlobals.Set("sadk_anim_speed", Context.GameSettings().AnimationSpeed);
        // the mirror reflects about the water plane
        Environment.MirrorPlaneY = g.WaterY;
        SetView(new Vector3(0, GroundHeight(0, 0), 0), EyeDistance);
        foreach (var step in ShowLayersStepwise()) yield return step;
        MapShown?.Invoke(map);
    }

    /// <summary>
    /// Takes the shown map's picture away.
    /// </summary>
    public void Clear()
    {
        ClearLayers();
        Map = null;
    }

    /// <summary>
    /// Hands the frame's map changes to the layers that follow them (<see cref="IMapChangeListener"/>), in layer order. The
    /// caller has written the new values into the shown map (<see cref="MapData.HeightsChanged"/> for heights) first.
    /// </summary>
    public void ApplyMapChanges(IReadOnlyList<MapChange> changes)
    {
        if (Map is null || changes.Count == 0) return;
        foreach (var layer in Layers)
            if (layer is IMapChangeListener l)
                using (Sadk.Presentation.Simulation.FrameProfile.Time(layer, "MapChanged")) l.MapChanged(changes);
    }

    /// <summary>
    /// The terrain's height at a Godot (x, z); 0 without a map.
    /// </summary>
    public float HeightAt(float x, float z) => Map?.Geometry.HeightAt(x, z) ?? 0;

    /// <summary>
    /// The terrain or the water surface, whichever is higher.
    /// </summary>
    public override float GroundHeight(float x, float z) =>
        Map is { } m ? MathF.Max(m.Geometry.HeightAt(x, z), m.Geometry.WaterY) : 0;

    /// <summary>
    /// The map's extent.
    /// </summary>
    public override (float X0, float X1, float Z0, float Z1)? Bounds => Map?.Geometry.Extent;

    /// <summary>
    /// The cell nearest to a Godot (x, z), or null.
    /// </summary>
    public Cell? CellAt(float x, float z) => Map?.Geometry.CellAt(x, z);

    /// <summary>
    /// The terrain or water point under a screen position, or null.
    /// </summary>
    public override Vector3? Pick(Vector2 screen) =>
        Map?.Geometry.Raycast(Camera.ProjectRayOrigin(screen), Camera.ProjectRayNormal(screen), Camera.Far);

    protected override void ReportWorld(List<string> lines)
    {
        if (Map is { } m)
            lines.Add($"{m.Map.Info.Name} ({m.Path}): {m.Map.Width} × {m.Map.Height} cells, water preset {m.Water?.Name ?? "none"}");
    }

    protected override void ReportWorldProblems(List<string> lines)
    {
        if (Map is { } m) lines.AddRange(m.Log);
    }
}
