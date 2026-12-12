using System.Xml.Linq;
using Core.Game;
using Core.Game.Editing;
using Core.Game.Map;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Beacons;

/// <summary>
/// The beacons of a map: each stands on a cell and at the start of a match shows the land around it, as far as it is bright, to
/// every player. They are the map's, not a player's: the map editor places them (the client part's <c>BeaconSection</c>), the map's
/// package keeps them as this mod's section <c>world/sections/beacons.map.xml</c>, and a world built from the map has them:
/// <code><![CDATA[
/// <Section owner="beacons" version="1">
///   <Beacon x="20" y="31" range="12" />
/// </Section>
/// ]]></code>
/// A game without this mod opens the map without them and keeps the section in it. A match's save keeps the beacons as every system
/// keeps what it marks with <c>[Saved]</c>.
/// </summary>
[SimSystem("beacons.map", After = "core.game.points")]
public sealed class BeaconSystem : SimSystem, IMapSectionSource
{
    static readonly MapSectionType Section = new("beacons.map");

    /// <summary>
    /// How far each beacon shows, in cells, by the cell it stands on.
    /// </summary>
    [Saved]
    public Dictionary<MapPos, int> Beacons { get; private set; } = new();

    public IReadOnlyList<MapSectionType> SectionTypes => [Section];

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        var map = World.System<MapSystem>();
        if (phase == WorldBuildPhase.LoadMap && build.Section(Section.Id) is { } section)
        {
            // a map is somebody else's file: what does not fit is left out and said, never thrown
            foreach (var (cell, range) in Read(section))
                if (!map.InMap(cell) || !Beacons.TryAdd(cell, range)) build.Warn($"beacons: the beacon at ({cell.X}, {cell.Y}) is left out");
        }
        // the players are there (this system stands after theirs)
        if (phase == WorldBuildPhase.NewGame)
            foreach (var (cell, range) in InOrder(Beacons))
                foreach (var player in World.System<PlayerTable>().ActivePlayers) map.ExploreArea(cell, range, player.Index);
    }

    // what the editor's save writes: in an order that the state alone gives, so the same map is the same file
    public IEnumerable<XElement> ExportSection(MapSectionType type) => Write(InOrder(Beacons));

    // Resize map: the beacons go where their cells go, those outside the new map are gone
    public IEnumerable<XElement> MoveSection(MapSection section, IMapMove move) =>
        Write(Read(section).Where(b => move.Cell(b.Key) is not null).Select(b => KeyValuePair.Create(move.Cell(b.Key)!.Value, b.Value)));

    static IEnumerable<KeyValuePair<MapPos, int>> InOrder(IEnumerable<KeyValuePair<MapPos, int>> beacons) =>
        beacons.OrderBy(b => b.Key.Y).ThenBy(b => b.Key.X);

    static IEnumerable<KeyValuePair<MapPos, int>> Read(MapSection section) =>
        section.Root.Elements("Beacon").Select(e => KeyValuePair.Create(
            new MapPos((int?)e.Attribute("x") ?? -1, (int?)e.Attribute("y") ?? -1), (int?)e.Attribute("range") ?? 0));

    static IEnumerable<XElement> Write(IEnumerable<KeyValuePair<MapPos, int>> beacons) => beacons.Select(b =>
        new XElement("Beacon", new XAttribute("x", b.Key.X), new XAttribute("y", b.Key.Y), new XAttribute("range", b.Value)));
}

/// <summary>
/// The editor's changes to the beacons. Each is an <see cref="IEditChange"/> noted in the open edit, so Undo takes it back with
/// everything else of its step.
/// </summary>
public static class BeaconEditing
{
    /// <summary>
    /// Puts a beacon on a cell, or takes the one there away (<paramref name="range"/> null); false when nothing changed.
    /// </summary>
    public static bool SetBeacon(this MapEditing edit, MapPos cell, int? range)
    {
        var beacons = edit.World.System<BeaconSystem>().Beacons;
        int? before = beacons.TryGetValue(cell, out int r) ? r : null;
        if (before == range || !edit.Map.InMap(cell)) return false;
        var change = new Change(cell, before, range);
        change.Redo(edit.World);
        edit.Note(change);
        return true;
    }

    sealed record Change(MapPos Cell, int? From, int? To) : IEditChange
    {
        public void Undo(World world) => Set(world, From);

        public void Redo(World world) => Set(world, To);

        void Set(World world, int? range)
        {
            var beacons = world.System<BeaconSystem>().Beacons;
            if (range is { } r) beacons[Cell] = r;
            else beacons.Remove(Cell);
        }
    }
}
