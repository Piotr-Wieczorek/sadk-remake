using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// One placed map object: its identity, the landscape element that draws it, and its transform in Godot's axes (the
/// original's z negated): position, the yaw drawn in the original's axes, and the three scales.
/// </summary>
/// <param name="Id">the object's identity</param>
/// <param name="Element">the landscape element's name (<c>map_objects.xml</c>)</param>
/// <param name="List">the map list it comes from</param>
/// <param name="Index">its index in that list</param>
/// <param name="X">Godot x</param>
/// <param name="Y">Godot y: the terrain's height at the final position, or the water level for <c>alignOnWater</c></param>
/// <param name="Z">Godot z</param>
/// <param name="Yaw">the yaw in radians as the original draws it: D3DX <c>RotationY(Yaw)</c>, a Godot turn by <c>-Yaw</c></param>
/// <param name="ScaleX">the scale along the model's x</param>
/// <param name="ScaleY">the scale along the model's y</param>
/// <param name="ScaleZ">the scale along the model's z</param>
/// <param name="MeshNone">the element says <c>meshType="none"</c>: placed (its draws are taken), never drawn</param>
public sealed record PlacedObject(ObjectId Id, string Element, MapObjectList List, int Index, float X, float Y, float Z,
    float Yaw, float ScaleX, float ScaleY, float ScaleZ, bool MeshNone)
{
    /// <summary>
    /// The yaw of its draw, which <see cref="Yaw"/> is unless the map gives the object a direction
    /// (<see cref="PlacementRequest.Direction"/>).
    /// </summary>
    public float DrawnYaw { get; init; }
}

/// <summary>
/// The vertex grid as the placement needs it: the original's x and z of a vertex, the terrain height at a Godot point
/// and the water level (<c>MapGeometry</c> without Godot types).
/// </summary>
public sealed record PlacementGrid(int VertexWidth, int VertexHeight, float StepX, float StepZ, float OriginX, float OriginZ,
    float WaterY, Func<float, float, float> HeightAt)
{
    public float D3DX(int vx, int vy) => vx * StepX + OriginX + ((vy & 1) != 0 ? StepX / 2 : 0);
    public float D3DZ(int vy) => vy * StepZ + OriginZ;
}

/// <summary>
/// The names that link the map's objects to landscape elements: the gfx names of its logic objects (the registry's
/// <c>GfxName</c> of a deposit, doodad and spawn point type by its original id; null where the registry has no entry),
/// and the elements the original's code names itself for sea route ends and harbours (<see cref="MapObjectVisuals"/>; null
/// when none is named).
/// </summary>
public sealed record PlacementNames(Func<int, string?> Deposit, Func<int, string?> Doodad, Func<int, string?> Spawn,
    FixedElement? SeaRouteEnd, FixedElement? Harbor, FixedElement? Flag = null, FixedElement? HarborFlag = null);

/// <summary>
/// The result of placing a map's objects: every object with an element (in placement order), and the gfx names
/// without one with their counts.
/// </summary>
public sealed record PlacementResult(List<PlacedObject> Objects, Dictionary<string, int> Missing);

/// <summary>
/// A map object to place: its identity, the list it belongs to (which decides how its element is found), its type's
/// original id (deposits, doodads, spawn points), the vertex it stands on, a label for the reports and its owner (a flag's
/// player, whose colour tints it; −1 for none).
/// </summary>
public readonly record struct PlacementRequest(ObjectId Id, MapObjectList List, int Index, int TypeId, int Vx, int Vy, string What, int Owner = -1)
{
    /// <summary>
    /// The direction the map gives it (<see cref="EntityAdded.Direction"/>): its yaw in degrees, in place of the drawn one; null for
    /// none. The draws are taken all the same, so every other object stands as without it.
    /// </summary>
    public int? Direction { get; init; }
}

/// <summary>
/// Places map objects one by one, as the original's <c>MapObjLayer</c> receives them, with the draws of one stream
/// (<see cref="MapObjectPlacement"/>): the same requests in the same order give the same objects.
/// </summary>
public sealed class MapObjectPlacer
{
    readonly ParkMiller rng = new(MapObjectPlacement.Seed);
    readonly IReadOnlyDictionary<string, LandscapeElement> elements;
    readonly PlacementNames names;
    readonly PlacementGrid grid;
    readonly float? streetWidth;

    /// <param name="elements">the landscape elements by name (<c>map_objects.xml</c>)</param>
    /// <param name="names">the links from the objects to elements</param>
    /// <param name="grid">the vertex grid</param>
    /// <param name="streetWidth"><c>graphics.xml &lt;Street width&gt;</c>, null when the files give none</param>
    /// <param name="missing">where the misses are counted (a new table when null)</param>
    public MapObjectPlacer(IReadOnlyDictionary<string, LandscapeElement> elements, PlacementNames names, PlacementGrid grid, float? streetWidth,
        Dictionary<string, int>? missing = null)
    {
        this.elements = elements;
        this.names = names;
        this.grid = grid;
        this.streetWidth = streetWidth;
        Missing = missing ?? new Dictionary<string, int>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Gfx names (or reasons) without an element, with their counts.
    /// </summary>
    public Dictionary<string, int> Missing { get; }

    /// <summary>
    /// The yaw of a direction in degrees.
    /// </summary>
    public static float YawOf(int degrees) => degrees * 0.017453292f;

    // Math_Random_NextUnitFloat S 006ec410: (next % 1000001) / 1000000, rounded to float
    float NextUnit() => (float)((rng.Next() % 1000001) / 1000000.0);

    /// <summary>
    /// The object of a request, or null when its element is not found (no draws are taken then).
    /// </summary>
    public PlacedObject? Place(PlacementRequest r)
    {
        var (gfx, shift) = r.List switch
        {
            MapObjectList.Route => (names.SeaRouteEnd?.Element, names.SeaRouteEnd?.StreetShift ?? false),
            MapObjectList.Harbor => (names.Harbor?.Element, names.Harbor?.StreetShift ?? false),
            MapObjectList.Flag => (names.Flag?.Element, names.Flag?.StreetShift ?? false),
            MapObjectList.HarborFlag => (names.HarborFlag?.Element, names.HarborFlag?.StreetShift ?? false),
            MapObjectList.Deposit => (names.Deposit(r.TypeId), false),
            MapObjectList.Doodad => (names.Doodad(r.TypeId), false),
            MapObjectList.Spawn => (names.Spawn(r.TypeId), false),
            _ => ((string?)null, false),
        };
        if (gfx is null || !elements.TryGetValue(gfx, out var e))
        {
            var k = gfx ?? $"(no gfx name: {r.What})";
            Missing[k] = Missing.GetValueOrDefault(k) + 1;
            return null;
        }
        int vx = Math.Clamp(r.Vx, 0, grid.VertexWidth - 1), vy = Math.Clamp(r.Vy, 0, grid.VertexHeight - 1);
        float x = grid.D3DX(vx, vy), z = grid.D3DZ(vy);                  // the original's axes
        if (shift && streetWidth is { } street)
        {
            uint i = (uint)(vy * grid.VertexWidth + vx);
            uint u = unchecked(i * 0x3a ^ i * 0x74000);
            float f = unchecked((0x3434b6 - (u * u * 0x4bd9 + 0x2e48d) * u) & 0x4b746f) / 3354521.0f;
            z += f <= 0.5f ? -street * 1.3f : street * 1.3f;
        }
        else if (shift)
        {
            const string k = "(not shifted off the street: graphics.xml gives no <Street width>)";
            Missing[k] = Missing.GetValueOrDefault(k) + 1;
        }
        x += e.Offset[0];
        z += e.Offset[1];
        float rot0 = (int)e.Rot[0] * 0.017453292f, rot1 = (int)e.Rot[1] * 0.017453292f;   // read as integer degrees
        float yaw = NextUnit() * (rot1 - rot0) + rot0;
        float sx = NextUnit() * (e.ScaleX[1] - e.ScaleX[0]) + e.ScaleX[0];
        float sy = NextUnit() * (e.ScaleY[1] - e.ScaleY[0]) + e.ScaleY[0];
        float sz = NextUnit() * (e.ScaleZ[1] - e.ScaleZ[0]) + e.ScaleZ[0];
        float y = grid.HeightAt(x, -z);
        if (e.AlignOnWater && y <= grid.WaterY) y = grid.WaterY;
        return new PlacedObject(r.Id, e.Name, r.List, r.Index, x, y, -z, r.Direction is { } d ? YawOf(d) : yaw, sx, sy, sz, e.MeshNone)
            { DrawnYaw = yaw };
    }
}

/// <summary>
/// Where the original puts a map's landscape objects (sadk-resurrected docs/sim/rendering.md §3.11; renderer.md §12).
/// <list type="bullet">
/// <item><description>The model of a logic object is the landscape element whose name equals its gfx name exactly
/// (MapObjLayer::SpawnLandscapeObject S 00690240: case-sensitive compare; no match draws nothing and takes no random
/// numbers).</description></item>
/// <item><description>The instance as MapObjLayer::AddInstance S 0068dd40 builds it: flags and harbour places (its object
/// kinds 1 and 9; here the fixed elements marked <c>StreetShift</c>) shifted by ±1.3 street widths on z by a hash of the
/// vertex, the element's offset, a yaw from
/// one draw and a per-axis scale from three, world = scale · rotationY · translation (row vectors), the height taken at
/// the final position and, with <c>alignOnWater</c>, raised to the water level when below it.</description></item>
/// <item><description>The draws come from the static Park-Miller generator S 0088d4ec, seeded 0x5432ACE0 at program start
/// (S 007cab10) and never reseeded; seeded here per map, which matches the original's first map after a start.</description></item>
/// <item><description>The order the objects reach the renderer fixes the draws (NLogic::System::PostLoad S 005273d0): the sea
/// routes (a buoy on the first cell, and on the last when both harbour ends are set, S 00683040), the harbours, the
/// deposits in file order with growth ≥ 0 (<c>Deposit::PostLoad</c> S 00542f00), the doodads (the static, temporary and
/// blocking lists, each by ascending id), the spawns. In a match the simulation's <c>EntityAdded</c> events come in that
/// order (<see cref="SimulationObjects"/>); the map view reads the lists itself (<see cref="Requests"/>).</description></item>
/// <item><description>Constants of the original's code, with their evidence: the seed, the order, the flag shift's hash
/// (0x3a, 0x74000, 0x3434b6, 0x4bd9, 0x2e48d, 0x4b746f, 3354521, the threshold 0.5 and 1.3 street widths, S 0068dd40),
/// the rotation range read as integer degrees (S 0068dd40), the unit draw (S 006ec410).</description></item>
/// </list>
/// </summary>
public static class MapObjectPlacement
{
    /// <summary>
    /// The generator's seed (S 007cab10).
    /// </summary>
    public const uint Seed = 0x5432ACE0;

    /// <param name="map">the map</param>
    /// <param name="elements">the landscape elements by name (<c>map_objects.xml</c>)</param>
    /// <param name="names">the links from the map's objects to elements</param>
    /// <param name="grid">the vertex grid</param>
    /// <param name="streetWidth"><c>graphics.xml &lt;Street width&gt;</c>; null when the files give none: the objects that
    /// would be shifted by it are not shifted, and <c>Missing</c> says so</param>
    public static PlacementResult Place(S2mMap map, IReadOnlyDictionary<string, LandscapeElement> elements, PlacementNames names,
        PlacementGrid grid, float? streetWidth) => Place(Requests(map), elements, names, grid, streetWidth);

    /// <summary>
    /// Places requests in their order with one stream of draws.
    /// </summary>
    public static PlacementResult Place(IEnumerable<PlacementRequest> requests, IReadOnlyDictionary<string, LandscapeElement> elements,
        PlacementNames names, PlacementGrid grid, float? streetWidth)
    {
        var placer = new MapObjectPlacer(elements, names, grid, streetWidth);
        var objects = new List<PlacedObject>();
        foreach (var r in requests)
            if (placer.Place(r) is { } o) objects.Add(o);
        return new PlacementResult(objects, placer.Missing);
    }

    /// <summary>
    /// A map's objects in the order the original's post-load hands them to the renderer.
    /// </summary>
    public static IEnumerable<PlacementRequest> Requests(S2mMap map)
    {
        for (int k = 0; k < map.Routes.Count; k++)
        {
            var r = map.Routes[k];
            if (r.Path.Count == 0) continue;
            var v = HexGrid.SampleVertex(new MapPos(r.Path[0].X, r.Path[0].Y));
            yield return new PlacementRequest(ObjectId.FromMap(r.Id, MapObjectList.Route, k), MapObjectList.Route, k, 0, v.X, v.Y, "sea route end");
            if (r.HarborA is not null && r.HarborB is not null)
            {
                v = HexGrid.SampleVertex(new MapPos(r.Path[^1].X, r.Path[^1].Y));
                yield return new PlacementRequest(ObjectId.FromMap(r.Id, MapObjectList.Route, k, 1), MapObjectList.Route, k, 0, v.X, v.Y, "sea route end");
            }
        }
        for (int k = 0; k < map.Harbors.Count; k++)
        {
            var h = map.Harbors[k];
            var v = HexGrid.SampleVertex(new MapPos(h.Cell.X, h.Cell.Y));
            yield return new PlacementRequest(ObjectId.FromMap(h.Id, MapObjectList.Harbor, k), MapObjectList.Harbor, k, 0, v.X, v.Y, "harbor");
        }
        for (int k = 0; k < map.Deposits.Count; k++)
        {
            var d = map.Deposits[k];
            if (!(d.Growth >= 0)) continue;
            yield return new PlacementRequest(ObjectId.FromMap(d.Id, MapObjectList.Deposit, k), MapObjectList.Deposit, k, d.PropertyId,
                d.FinePos.X, d.FinePos.Y, $"deposit {(uint)d.PropertyId:x8}");
        }
        // the three doodad lists in turn, each by ascending id (a stable order: equal ids keep the file order)
        int offset = 0;
        foreach (var list in map.Doodads)
        {
            foreach (var (d, k) in list.Select((d, k) => (d, k)).OrderBy(p => p.d.Id ?? long.MaxValue))
                yield return new PlacementRequest(ObjectId.FromMap(d.Id, MapObjectList.Doodad, offset + k), MapObjectList.Doodad, offset + k,
                    d.PropertyId, d.FinePos.X, d.FinePos.Y, $"doodad {(uint)d.PropertyId:x8}");
            offset += list.Count;
        }
        for (int k = 0; k < map.Spawns.Count; k++)
        {
            var s = map.Spawns[k];
            var v = HexGrid.SampleVertex(new MapPos(s.Cell.X, s.Cell.Y));
            yield return new PlacementRequest(ObjectId.FromMap(s.Id, MapObjectList.Spawn, k), MapObjectList.Spawn, k, s.PropertyId, v.X, v.Y,
                $"spawn {(uint)s.PropertyId:x8}");
        }
    }
}
