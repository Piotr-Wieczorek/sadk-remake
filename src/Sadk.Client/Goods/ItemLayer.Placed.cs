using Godot;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// The items an owner places itself (<see cref="Characters.IPlacedItems"/>): a water street's boat and paddle and the cargo a
/// carrier carries in the boat (<c>CharacterCarrier::Update</c> S 006c9250, <c>UpdateAttachedItem</c> S 006c8ee0). Such an
/// item is in no pile, never falls and is skipped by the per-frame holder update (the record's <c>+0x58</c>).
/// </summary>
public sealed partial class ItemLayer : Characters.IPlacedItems
{
    public bool CreatePlaced(long id, string good)
    {
        if (!Create(id, good)) return false;
        var r = records[id];
        r.Placed = true;
        r.Hidden = true;
        return true;
    }

    public bool CreateModel(long id, string mesh, string? texture)
    {
        if (map is null || visuals is null || records.ContainsKey(id)) return false;
        var visual = visuals.Model(mesh, texture);
        string good = "(model) " + mesh;
        if (!keys.TryGetValue(good, out int key)) keys[good] = key = keys.Count;
        records[id] = new ItemRecord { Id = id, Good = good, Key = key, Visual = visual, Placed = true, Hidden = true };
        return visual is not null;
    }

    public Aabb? BoundsOf(long id) => records.TryGetValue(id, out var r) ? r.Visual?.Bounds : null;

    public void Place(long id, Transform3D world, bool visible)
    {
        if (!records.TryGetValue(id, out var r) || !r.Placed) return;
        SetWorld(r, world);
        if (r.Hidden != !visible)
        {
            r.Hidden = !visible;
            Refresh(r);
        }
    }

    public void SetVisible(long id, bool visible)
    {
        if (!records.TryGetValue(id, out var r) || !r.Placed || r.Hidden == !visible) return;
        r.Hidden = !visible;
        Refresh(r);
    }

    public bool PlaceHeld(long character, bool placed)
    {
        if (!held.TryGetValue(character, out long id) || !records.TryGetValue(id, out var r)) return false;
        if (r.Placed == placed) return true;
        r.Placed = placed;
        // back in the hands: the holder update moves it to the bone again from the next frame on
        if (!placed) moving.Add(r);
        return true;
    }

    public void PlaceHeldAt(long character, Transform3D world)
    {
        if (held.TryGetValue(character, out long id) && records.TryGetValue(id, out var r) && r.Placed) SetWorld(r, world);
    }

    public void DestroyPlaced(long id) => Destroy(id);
}
