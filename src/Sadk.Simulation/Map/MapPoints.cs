using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Map;

/// <summary>
/// A place of the map with a name (<see cref="MapPoints"/>): a map script or a mod says <c>ambush</c> where it would say a cell, so
/// what it does stays right when the point is moved or the map resized.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MapPoint(string Name, MapPos Cell);

/// <summary>
/// The map's named points changed: the map editor's alone, a match's never change.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MapPointsChanged : SimEvent;

/// <summary>
/// The map's named points (docs/remake/map-editor.md §4.2), for C# map scripts and mods: found by their name or by their cell.
/// <code><![CDATA[
/// if (World.System<MapPoints>().Find("ambush") is { } point) Raid(point.Cell);
/// ]]></code>
/// The map's author sets them in the map editor; they come with the map (its section <see cref="SectionId"/>, assets.md §7.2:
/// <c><![CDATA[<Point name="ambush" x="41" y="77"/>]]></c>) and are the same through the whole match. A loaded match has those of the
/// map it was started on. The remake's own: the original's map scripts name their places by coordinates.
/// </summary>
[ModApi(Since = "0.3")]
[SimSystem("core.game.points", After = "core.game.ambients", Before = "core.game.military")]
public sealed class MapPoints : SimSystem, IMapSectionSource
{
    /// <summary>
    /// The map section's id.
    /// </summary>
    public const string SectionId = "core.game.points";

    static readonly MapSectionType Type = new(SectionId);

    readonly List<MapPoint> points = new();

    /// <summary>
    /// The points in the order they were made; their names are unique.
    /// </summary>
    public IReadOnlyList<MapPoint> All => points;

    /// <summary>
    /// The point of a name (upper and lower case differ), or null.
    /// </summary>
    public MapPoint? Find(string name) => IndexOf(name) is var i and >= 0 ? points[i] : null;

    /// <summary>
    /// The first point on a cell, or null.
    /// </summary>
    public MapPoint? At(MapPos cell) => points.Find(p => p.Cell == cell);

    internal int IndexOf(string name) => points.FindIndex(p => p.Name == name);

    /// <summary>
    /// One point put in at an index, taken out or replaced there, and announced (the map editor, <see cref="Editing.MapEditing"/>).
    /// </summary>
    internal void Set(int index, MapPoint? from, MapPoint? to)
    {
        if (from is null && to is not null) points.Insert(index, to);
        else if (to is null) points.RemoveAt(index);
        else points[index] = to;
        World.Emit(new MapPointsChanged());
    }

    /// <summary>
    /// Whether a text may be a point's name: not empty, without a space at either end, without control characters.
    /// </summary>
    internal static bool IsName(string name) => name.Length > 0 && name.Trim().Length == name.Length && !name.Any(char.IsControl);

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase != WorldBuildPhase.LoadMap || build.Section(SectionId) is not { } section) return;
        foreach (var p in Read(section))
            if (!IsName(p.Name) || IndexOf(p.Name) >= 0) build.Warn($"the map's named point \"{p.Name}\" is left out: no name, or one another point has");
            else if (p.Cell.X < 0 || p.Cell.Y < 0 || p.Cell.X >= build.Map.Width || p.Cell.Y >= build.Map.Height)
                build.Warn($"the map's named point \"{p.Name}\" is left out: {p.Cell} is outside the map");
            else points.Add(p);
    }

    /// <summary>
    /// The points are the map's and no checksum holds them; the state hash does when the map has any.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        if (points.Count == 0) return;
        w.Int32(points.Count);
        foreach (var p in points)
        {
            w.String(p.Name);
            w.Int32(p.Cell.X);
            w.Int32(p.Cell.Y);
        }
    }

    // ── The map section ──────────────────────────────────────────────────────────────────────────────────────────────

    IReadOnlyList<MapSectionType> IMapSectionSource.SectionTypes => [Type];

    IEnumerable<XElement> IMapSectionSource.ExportSection(MapSectionType type) => points.Select(Write);

    IEnumerable<XElement> IMapSectionSource.MoveSection(MapSection section, IMapMove move) =>
        from p in Read(section)
        let cell = move.Cell(p.Cell)
        where cell is not null
        select Write(p with { Cell = cell.Value });

    static IEnumerable<MapPoint> Read(MapSection section) => section.Root.Elements("Point").Select(e =>
        new MapPoint((string?)e.Attribute("name") ?? "", new MapPos((int?)e.Attribute("x") ?? -1, (int?)e.Attribute("y") ?? -1)));

    static XElement Write(MapPoint p) =>
        new("Point", new XAttribute("name", p.Name), new XAttribute("x", p.Cell.X), new XAttribute("y", p.Cell.Y));
}
