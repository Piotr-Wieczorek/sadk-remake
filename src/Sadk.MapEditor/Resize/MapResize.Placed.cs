using Core.Game.Chests;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Formats.Map;

namespace Core.MapEditor.Resize;

/// <remarks>
/// The buildings, ships and chests of the resized map (docs/remake/map-editor.md §3.5, §6). They are not moved as a section: their
/// object list's sections place them again (<see cref="Objects.BuildingSection"/>, <see cref="Objects.ShipSection"/>,
/// <see cref="Objects.ChestSection"/>, <see cref="Objects.ObjectSection.Carry"/>).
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
    /// Whether the new edge cuts a slot's start position off (its player has none on the new map), by the old map's start positions.
    /// </summary>
    internal static bool SlotCut(S2mMap old, ResizePlan plan, int slot) =>
        slot < old.Info.StartPositions.Count && !plan.InNew(plan.CellToNew(Pos(old.Info.StartPositions[slot])));
}
