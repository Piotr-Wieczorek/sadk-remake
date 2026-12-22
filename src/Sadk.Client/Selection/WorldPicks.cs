using Sadk.Engine;
using Core.Game.Navy;
using Godot;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the mouse ray hits for a world click or the hover tooltip (<c>nGame::Cursor::SelectAtCursor</c> S 00788370,
/// <c>nMenu::Game::UpdateWorldHoverTooltip</c> S 005ef740): the building (<c>PickVisibleEntityAtMouse</c> S 00787cc0), the ship
/// (<c>PickShipAtMouse</c> S 00787a30) and the sea route whose buoy is hit (<c>PickShipRouteAtMouse</c> S 00787b00); none for
/// each that is not hit.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct WorldHits(EntityId Building, EntityId Ship, EntityId Route)
{
    public static WorldHits None => new(EntityId.None, EntityId.None, EntityId.None);
}

/// <summary>
/// The map-object layer's object list as the world picks walk it (<c>ai::render::MapObjLayer</c> +0x3c, ingame-ui.md §3.5,
/// camera-input-cutscenes.md §3.10): of the objects in it, the picks consider the kinds 6 (a building's render object,
/// <c>S2CG::Building::ctor</c> S 006ac810 writes 6) and 8 (a route buoy, <c>S2CG::RouteBuoy::ctor</c> S 006dbb90: the landscape
/// element type <c>routeBuoy</c>, <c>MapObjDefs_ParseLandscapeElement</c> S 0068f4b2). The order is the list's: an object is
/// appended when it is made (<c>MapObjLayer::AddObject</c> S 0068d330 from <c>Scene::OnBuildingCreated</c> S 00681520;
/// <c>MapObjLayer::AddInstance</c> S 0068dd40 from <c>Scene::OnSeaRouteCreated</c> S 00683040: the buoy at the path's first
/// cell, then the one at its last cell when both harbours are set) and taken out by moving the last object into its place
/// (<c>MapObjLayer::RemoveObject</c> S 0068cff0; <c>Scene::OnBuildingRemoved</c> S 00681560, <c>Scene::OnSeaRouteRemoved</c>
/// S 00683260 the start buoy first). Fed with the published tick records in order (the world's build publishes its objects
/// in the original's post-load order).
/// <para>
/// [TODO] S 0068cff0: the original's list also holds every other landscape-element instance (flags, trees, stones, fields,
/// gates, harbour places; <c>AddInstance</c>), whose removals move the list's last object into their place too; only the
/// kinds the picks read are kept here, so after such a removal a building or buoy can stand later in the remake's order than
/// in the original's. The original's removal of an object that is not in the list drops the list's last object
/// (<c>RemoveObject</c> without a match: <c>count − 1</c>); here nothing happens.
/// </para>
/// </summary>
public sealed class MapObjectPickList
{
    /// <summary>
    /// The object kind of a building's render object (<c>S2CG::Building +0x04</c>).
    /// </summary>
    public const int BuildingKind = 6;

    /// <summary>
    /// The object kind of a route buoy (<c>InstanceMesh +0x04</c> of a <c>RouteBuoy</c>).
    /// </summary>
    public const int BuoyKind = 8;

    /// <summary>
    /// One object: its kind, the entity it stands for (the building, the sea route) and, for a buoy, which end (0 the path's
    /// first cell, 1 its last).
    /// </summary>
    public readonly record struct Entry(int Kind, EntityId Id, int End);

    readonly List<Entry> entries = new();
    // a building's anchor cell and owner, fixed for its life (a conquest makes another building)
    readonly Dictionary<EntityId, (MapPos Cell, int Owner)> buildings = new();

    /// <summary>
    /// The anchor cell and the owner of a building in the list, as its record gave them.
    /// </summary>
    public bool TryBuilding(EntityId id, out MapPos cell, out int owner)
    {
        bool found = buildings.TryGetValue(id, out var b);
        (cell, owner) = found ? b : (MapPos.None, -1);
        return found;
    }

    /// <summary>
    /// The objects in the list's order.
    /// </summary>
    public IReadOnlyList<Entry> Entries => entries;

    /// <summary>
    /// One event of a published tick record.
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            case BuildingAdded b:
                entries.Add(new Entry(BuildingKind, b.Id, 0));
                buildings[b.Id] = (b.Cell, b.Owner);
                break;
            case ShipRouteAdded r when r.Path.Count > 0:
                entries.Add(new Entry(BuoyKind, r.Id, 0));
                if (r.Linked) entries.Add(new Entry(BuoyKind, r.Id, 1));
                break;
            case EntityRemoved x when x.Kind == EntityKind.Building:
                Remove(new Entry(BuildingKind, x.Id, 0));
                buildings.Remove(x.Id);
                break;
            case EntityRemoved x when x.Kind == EntityKind.ShipRoute:
                Remove(new Entry(BuoyKind, x.Id, 0));
                Remove(new Entry(BuoyKind, x.Id, 1));
                break;
        }
    }

    // MapObjLayer::RemoveObject S 0068cff0: the last object moves into the place of the one taken out
    void Remove(Entry e)
    {
        int i = entries.IndexOf(e);
        if (i < 0) return;
        entries[i] = entries[^1];
        entries.RemoveAt(entries.Count - 1);
    }
}

/// <summary>
/// The world's ray picks, ported from the original's: the map-object pick of buildings and route buoys, and the ship pick. The
/// ray is the original's pick ray (<c>CGraphicDevice::BuildPickRay</c> S 004d9ae0: from the camera's eye along the normalised
/// direction through the pixel), here Godot's camera ray through the mouse.
/// </summary>
public static class WorldPicks
{
    /// <summary>
    /// <c>Ray::IntersectAABB</c> S 006ec680, the slab test: per axis, a ray parallel to the slab misses when its origin lies below
    /// the minimum or not below the maximum; otherwise the entry and exit distances narrow, and the ray misses when they cross or
    /// the exit lies behind the origin (below 0). The ray's length plays no part.
    /// </summary>
    public static bool RayHitsBox(Vector3 origin, Vector3 dir, Aabb box)
    {
        float tMin = -float.MaxValue, tMax = float.MaxValue;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = dir[axis], lo = box.Position[axis], hi = box.End[axis];
            if (d == 0f)
            {
                if (o < lo) return false;
                // the parity of (max < origin) | (max == origin) << 6: one of them set misses
                if (hi < o || hi == o) return false;
                continue;
            }
            float inv = 1f / d;
            float t0 = inv * (lo - o), t1 = (hi - o) * inv;
            if (t1 < t0) (t0, t1) = (t1, t0);
            if (tMin < t0) tMin = t0;
            if (t1 < tMax) tMax = t1;
            if (tMax < tMin) return false;
            if (tMax < 0f) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>Pick_MapObjectAtScreenPos</c> S 0068c920: the first object of the list, in its order, of the kinds 6 or 8 whose world box
    /// (vtable slot 2, <c>InstanceMesh::GetWorldBounds</c> S 006db600 / <c>Building::GetWorldBounds</c> S 006ab270: the local box
    /// turned by the world matrix) the ray meets and whose own ray test (slot 9, <paramref name="ownTest"/>) passes: a buoy's
    /// always passes (S 0041eca0 returns true); a building's tests its model (<see cref="OwnTest"/>). An object whose box is hit
    /// but whose own test fails does not end the walk. Null when none is hit. <paramref name="bounds"/> gives an object's world
    /// box, null for one that has no render object.
    /// </summary>
    public static MapObjectPickList.Entry? MapObject(MapObjectPickList list, Func<MapObjectPickList.Entry, Aabb?> bounds,
        Func<MapObjectPickList.Entry, bool> ownTest, Vector3 origin, Vector3 dir)
    {
        var entries = list.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e.Kind is not (MapObjectPickList.BuildingKind or MapObjectPickList.BuoyKind)) continue;
            if (bounds(e) is not { } box || !RayHitsBox(origin, dir, box)) continue;
            if (!ownTest(e)) continue;
            return e;
        }
        return null;
    }

    /// <summary>
    /// <see cref="MapObject(MapObjectPickList, Func{MapObjectPickList.Entry, Aabb?}, Func{MapObjectPickList.Entry, bool}, Vector3, Vector3)"/>
    /// with the renderer's boxes and own tests (<see cref="Bounds"/>, <see cref="OwnTest"/>), as the cursor's pick asks it
    /// every frame: without the two delegates and their closure.
    /// </summary>
    internal static MapObjectPickList.Entry? MapObject(MapObjectPickList list, MapRenderer renderer, Vector3 origin, Vector3 dir)
    {
        var entries = list.Entries;
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e.Kind is not (MapObjectPickList.BuildingKind or MapObjectPickList.BuoyKind)) continue;
            if (Bounds(renderer, e) is not { } box || !RayHitsBox(origin, dir, box)) continue;
            if (!OwnTest(renderer, e, origin, dir)) continue;
            return e;
        }
        return null;
    }

    /// <summary>
    /// The own ray test of a pick-list object (vtable slot 9): a buoy's passes (<c>InstanceMesh</c> slot 9, S 0041eca0 returns
    /// true); a building's tests its model (<see cref="BuildingLayer.RayHits"/>, <c>S2CG::Building::Render</c> S 006aae60).
    /// </summary>
    public static bool OwnTest(MapRenderer renderer, MapObjectPickList.Entry e, Vector3 origin, Vector3 dir) => e.Kind switch
    {
        MapObjectPickList.BuildingKind => renderer.Services.Get<IBuildingPlaces>()?.RayHits(e.Id.Value, origin, dir) ?? false,
        _ => true,
    };

    /// <summary>
    /// The world box of a pick-list object: a building's (<see cref="BuildingLayer.PickBounds"/>, <c>Building::GetWorldBounds</c>
    /// S 006ab270), a buoy's map object (its mesh's box turned by its transform).
    /// </summary>
    public static Aabb? Bounds(MapRenderer renderer, MapObjectPickList.Entry e) => e.Kind switch
    {
        MapObjectPickList.BuildingKind => renderer.Services.Get<IBuildingPlaces>()?.PickBounds(e.Id.Value),
        MapObjectPickList.BuoyKind => renderer.Services.Get<IObjectPlaces>()?.WorldBounds(new ObjectId(e.Id.Value, e.End)),
        _ => null,
    };

    /// <summary>
    /// <c>PickVisibleEntityAtMouse</c> S 00787cc0: the map-object pick's first hit counts only when it is a building (kind 6);
    /// the building is dropped when its owner has not explored its anchor cell (<c>NMap::Exploration::IsExplored</c> with the
    /// building's own owner, not the local player). None otherwise. The building's cell and owner are those of its record
    /// (<see cref="MapObjectPickList.TryBuilding"/>), the exploration the map's as the interface is shown it: no read of the
    /// live world.
    /// <para>[TODO] S 00787cc0: the hit also has to report 0 from its slot 1 (<c>S2CG::Building +0xc0</c>, hidden); the remake's
    /// building layer has no such flag, so it is not tested.</para>
    /// </summary>
    public static EntityId Building(MapObjectPickList.Entry? hit, MapObjectPickList list, IMapView? map)
    {
        if (hit is not { Kind: MapObjectPickList.BuildingKind } h) return EntityId.None;
        if (list.TryBuilding(h.Id, out var cell, out int owner) && map is not null && map.InMap(cell) && owner >= 0 && !map.IsExplored(cell, owner))
            return EntityId.None;
        return h.Id;
    }

    /// <summary>
    /// <c>PickShipRouteAtMouse</c> S 00787b00: the map-object pick's first hit counts only when it is a route buoy (kind 8); its
    /// unique names the route (<c>ShipRouteList::FindByUnique</c> S 005b75a0: a buoy stands in the list while its route does,
    /// and the selection's question tests the route again where the world is, <see cref="SelectionRules"/>). None
    /// otherwise.
    /// </summary>
    public static EntityId Route(MapObjectPickList.Entry? hit) => hit is { Kind: MapObjectPickList.BuoyKind } h ? h.Id : EntityId.None;

    /// <summary>
    /// <c>ShipMgr::PickShip</c> S 00697db0 through <c>ScreenPickHelper::PickLogicShip</c> S 0068ca90: of every figure whose class
    /// picks it by its hull (<see cref="CharacterPick.Hull"/>: the base game's ships) the layer draws (in its order, visible or
    /// not), the one whose bounding sphere the ray enters nearest (<see cref="SphereEntry"/>, at
    /// 0 or beyond and strictly nearer than the best so far) and whose model the ray meets (<see cref="MeshHit"/>); its logic
    /// ship, none when no ship is hit.
    /// </summary>
    public static EntityId Ship(ICharacterPlaces layer, ShipFeed? feed, Vector3 origin, Vector3 dir, double time)
    {
        float best = float.MaxValue;
        EntityId hit = EntityId.None;
        foreach (var r in layer.Records)
        {
            if (r.Visual is not { Class.Pick: CharacterPick.Hull } visual || visual.Look.Levels.Length == 0) continue;
            if (feed?.GroundOf(r.Id) is not { } ground) continue;
            var look = visual.Look;
            float t = SphereEntry(origin, dir, ground, look);
            if (!(0f <= t) || !(t < best) || !MeshHit(origin, dir, look, PickTransform(r, time))) continue;
            best = t;
            hit = new EntityId(r.Id);
        }
        return hit;
    }

    /// <summary>
    /// <c>S2CG::Ship::IntersectRayBoundingSphere</c> S 006a5020: the sphere of the ship's mesh (<c>CMesh::ComputeBoundingSphere</c>
    /// S 0076bd80 when ships.xml is read, <c>ShipMgr::LoadFromXml</c> S 00698cb0: the mean of the vertices as loaded with the
    /// model scale, the radius to the farthest one; <c>BoundingSphere::FromPointsStrided</c> S 0076b900) put at the ship's point
    /// on the ground (<c>+0x40</c>, unturned); <c>Ray::IntersectSphere</c> S 006ec570: a miss unless the discriminant is above 0,
    /// else the near distance <c>−b − √disc</c>. −1 for a miss.
    /// <para>[TODO] S 006ec570: the original takes the root with <c>Math_FastSqrt</c> S 006e8a20 (a table root, about 0.05 % high);
    /// here the exact root, which can only change which of two ships is nearer.</para>
    /// </summary>
    public static float SphereEntry(Vector3 origin, Vector3 dir, Vector3 ground, CharacterLook look)
    {
        var (centre, radius) = ScaledSphere(look);
        var c = ground + centre;
        var oc = origin - c;
        float b = oc.Y * dir.Y + oc.X * dir.X + oc.Z * dir.Z;
        float disc = b * b - ((oc.Y * oc.Y + oc.X * oc.X + oc.Z * oc.Z) - radius * radius);
        if (!(disc > 0f)) return -1f;
        return -b - MathF.Sqrt(disc);
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CharacterLook, Sphere> spheres = new();

    sealed class Sphere(Vector3 centre, float radius)
    {
        public readonly Vector3 Centre = centre;
        public readonly float Radius = radius;
    }

    // the sphere of the first level's vertices scaled by the look's model scale (the original scales them when it loads the mesh)
    static (Vector3 Centre, float Radius) ScaledSphere(CharacterLook look)
    {
        var s = spheres.GetValue(look, l =>
        {
            var scaled = l.Levels[0].Positions.Select(p => p * l.Scale).ToArray();
            var (c, r) = HoverPicks.Sphere(scaled);
            return new Sphere(c, r);
        });
        return (s.Centre, s.Radius);
    }

    /// <summary>
    /// The ship's world matrix as <c>Ship::UpdateVisuals</c> S 006a5cc0 builds it (<c>+0x78</c>): its turn and drawn place from the
    /// character layer, with the swell's tilt and lift of this moment (<see cref="ShipSwell.Tilt"/>), without the model scale
    /// (the original scales the vertices, not the matrix).
    /// </summary>
    public static Transform3D PickTransform(CharacterRecord r, double time)
    {
        var (tilt, lift) = r.InstanceTime is { } start ? ShipSwell.Tilt(r.InstanceValue, start, time) : (Basis.Identity, 0f);
        var yaw = r.Transform.Basis.Orthonormalized();
        return new Transform3D(yaw * tilt, r.Transform.Origin + new Vector3(0, lift, 0));
    }

    /// <summary>
    /// <c>S2CG::Ship::IntersectRay</c> S 006a4be0 → <c>PickMesh::IntersectRay</c> S 0076ff90 on the ship's pick mesh (built from
    /// the hull mesh as loaded, without a pose: <c>PickMesh::BuildFromMesh</c> S 0076fe00 with no bone source): the ray taken into
    /// the mesh's space by the inverse world matrix (<c>Ray::Transform</c> S 006ec4c0: the direction not normalised again), then
    /// every triangle of the index buffer in order until one is crossed (<see cref="CrossesTriangle"/>).
    /// </summary>
    public static bool MeshHit(Vector3 origin, Vector3 dir, CharacterLook look, Transform3D world)
    {
        var inv = world.AffineInverse();
        var o = inv * origin;
        var d = inv.Basis * dir;
        var mesh = look.Levels[0];
        float s = look.Scale;
        foreach (var surface in mesh.Surfaces)
        {
            var idx = surface.Indices;
            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                var p0 = mesh.Positions[idx[i]] * s;
                var p1 = mesh.Positions[idx[i + 1]] * s;
                var p2 = mesh.Positions[idx[i + 2]] * s;
                if (CrossesTriangle(o, d, new Vector3(p0.X, p0.Y, p0.Z), new Vector3(p1.X, p1.Y, p1.Z), new Vector3(p2.X, p2.Y, p2.Z))) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// <c>Ray::IntersectTriangle</c> S 006ec8a0 with culling off: the barycentric test of the ray's line against the triangle
    /// (the determinant within ±0.0001 misses; <c>u</c> below 0 or above 1, <c>v</c> below 0 or <c>u + v</c> above 1 miss). The
    /// distance along the ray is not tested, so a triangle behind the origin counts.
    /// </summary>
    public static bool CrossesTriangle(Vector3 o, Vector3 d, Vector3 v0, Vector3 v1, Vector3 v2)
    {
        float e1x = v1.X - v0.X, e1y = v1.Y - v0.Y, e1z = v1.Z - v0.Z;
        float e2x = v2.X - v0.X, e2y = v2.Y - v0.Y, e2z = v2.Z - v0.Z;
        float px = d.Y * e2z - e2y * d.Z;
        float py = e2x * d.Z - d.X * e2z;
        float pz = d.X * e2y - d.Y * e2x;
        float det = pz * e1z + px * e1x + py * e1y;
        if (-0.0001f < det && det < 0.0001f) return false;
        float inv = 1f / det;
        float tx = o.X - v0.X, ty = o.Y - v0.Y, tz = o.Z - v0.Z;
        float u = (ty * py + tx * px + tz * pz) * inv;
        if (u < 0f || !(u <= 1f)) return false;
        float qx = ty * e1z - tz * e1y;
        float qy = e1x * tz - tx * e1z;
        float qz = tx * e1y - ty * e1x;
        float v = (d.Z * qz + d.X * qx + d.Y * qy) * inv;
        return 0f <= v && v + u <= 1f;
    }

    /// <summary>
    /// A ship's world box (<c>S2CG::Ship::GetWorldBounds</c>: the hull mesh's box as loaded, turned by the world matrix), for its
    /// picture in the ship-route box (<c>ScreenPickHelper::RenderShipPreview</c> S 0068cb60); null for a ship that is not drawn.
    /// </summary>
    public static Aabb? ShipBounds(ICharacterPlaces layer, long ship, double time)
    {
        if (layer.Get(ship) is not { Visual: { } visual } r || visual.Look.Levels.Length == 0) return null;
        var (min, max) = visual.Look.Levels[0].Bounds;
        float s = visual.Look.Scale;
        var box = new Aabb(new Vector3(min.X, min.Y, min.Z) * s, new Vector3(max.X - min.X, max.Y - min.Y, max.Z - min.Z) * s);
        return PickTransform(r, time) * box;
    }
}
