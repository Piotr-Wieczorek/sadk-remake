using Core.Game.Defs;
using Core.Game.Rendering.Objects;
using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// Map objects (docs/remake/renderer.md §4, §12): the map's deposits, doodads, spawns, harbour places and sea route
/// buoys, placed as the original's MapObjLayer places them, drawn in region batches with stable slots, each object
/// addressable by its identity through <see cref="Objects"/>. Animals are characters and come with the GPU skinning
/// (renderer.md §9); they are not drawn here.
/// </summary>
public sealed partial class MapRenderer
{
    MapObjectLayer? objects;
    bool objectsBlendedFoliage;
    int objectsRegionBlocks;
    int objectsPlaced;

    /// <summary>
    /// The map objects of the shown map, or null without a map: add, remove and change objects by identity there.
    /// </summary>
    public MapObjectLayer? Objects => objects;

    partial void ShowObjects(MapData map)
    {
        var visuals = new ObjectVisuals(Context, map.Settings, ShaderMap.Parse(Context.Document("shaders/fx-map.xml")), Settings.BlendedFoliage);
        objectsBlendedFoliage = Settings.BlendedFoliage;
        objectsRegionBlocks = Settings.RegionBlocks;
        objects = new MapObjectLayer(this, map, visuals, Settings.RegionBlocks);
        AddChild(objects.Root);

        // the elements the original's code names itself (core.game's visuals/map-objects.xml)
        var fixedNames = Context.Document("visuals/map-objects.xml")?.Root?.Elements("Fixed")
            .Where(f => f.Attribute("id") is not null)
            .ToDictionary(f => (string)f.Attribute("id")!, f => (string?)f.Attribute("element"), StringComparer.Ordinal)
            ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        var registry = map.Registry;
        string? Gfx<T>(string kind, int id, Func<T, string> gfx) where T : class =>
            registry.TryGetByOriginalId(kind, id, out var e) && e.Definition is T d ? gfx(d) : null;
        var names = new PlacementNames(
            id => Gfx<DepositDef>(BaseKinds.Deposit, id, d => d.GfxName),
            id => Gfx<DoodadDef>(BaseKinds.Doodad, id, d => d.GfxName),
            id => Gfx<SpawnPointTypeDef>(BaseKinds.SpawnPointType, id, d => d.GfxName),
            fixedNames.GetValueOrDefault("seaRouteEnd"), fixedNames.GetValueOrDefault("harbor"));
        var g = map.Geometry;
        var grid = new PlacementGrid(map.Map.VertexWidth, map.Map.VertexHeight, g.StepX, g.StepZ, g.OriginX, g.OriginZ, g.WaterY, g.HeightAt);
        var placed = MapObjectPlacement.Place(map.Map, map.Settings.Elements, names, grid, map.Settings.StreetWidth);
        foreach (var (name, count) in placed.Missing) objects.Missing[name] = objects.Missing.GetValueOrDefault(name) + count;
        objectsPlaced = placed.Objects.Count;
        foreach (var o in placed.Objects)
        {
            // D3DX RotationY(yaw) in the left-handed world is a turn by -yaw about Godot's y; the scale is in the model's axes
            var basis = new Basis(Vector3.Up, -o.Yaw) * Basis.FromScale(new Vector3(o.ScaleX, o.ScaleY, o.ScaleZ));
            objects.AddObject(o.Id, o.Element, new Transform3D(basis, new Vector3(o.X, o.Y, o.Z)), $"{o.List} {o.Index}");
        }
    }

    partial void ClearObjects()
    {
        objects?.Free();
        objects = null;
    }

    partial void FrameObjects(double delta) => objects?.Frame(-Camera.GlobalTransform.Basis.Z, GetWorld3D().Scenario);

    partial void ApplyObjectSettings()
    {
        // what changes the batches rebuilds them
        if (Map is not { } map || objects is null) return;
        if (Settings.BlendedFoliage == objectsBlendedFoliage && Settings.RegionBlocks == objectsRegionBlocks) return;
        ClearObjects();
        ShowObjects(map);
    }

    partial void ReportObjects(List<string> lines)
    {
        if (objects is null) return;
        var drawn = objects.Records.Where(r => r.Visual is not null).ToList();
        lines.Add($"map objects: {objectsPlaced} placed, {drawn.Count} drawn in {objects.BatchCount} batches over {objects.RegionCount} regions"
                  + $", {objects.Count - drawn.Count} without a mesh (meshType none)");
        lines.Add("  by kind: " + string.Join(", ", objects.Records.GroupBy(r => r.Kind).OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => $"{k.Key} {k.Count()}")));
        if (objects.Missing.Count > 0)
            lines.Add("  not drawn: " + string.Join(", ", objects.Missing.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => $"{k.Key} ×{k.Value}")));
        foreach (var l in objects.Log) lines.Add("  " + l);
    }
}
