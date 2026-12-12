using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Map;

/// <summary>
/// The player slots whose tribe the map fixes (docs/remake/map-editor.md §6): a map of the remake's format with buildings of a
/// slot on it needs that slot's tribe, so nobody chooses another in the match setup. Such a slot has the tribe the map stores for
/// it (MapInfo's per slot, map-format.md §4.2); the match gives it to the player whatever the setup says. Kept in the map section
/// <see cref="SectionId"/>, one <c>FixedTribe slot="…"</c> per slot. The remake's own: the original's map files hold no buildings.
/// </summary>
[ModApi(Since = "0.3")]
public static class FixedTribes
{
    /// <summary>
    /// The map section's id.
    /// </summary>
    public const string SectionId = "core.game.slots";

    internal static MapSectionType Type { get; } = new(SectionId);

    /// <summary>
    /// The fixed slots of a map as its file holds it, each with its tribe's id: what a match setup locks. Empty for a map without
    /// any, and for a section newer than this game reads.
    /// </summary>
    public static IReadOnlyDictionary<int, int> Of(S2mMap map)
    {
        var result = new SortedDictionary<int, int>();
        if (map.Sections.Find(SectionId) is { } section && section.Version <= Type.Version)
            foreach (int slot in Slots(section))
                if (map.Info.Players[slot].Tribe is var tribe && tribe != -1) result[slot] = tribe;
        return result;
    }

    /// <summary>
    /// The slots a section names (those that exist).
    /// </summary>
    internal static IEnumerable<int> Slots(MapSection section) =>
        section.Root.Elements("FixedTribe").Select(e => (int?)e.Attribute("slot") ?? -1).Where(s => s >= 0 && s < MatchSetup.SlotCount);

    internal static IEnumerable<XElement> Content(IEnumerable<int> slots) =>
        slots.Select(s => new XElement("FixedTribe", new XAttribute("slot", s)));
}

public sealed partial class MapInfoState
{
    readonly SortedSet<int> fixedTribes = new();

    /// <summary>
    /// The slots whose tribe the map fixes, in order (<see cref="Map.FixedTribes"/>).
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyCollection<int> FixedTribeSlots => fixedTribes;

    /// <summary>
    /// Fixes or frees a slot's tribe (set-up mode, <see cref="Editing.MapEditing.SetTribeFixed"/>, and the map's load).
    /// </summary>
    internal void FixTribe(int slot, bool on)
    {
        if (on) fixedTribes.Add(slot);
        else fixedTribes.Remove(slot);
    }
}

public sealed partial class MapSystem : IMapSectionSource
{
    /// <summary>
    /// The sections of the remake's map format this system owns: the slots with a fixed tribe (<see cref="FixedTribes"/>).
    /// </summary>
    IReadOnlyList<MapSectionType> IMapSectionSource.SectionTypes => [FixedTribes.Type];

    IEnumerable<XElement> IMapSectionSource.ExportSection(MapSectionType type) => FixedTribes.Content(Info.FixedTribeSlots);

    void LoadFixedTribes(WorldBuild build)
    {
        if (build.Section(FixedTribes.SectionId) is not { } section) return;
        foreach (int slot in FixedTribes.Slots(section)) Info.FixTribe(slot, true);
    }
}
