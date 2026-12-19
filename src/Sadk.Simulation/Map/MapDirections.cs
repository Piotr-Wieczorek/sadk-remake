using System.Xml.Linq;
using Core.Game.Entities;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Doodad = Core.Game.Entities.Doodad;

namespace Core.Game.Map;

/// <summary>
/// An entity got a direction of its own, another one, or lost it (null: the presentation turns it again as the original does;
/// <see cref="MapDirections.Turn"/>).
/// </summary>
/// <param name="Id">the entity</param>
/// <param name="Kind">its kind</param>
/// <param name="Direction">its direction in degrees (<see cref="MapEntity.Direction"/>), null for none</param>
[ModApi(Since = "0.3")]
public sealed record EntityTurned(EntityId Id, EntityKind Kind, int? Direction) : SimEvent;

/// <summary>
/// The directions a map gives its objects (docs/remake/map-editor.md §3.7, "Turn object"; renderer.md §12): a deposit, a doodad, a
/// spawn point or an animal that shall look a certain way. Most have none: the original's map file has no place for one, and its
/// renderer draws a map object's yaw at random within its element's range (<c>MapObjLayer::AddInstance</c> S 0068dd40) and starts
/// every animal at heading 0 (<c>Animal::ctor</c> S 006ce090), as the remake does for an object without a direction.
/// <para>
/// A direction is the yaw the original draws with, in whole degrees: clockwise seen from above, 0 as the model is stored, 90 a
/// quarter turn to the right; an animal at 0 looks towards the higher rows, at 90 along the columns
/// (<c>Map_GetHexDirectionYawDegrees</c> S 00687000). It is the object's own (<see cref="MapEntity.Direction"/>): it goes with the
/// object, and an animal's with its first step. Presentation alone: no rule reads it and the checksum leaves it out; the state hash
/// and a match's save hold it.
/// </para>
/// <para>
/// The map editor gives them; a mod may too, in a match as well:
/// <code><![CDATA[
/// var doodads = World.System<DoodadSystem>();
/// if (doodads.FindAt(vertex) is { } statue) World.System<MapDirections>().Turn(statue, 180);
/// ]]></code>
/// They come with the map in its section <see cref="SectionId"/> (assets.md §7.2), one element per turned object beside its type and
/// place: <c><![CDATA[<Doodad type="doodad_fingerpost_0" x="164" y="308" direction="90"/>]]></c> (a doodad by its vertex), <c>Deposit</c>,
/// <c>Animal</c> and <c>SpawnPoint</c> (by their cell). The remake's own.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
[SimSystem("core.game.directions", After = "core.game.chests")]
[SaveSection(SavePart.Extension)]
public sealed class MapDirections : SimSystem, IMapSectionSource, ISaveSection
{
    /// <summary>
    /// The map section's id.
    /// </summary>
    public const string SectionId = "core.game.directions";

    static readonly MapSectionType Type = new(SectionId);

    /// <summary>
    /// The kinds of entities a map may turn. A mod's own objects keep their direction in their own section.
    /// </summary>
    public static IReadOnlyList<EntityKind> Kinds { get; } = [EntityKind.Deposit, EntityKind.Doodad, EntityKind.SpawnPoint, EntityKind.Animal];

    /// <summary>
    /// Whether a map may turn entities of a kind (<see cref="Kinds"/>).
    /// </summary>
    public static bool Holds(EntityKind kind) => Kinds.Contains(kind);

    /// <summary>
    /// A direction in degrees as 0 to 359.
    /// </summary>
    public static int Wrap(int degrees) => (degrees % 360 + 360) % 360;

    /// <summary>
    /// The direction of a way on the map, in degrees: <paramref name="x"/> along the columns, <paramref name="y"/> along the rows,
    /// both in the same measure (a row of the detailed grid is √3/2 of a column high).
    /// </summary>
    public static int Towards(double x, double y) => Wrap((int)Math.Round(Math.Atan2(x, y) * (180 / Math.PI), MidpointRounding.AwayFromZero));

    /// <summary>
    /// Every object of the map that has a direction: the deposits, the doodads, the spawn points, the animals.
    /// </summary>
    public IEnumerable<MapEntity> Turned => Objects().Where(e => e.Direction is not null);

    /// <summary>
    /// Gives an entity a direction (any number of degrees, kept as 0 to 359) or takes it away (null), and announces it
    /// (<see cref="EntityTurned"/>). Whether it changed; an animal that has walked keeps none, and an entity of another kind than
    /// <see cref="Kinds"/> (a building, a flag) has none: neither the save nor the state hash would hold it.
    /// </summary>
    public bool Turn(MapEntity entity, int? degrees)
    {
        if (!Holds(entity.Kind)) return false;
        var before = entity.Direction;
        entity.Face(degrees is { } d ? Wrap(d) : null);
        if (entity.Direction == before) return false;
        World.Emit(new EntityTurned(entity.Id, entity.Kind, entity.Direction));
        return true;
    }

    // the map's objects that may have a direction, in an order the state alone decides
    IEnumerable<MapEntity> Objects()
    {
        var resources = World.System<ResourceSystem>();
        var doodads = World.System<DoodadSystem>();
        foreach (var d in resources.Deposits) yield return d;
        foreach (var c in Enum.GetValues<DoodadClass>())
            foreach (var d in doodads.Of(c)) yield return d;
        foreach (var s in World.System<SpawnPointSystem>().Spawns) yield return s;
        foreach (var a in resources.Animals) yield return a;
    }

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        // the objects' systems ran their LoadMap before this one, and announce the objects in PostLoad
        if (phase != WorldBuildPhase.LoadMap || build.Section(SectionId) is not { } section) return;
        var given = new GivenDirections(section);
        foreach (var e in Objects())
            if (given.Take(e) is { } direction) e.Face(direction);
    }

    /// <summary>
    /// The turned objects' ids and directions, in the order of <see cref="Turned"/>, for the state hash when there are any.
    /// </summary>
    public override void WriteState(ChecksumWriter w) => WriteStatePiece(0, 1, w);

    /// <summary>
    /// The lockstep checks the directions in a piece per 262,144 cells of the map (docs/remake/multiplayer.md §6): finding the
    /// turned objects walks every object of the map (a 1024 x 1024 map holds some 220,000: 13 ms on a capped processor).
    /// </summary>
    public override int StatePieces => PiecesByMapArea(1 << 18);

    /// <summary>
    /// The turned objects of a share of each list of <see cref="Objects"/> (<see cref="SimSystem.PieceRange"/>).
    /// </summary>
    public override void WriteStatePiece(int piece, int pieces, ChecksumWriter w)
    {
        var resources = World.System<ResourceSystem>();
        var doodads = World.System<DoodadSystem>();
        Write(resources.Deposits);
        foreach (var c in Enum.GetValues<DoodadClass>()) Write((IReadOnlyList<MapEntity>)doodads.Of(c));
        Write(World.System<SpawnPointSystem>().Spawns);
        Write((IReadOnlyList<MapEntity>)resources.Animals);

        void Write(IReadOnlyList<MapEntity> list)
        {
            var share = PieceRange(list.Count, piece, pieces);
            for (int i = share.Start.Value; i < share.End.Value; i++)
                if (list[i] is { Direction: { } direction } e)
                {
                    w.Int64(e.Id.Value);
                    w.Int32(direction);
                }
        }
    }

    // ── A match's save ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The record <c>Remake Directions</c> v0: the count, then per turned object its id and its direction.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Remake Directions", 0);
        var turned = Turned.ToList();
        w.Count(turned.Count);
        foreach (var e in turned)
        {
            w.Unique(e.Id);
            w.Int32(e.Direction!.Value);
        }
    }

    /// <summary>
    /// The saved directions in place of those the map's section gave (the save's map part holds the objects as they stood, the
    /// section those of the map the match was started on).
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Remake Directions", 0);
        var byId = new Dictionary<EntityId, MapEntity>();
        foreach (var e in Objects())
        {
            e.Face(null);
            byId[e.Id] = e;
        }
        int n = r.Count();
        for (int i = 0; i < n; i++)
        {
            var id = r.Unique();
            int direction = r.Int32();
            if (byId.TryGetValue(id, out var e)) e.Face(Wrap(direction));
            else load.Warn($"the save turns the object {id}, which is not on its map");
        }
    }

    // ── The map section ──────────────────────────────────────────────────────────────────────────────────────────────

    IReadOnlyList<MapSectionType> IMapSectionSource.SectionTypes => [Type];

    IEnumerable<XElement> IMapSectionSource.ExportSection(MapSectionType type) =>
        from e in Turned
        where e.Type is not null
        let at = GivenDirections.PlaceOf(e)
        select new XElement(GivenDirections.ElementOf(e.Kind)!, new XAttribute("type", e.Type!.Key), new XAttribute("x", at.X),
            new XAttribute("y", at.Y), new XAttribute("direction", e.Direction!.Value));

    IEnumerable<XElement> IMapSectionSource.MoveSection(MapSection section, IMapMove move)
    {
        foreach (var e in section.Root.Elements())
        {
            var (x, y) = GivenDirections.PlaceOf(e);
            (int X, int Y)? to = e.Name.LocalName == GivenDirections.ElementOf(EntityKind.Doodad)
                ? move.Vertex(new FinePos(x, y)) is { } v ? (v.X, v.Y) : null
                : move.Cell(new MapPos(x, y)) is { } c ? (c.X, c.Y) : null;
            if (to is not { } at) continue;
            var moved = new XElement(e);
            moved.SetAttributeValue("x", at.X);
            moved.SetAttributeValue("y", at.Y);
            yield return moved;
        }
    }

    /// <summary>
    /// The directions a map's file gives its objects, found by their kind, type and place (an empty table for a map without the
    /// section, or with a newer one than this game reads).
    /// </summary>
    public static GivenDirections Of(S2mMap map) =>
        new(map.Sections.Find(SectionId) is { } s && s.Version <= Type.Version ? s : null);
}

/// <summary>
/// The section <see cref="MapDirections.SectionId"/> of a map as its file holds it (<see cref="MapDirections.Of"/>): an object's
/// direction by its kind, its type's key and its place.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class GivenDirections
{
    // several objects of one type may stand on one place (shipped maps have such doodads, and animals share a cell): each has its
    // own, in the order of the file
    readonly Dictionary<(string Element, string Type, int X, int Y), Queue<int>> given = new();

    internal GivenDirections(MapSection? section)
    {
        foreach (var e in section?.Root.Elements() ?? [])
        {
            if ((int?)e.Attribute("direction") is not { } direction || (string?)e.Attribute("type") is not { } type) continue;
            var (x, y) = PlaceOf(e);
            var key = (e.Name.LocalName, type, x, y);
            if (!given.TryGetValue(key, out var queue)) given[key] = queue = new();
            queue.Enqueue(MapDirections.Wrap(direction));
        }
    }

    /// <summary>
    /// The direction of the object of a type on a place (a doodad's vertex, else the cell), or null.
    /// </summary>
    public int? Find(EntityKind kind, string type, int x, int y) =>
        ElementOf(kind) is { } element && given.TryGetValue((element, type, x, y), out var queue) ? queue.Peek() : null;

    // an object's direction, for that object alone: the next one like it on its place gets the next
    internal int? Take(MapEntity e)
    {
        if (given.Count == 0 || ElementOf(e.Kind) is not { } element || e.Type is not { } type) return null;
        var (x, y) = PlaceOf(e);
        if (!given.TryGetValue((element, type.Key, x, y), out var queue)) return null;
        int direction = queue.Dequeue();
        if (queue.Count == 0) given.Remove((element, type.Key, x, y));
        return direction;
    }

    internal static string? ElementOf(EntityKind kind) =>
        kind == EntityKind.Doodad ? "Doodad" : kind == EntityKind.Deposit ? "Deposit" : kind == EntityKind.Animal ? "Animal"
        : kind == EntityKind.SpawnPoint ? "SpawnPoint" : null;

    internal static (int X, int Y) PlaceOf(MapEntity e) => e is Doodad ? (e.FinePos.X, e.FinePos.Y) : (e.Cell.X, e.Cell.Y);

    internal static (int X, int Y) PlaceOf(XElement e) => ((int?)e.Attribute("x") ?? -1, (int?)e.Attribute("y") ?? -1);
}
