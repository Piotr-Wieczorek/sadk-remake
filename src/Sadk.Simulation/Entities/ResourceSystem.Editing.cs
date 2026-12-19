using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <remarks>
/// <para>
/// The map editor's undo (docs/remake/map-editor.md §5): a deposit or an animal taken off the map and put back as the same
/// object, with its id and its state, so a removal undone leaves the world as it was. Remake additions for a world in set-up
/// mode (<see cref="Editing.MapEditing"/>); a match never calls them.
/// </para>
/// </remarks>
public sealed partial class ResourceSystem
{
    /// <summary>
    /// Takes a deposit off the map (<see cref="RemoveDeposit"/>: its cell's layer and bits cleared, "deposit removed") and
    /// returns its place in the creation order, which <see cref="ReattachDeposit"/> puts it back at.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int DetachDeposit(Deposit d)
    {
        int index = PlaceOf(d);
        if (index < 0) throw new ArgumentException($"{d} is not on the map", nameof(d));
        RemoveDeposit(d, RemoveReason.Removed);
        return index;
    }

    /// <summary>
    /// Puts a deposit that <see cref="DetachDeposit"/> took off back on the map: the same object and id, its cell's layer and
    /// bits set again (<see cref="Place"/>), at its place in the creation order, on the active list when it needs updates, and
    /// announced again when the scene knows it (growth ≥ 0).
    /// </summary>
    [ModApi(Since = "0.3")]
    public void ReattachDeposit(Deposit d, int index)
    {
        if (depositById.ContainsKey(d.Id)) throw new ArgumentException($"{d} is on the map already", nameof(d));
        Place(d);
        depositById.Put(d);
        deposits.Insert(Math.Clamp(index, 0, deposits.Count), d);
        if (d.NeedsUpdate) active.Add(d);
        if (d.Growth >= 0.0f) World.Emit(d.Added(AddReason.Placed));
        var map = Map;
        World.MapBatch.InvalidateConstructionAround(d.Cell, map.Width, map.Height);
    }

    /// <summary>
    /// Takes an animal off the map (<see cref="EraseAnimal"/>) and returns the state it had, which
    /// <see cref="ReattachAnimal"/> gives it back.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int DetachAnimal(Animal a)
    {
        if (!animals.TryGetValue(a.Id, out var held) || held != a) throw new ArgumentException($"{a} is not on the map", nameof(a));
        int state = a.State;
        EraseAnimal(a, RemoveReason.Removed);
        return state;
    }

    /// <summary>
    /// Puts an animal that <see cref="DetachAnimal"/> took off back on the map: the same object and id, its state, registered on
    /// its cell and counted in its home block again, announced again.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void ReattachAnimal(Animal a, int state)
    {
        if (animals.ContainsKey(a.Id)) throw new ArgumentException($"{a} is on the map already", nameof(a));
        a.Resources = this;
        a.State = state;
        if (Map.InMap(a.Cell)) Register(a, a.Cell);
        World.Emit(a.Added(AddReason.Placed));
        animals.Put(a);
        AreaAdd(a);
    }
}
