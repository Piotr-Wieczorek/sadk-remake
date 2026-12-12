using Core.Game.Chests;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Core.MapEditor.Objects;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.MapEditor.Resize;

/// <remarks>
/// The buildings, ships and chests of the resized map (docs/remake/map-editor.md §3.5, §6). They are not moved as a section: placed
/// freely a building goes back on the ground as it was levelled for it, stretched it takes the nearest place its rules allow, and
/// what finds none is listed.
/// </remarks>
public static partial class MapResize
{
    /// <summary>
    /// The moved sections of the three without the objects the carry-over places itself; those of types the registry lacks stay.
    /// </summary>
    static void KeepUnknownPlaced(S2mMap map, Registry registry)
    {
        Keep(MapBuildings.SectionId, "Building", "type", BaseKinds.Building);
        Keep(MapChests.SectionId, "Chest", "good", BaseKinds.Good);
        Keep(MapShips.SectionId, "", "", "");

        void Keep(string id, string element, string attribute, string kind)
        {
            if (map.Sections.Find(id) is not { } section) return;
            var unknown = element.Length == 0 ? []
                : section.Root.Elements(element).Where(e => !registry.TryGet(kind, (string?)e.Attribute(attribute) ?? "", out _)).ToList();
            if (unknown.Count == 0) map.Sections.Remove(id);
            else map.Sections.Put(MapSection.Make(id, section.Owner, section.Version, unknown));
        }
    }

    /// <summary>
    /// The buildings, ships and chests the new edge cuts off, or whose player's start position it cuts off, one by one.
    /// </summary>
    static IEnumerable<ResizeNote> PlacedCut(S2mMap old, ResizePlan plan, Registry? registry)
    {
        var slots = new CarriedSlots(old, plan);
        foreach (var b in MapBuildings.Of(old))
            if (!plan.InNew(plan.CellToNew(b.Cell)) || slots.Of(b.Slot) is null)
                yield return new ResizeNote("building", F("!core.mapeditor.placed.resize.building",
                    registry?.TryGet(BaseKinds.Building, b.Type, out var type) == true ? BuildingSection.NameOf(type!) : b.Type, b.Cell.X, b.Cell.Y), b.Cell);
        foreach (var s in MapShips.Of(old))
            if (!plan.InNew(plan.CellToNew(s.Cell)) || slots.Of(s.Slot) is null)
                yield return new ResizeNote("ship", F("!core.mapeditor.placed.resize.ship", s.Cell.X, s.Cell.Y), s.Cell);
        foreach (var c in MapChests.Of(old))
            if (!plan.InNew(plan.CellToNew(c.Cell)))
                yield return new ResizeNote("goodschest", F("!core.mapeditor.placed.resize.chest", c.Cell.X, c.Cell.Y), c.Cell);
    }

    // the players' slots on the new map: those after a start position that is cut off move up a number, and the one cut off has no
    // player any more (null); a slot without a start position keeps its own
    sealed class CarriedSlots(S2mMap old, ResizePlan plan)
    {
        readonly bool[] stays = old.Info.StartPositions.Select(p => plan.InNew(plan.CellToNew(Pos(p)))).ToArray();

        public int? Of(int slot) => slot >= stays.Length ? slot : stays[slot] ? stays.Take(slot).Count(s => s) : null;
    }

    sealed partial class Carry
    {
        /// <summary>
        /// The buildings, then the ships and chests, before the deposits, which keep clear of them when they find new places. The
        /// buildings that hold land go first; placed freely each is an edit of its own, so one's bracket never looks at the
        /// doodads between it and the next.
        /// </summary>
        public void Placed()
        {
            var slots = new CarriedSlots(old, plan);
            var buildings = MapBuildings.Of(old);
            var types = buildings.Select(b => registry.TryGet(BaseKinds.Building, b.Type, out var t) ? t : null).ToList();
            foreach (int i in Enumerable.Range(0, buildings.Count)
                         .OrderBy(i => types[i]?.Definition is BuildingDef { Military.TerritoryBuilding: true } ? 0 : 1))
            {
                var b = buildings[i];
                if (types[i] is not { } type) continue;
                var target = plan.CellToNew(b.Cell);
                if (!plan.InNew(target) || slots.Of(b.Slot) is not { } slot || !Put(type, slot, target))
                    notes.Add(new ResizeNote("building", F("!core.mapeditor.placed.resize.building", BuildingSection.NameOf(type), b.Cell.X, b.Cell.Y), b.Cell));
            }
            // a tribe that no building needs any more is free again
            foreach (int slot in buildings.Select(b => slots.Of(b.Slot) ?? b.Slot).Concat(buildings.Select(b => b.Slot)).Distinct())
                edit.SetTribeFixed(slot, edit.HasBuildings(slot));
            foreach (var s in MapShips.Of(old))
            {
                var target = plan.CellToNew(s.Cell);
                if (!plan.InNew(target) || slots.Of(s.Slot) is not { } slot || !Spiral(target, Search, c => edit.AddShip(slot, c).IsValid))
                    notes.Add(new ResizeNote("ship", F("!core.mapeditor.placed.resize.ship", s.Cell.X, s.Cell.Y), s.Cell));
            }
            foreach (var c in MapChests.Of(old))
            {
                if (!registry.TryGet(BaseKinds.Good, c.Good, out var good)) continue;
                var target = plan.CellToNew(c.Cell);
                if (!plan.InNew(target) || !Spiral(target, Search, at => edit.AddChest(good, c.Amount, at).IsValid))
                    notes.Add(new ResizeNote("goodschest", F("!core.mapeditor.placed.resize.chest", c.Cell.X, c.Cell.Y), c.Cell));
            }
        }

        bool Put(RegistryEntry type, int slot, MapPos target)
        {
            if (edit.TribeOf(slot) is not { } tribe || MapEditing.BuildingTypeFor(tribe, type) is not { } own) return false;
            if (plan.Stretch) return Spiral(target, Search + 2, c => edit.AddBuilding(own, slot, c).IsValid);
            var footprint = Footprint.Cells(target, own.As<BuildingDef>().Size).Append(HexGrid.Step(target, 1));
            if (!footprint.All(map.InMap)) return false;
            edit.End();
            edit.Begin("!core.mapeditor.resize.title");
            return edit.PutBuilding(own, slot, target).IsValid;
        }
    }
}
