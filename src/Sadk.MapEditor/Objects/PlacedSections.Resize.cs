using Core.Game.Chests;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Core.MapEditor.Resize;
using Sadk.Engine.Simulation;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Formats.Map;

namespace Core.MapEditor.Objects;

// Resize's carry-over of the buildings, ships and chests (docs/remake/map-editor.md §3.5, §6): placed freely a building goes back on
// the ground as it was levelled for it, stretched it takes the nearest place its rules allow, and what finds none is listed; each for
// the number its player has on the new map (MapCarry.SlotOf).

public sealed partial class BuildingSection
{
    /// <summary>
    /// The buildings, those that hold land first; placed freely each is an edit of its own, so one's bracket never looks at the
    /// doodads between it and the next. A tribe that no building needs any more is free again.
    /// </summary>
    public override void Carry(MapCarry carry)
    {
        var (edit, registry, plan) = (carry.Edit, carry.Registry, carry.Plan);
        var buildings = MapBuildings.Of(carry.Old);
        var types = buildings.Select(b => registry.TryGet(BaseKinds.Building, b.Type, out var t) ? t : null).ToList();
        foreach (int i in Enumerable.Range(0, buildings.Count)
                     .OrderBy(i => types[i]?.Definition is BuildingDef { Military.TerritoryBuilding: true } ? 0 : 1))
        {
            var b = buildings[i];
            if (types[i] is not { } type) continue;
            var target = plan.CellToNew(b.Cell);
            if (!plan.InNew(target) || carry.SlotOf(b.Slot) is not { } slot || !Put(carry, type, slot, target))
                carry.Note(new ResizeNote("building", MapResize.F("!core.mapeditor.placed.resize.building", NameOf(type), b.Cell.X, b.Cell.Y), b.Cell));
        }
        foreach (int slot in buildings.Select(b => carry.SlotOf(b.Slot) ?? b.Slot).Concat(buildings.Select(b => b.Slot)).Distinct())
            edit.SetTribeFixed(slot, edit.HasBuildings(slot));
    }

    static bool Put(MapCarry carry, RegistryEntry type, int slot, MapPos target)
    {
        var edit = carry.Edit;
        if (edit.TribeOf(slot) is not { } tribe || MapEditing.BuildingTypeFor(tribe, type, edit.Map.PlacementClasses) is not { } own) return false;
        if (carry.Plan.Stretch) return carry.Spiral(target, carry.Search + 2, c => edit.AddBuilding(own, slot, c).IsValid);
        var footprint = edit.Map.PlacementClasses.Footprint(target, own.As<BuildingDef>().Size).Append(HexGrid.Step(target, 1));
        if (!footprint.All(edit.Map.InMap)) return false;
        carry.NextEdit();
        return edit.PutBuilding(own, slot, target).IsValid;
    }

    /// <summary>
    /// The buildings the new edge cuts off, or whose player's start position it cuts off.
    /// </summary>
    public override IEnumerable<ResizeNote> Cut(S2mMap old, ResizePlan plan, Registry? registry)
    {
        foreach (var b in MapBuildings.Of(old))
            if (!plan.InNew(plan.CellToNew(b.Cell)) || MapResize.SlotCut(old, plan, b.Slot))
                yield return new ResizeNote("building", MapResize.F("!core.mapeditor.placed.resize.building",
                    registry?.TryGet(BaseKinds.Building, b.Type, out var type) == true ? NameOf(type!) : b.Type, b.Cell.X, b.Cell.Y), b.Cell);
    }
}

public sealed partial class ShipSection
{
    public override void Carry(MapCarry carry)
    {
        foreach (var s in MapShips.Of(carry.Old))
        {
            var target = carry.Plan.CellToNew(s.Cell);
            if (!carry.Plan.InNew(target) || carry.SlotOf(s.Slot) is not { } slot || !carry.Spiral(target, carry.Search, c => carry.Edit.AddShip(slot, c).IsValid))
                carry.Note(new ResizeNote("ship", MapResize.F("!core.mapeditor.placed.resize.ship", s.Cell.X, s.Cell.Y), s.Cell));
        }
    }

    public override IEnumerable<ResizeNote> Cut(S2mMap old, ResizePlan plan, Registry? registry)
    {
        foreach (var s in MapShips.Of(old))
            if (!plan.InNew(plan.CellToNew(s.Cell)) || MapResize.SlotCut(old, plan, s.Slot))
                yield return new ResizeNote("ship", MapResize.F("!core.mapeditor.placed.resize.ship", s.Cell.X, s.Cell.Y), s.Cell);
    }
}

public sealed partial class ChestSection
{
    public override void Carry(MapCarry carry)
    {
        foreach (var c in MapChests.Of(carry.Old))
        {
            if (!carry.Registry.TryGet(BaseKinds.Good, c.Good, out var good)) continue;
            var target = carry.Plan.CellToNew(c.Cell);
            if (!carry.Plan.InNew(target) || !carry.Spiral(target, carry.Search, at => carry.Edit.AddChest(good, c.Amount, at).IsValid))
                carry.Note(new ResizeNote("goodschest", MapResize.F("!core.mapeditor.placed.resize.chest", c.Cell.X, c.Cell.Y), c.Cell));
        }
    }

    public override IEnumerable<ResizeNote> Cut(S2mMap old, ResizePlan plan, Registry? registry)
    {
        foreach (var c in MapChests.Of(old))
            if (!plan.InNew(plan.CellToNew(c.Cell)))
                yield return new ResizeNote("goodschest", MapResize.F("!core.mapeditor.placed.resize.chest", c.Cell.X, c.Cell.Y), c.Cell);
    }
}
