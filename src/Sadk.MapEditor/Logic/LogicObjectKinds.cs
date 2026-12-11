using Core.Game.Editing;
using Core.Game.Entities;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Logic;

/// <summary>
/// An object on the map as the logical editor and Swap objects see it: its kind, its type, its entity id, its cell and its vertex.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct LogicObject(LogicObjectKind Kind, RegistryEntry Type, EntityId Id, MapPos Cell, FinePos Vertex);

/// <summary>
/// A kind of object the logical editor's conditions and operations and Swap objects' lists name (map-editor.md §3.6: "trees,
/// stones, blocking doodads, non-blocking doodads, animals, … deposits"): its id, its name (a text key), its order, the grid its
/// objects lie on, the registry kind of its types and which of them it lists, the object list's section whose pictures it shares
/// (<see cref="Objects.ObjectSection"/>), and how its objects are found, placed and taken away, always through the open edit
/// (<see cref="MapEditing"/>) and the game's own placement rules. Registered in <see cref="LogicParts.ObjectKinds"/>; a mod adds its
/// own kind of object.
/// </summary>
[ModApi(Since = "0.3")]
public abstract class LogicObjectKind : IEditorEntry
{
    protected LogicObjectKind(string id, string text, int order, LogicGrid grid, string registryKind, string? section)
    {
        Id = id;
        Text = text;
        Order = order;
        Grid = grid;
        RegistryKind = registryKind;
        Section = section;
    }

    public string Id { get; }

    /// <summary>
    /// The kind's name (a text key).
    /// </summary>
    public string Text { get; }

    public int Order { get; }

    /// <summary>
    /// The grid the objects lie on: cells (deposits, blocking doodads, animals, spawn points) or vertices (non-blocking doodads).
    /// </summary>
    public LogicGrid Grid { get; }

    /// <summary>
    /// The registry kind of the types.
    /// </summary>
    public string RegistryKind { get; }

    /// <summary>
    /// The id of the object list's section that shows these types (for their pictures), or null.
    /// </summary>
    public string? Section { get; }

    /// <summary>
    /// Whether a type of the registry kind belongs to this kind.
    /// </summary>
    public abstract bool Lists(RegistryEntry e);

    /// <summary>
    /// A type's name as the lists show it (the original's display name, or its key).
    /// </summary>
    public virtual string NameOf(RegistryEntry e) => e.Key;

    /// <summary>
    /// The kind's types, by name.
    /// </summary>
    public IEnumerable<RegistryEntry> Entries(Registry registry) =>
        registry.Entries(RegistryKind).Where(Lists).OrderBy(NameOf, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Appends the kind's objects whose cells lie in a rectangle (by ascending id).
    /// </summary>
    public abstract void Collect(MapEditing edit, GridRect cells, List<LogicObject> into);

    /// <summary>
    /// Whether the game's rule lets an object of a type stand at a cell (a cell kind) or a vertex (a vertex kind).
    /// </summary>
    public abstract bool CanPlace(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex);

    /// <summary>
    /// Places an object of a type at a cell (a cell kind) or a vertex (a vertex kind) inside the open edit where the game's rule
    /// allows it (<see cref="CanPlace"/>); false when nothing was placed.
    /// </summary>
    public abstract bool Place(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex);

    /// <summary>
    /// Takes an object away inside the open edit.
    /// </summary>
    public virtual bool Remove(MapEditing edit, LogicObject o) => edit.Remove(o.Id);

    /// <summary>
    /// The entities of <paramref name="kind"/> in the rectangle whose type the kind lists, appended.
    /// </summary>
    protected void CollectEntities(MapEditing edit, EntityKind kind, GridRect cells, List<LogicObject> into)
    {
        foreach (var o in edit.ObjectsIn(kind, cells))
            if (o.Type is { } t && Lists(t)) into.Add(new LogicObject(this, t, o.Id, o.Cell, o.FinePos));
    }
}

/// <summary>
/// Deposits of one group (map-editor.md §3.6: trees, stones, the other deposits): a deposit whose yield (<c>dp_setGood</c>) is one
/// of <paramref name="goods"/>, or with <paramref name="goods"/> empty every deposit whose yield is none of <paramref name="others"/>.
/// The original's Trees and Stones tools list the deposits of <c>wood</c> and of <c>stone</c> (<c>RefillElementList</c> S 00608160
/// modes 2, 3). Placed as the Trees and Stones tools place (S 00604dd0 modes 2, 3): a full deposit where
/// <c>GameQuery::CanPlaceDepositAt</c> S 0052eb10 allows it.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class DepositLogicKind(string id, string text, int order, IReadOnlyList<string> goods, IReadOnlyList<string> others)
    : LogicObjectKind(id, text, order, LogicGrid.Cells, BaseKinds.Deposit, Objects.DepositSection.SectionId)
{
    public override bool Lists(RegistryEntry e)
    {
        if (e.Definition is not DepositDef d) return false;
        var good = d.Good?.Entry?.Key ?? d.Good?.Key ?? "";
        return goods.Count > 0 ? goods.Contains(good) : !others.Contains(good);
    }

    public override string NameOf(RegistryEntry e) => (e.Definition as DepositDef)?.Name is { Length: > 0 } n ? n : e.Key;

    public override void Collect(MapEditing edit, GridRect cells, List<LogicObject> into) => CollectEntities(edit, EntityKind.Deposit, cells, into);

    public override bool CanPlace(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) =>
        edit.Map.InMap(cell) && edit.DepositAt(cell) is null && edit.CanPlaceDeposit(cell, type);

    public override bool Place(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex)
    {
        if (!CanPlace(edit, type, cell, vertex)) return false;
        edit.AddDeposit(type, cell);
        return true;
    }
}

/// <summary>
/// Doodads, blocking (on cells) or not (on vertices), as the object list's two sections. Placed as the original's Doodads tool
/// places (S 00604dd0 mode 8, <see cref="MapEditing.CanPlaceDoodad"/>): <c>AddDoodadAtFinePos</c> S 00544e00 where no doodad stands
/// on the vertex and, for a blocking type, none of its type on the cell.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class DoodadLogicKind(string id, string text, int order, bool blocking)
    : LogicObjectKind(id, text, order, blocking ? LogicGrid.Cells : LogicGrid.Vertices, BaseKinds.Doodad,
        blocking ? Objects.DoodadSection.BlockingId : Objects.DoodadSection.SectionId)
{
    public override bool Lists(RegistryEntry e) => e.Definition is DoodadDef d && d.Blocking == blocking;

    public override string NameOf(RegistryEntry e) => (e.Definition as DoodadDef)?.Name is { Length: > 0 } n ? n : e.Key;

    public override void Collect(MapEditing edit, GridRect cells, List<LogicObject> into) => CollectEntities(edit, EntityKind.Doodad, cells, into);

    public override bool CanPlace(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) =>
        edit.CanPlaceDoodad(type, blocking ? cell.SampleVertex : vertex);

    public override bool Place(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex)
    {
        if (!CanPlace(edit, type, cell, vertex)) return false;
        edit.AddDoodad(type, blocking ? cell.SampleVertex : vertex);
        return true;
    }
}

/// <summary>
/// Animals. Placed as the original's Animals tool places (S 00604dd0 mode 10): on a walkable cell without an animal,
/// <c>SpawnAnimal</c> S 00540f40.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class AnimalLogicKind(string id, string text, int order)
    : LogicObjectKind(id, text, order, LogicGrid.Cells, BaseKinds.Animal, Objects.AnimalSection.SectionId)
{
    public override bool Lists(RegistryEntry e) => e.Definition is AnimalDef;

    public override string NameOf(RegistryEntry e) => (e.Definition as AnimalDef)?.Name is { Length: > 0 } n ? n : e.Key;

    public override void Collect(MapEditing edit, GridRect cells, List<LogicObject> into) => CollectEntities(edit, EntityKind.Animal, cells, into);

    public override bool CanPlace(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) => edit.CanPlaceAnimal(cell);

    public override bool Place(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex)
    {
        if (!edit.CanPlaceAnimal(cell)) return false;
        edit.AddAnimal(type, cell);
        return true;
    }
}

/// <summary>
/// Spawn points: the caves (<paramref name="animals"/>: the types that make animals) or the others. Placed as the original's
/// Spawnpoints tool places (S 00604dd0 mode 17): where <c>Map_IsCellFreeForSpawn</c> S 0052e4e0 allows it,
/// <c>LogicSpawnSystem::AddSpawn</c> S 0052cf50. Their undo needs <see cref="SpawnPointEditKind"/>, which the editor registers.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SpawnLogicKind(string id, string text, int order, bool animals)
    : LogicObjectKind(id, text, order, LogicGrid.Cells, BaseKinds.SpawnPointType,
        animals ? Objects.SpawnSection.CavesId : Objects.SpawnSection.SectionId)
{
    public override bool Lists(RegistryEntry e) => e.Definition is SpawnPointTypeDef d && (d.Type == SpawnType.Animal) == animals;

    public override string NameOf(RegistryEntry e) => (e.Definition as SpawnPointTypeDef)?.Name is { Length: > 0 } n ? n : e.Key;

    public override void Collect(MapEditing edit, GridRect cells, List<LogicObject> into) => CollectEntities(edit, EntityKind.SpawnPoint, cells, into);

    public override bool CanPlace(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) => edit.CanPlaceSpawn(cell);

    public override bool Place(MapEditing edit, RegistryEntry type, MapPos cell, FinePos vertex) =>
        edit.CanPlaceSpawn(cell) && edit.AddSpawn(type, cell).IsValid;
}
