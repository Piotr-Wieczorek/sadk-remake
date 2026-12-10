using Core.Game.Entities;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// An entity kind that the map editor's undo can take off the map and put back (docs/remake/map-editor.md §5): the same object,
/// its id and its state, so an undone edit leaves the world as it was. <see cref="MapEditing"/> tracks the kinds registered in
/// <see cref="EditObjectKinds"/> around every object edit; an entity of a kind without one is not tracked, and an edit that adds
/// or removes one cannot be undone exactly.
/// </summary>
[ModApi(Since = "0.3")]
public interface IEditObjectKind
{
    /// <summary>
    /// The kind of the entities (<see cref="IEntityView.Kind"/>).
    /// </summary>
    EntityKind Kind { get; }

    /// <summary>
    /// What <see cref="Reattach"/> needs to put the entity back, read while it is on the map (its object and its place in its
    /// system's order); null when the world holds no such entity.
    /// </summary>
    object? Capture(World world, EntityId id);

    /// <summary>
    /// Takes the captured entity off the map, as a removal does (its cell's layers and bits cleared, the removal announced).
    /// </summary>
    void Detach(World world, object token);

    /// <summary>
    /// Puts the captured entity back on the map after <see cref="Detach"/> or a removal of the simulation's own took it off: the
    /// same object and id, announced again.
    /// </summary>
    void Reattach(World world, object token);
}

/// <summary>
/// The entity kinds the map editor's undo handles (<see cref="IEditObjectKind"/>), by kind: core.game's deposits, doodads and
/// animals from the start; a mod registers its own kinds (and core.game's other map objects, which the editor's modes register
/// as they come) and disposes the registration in its <c>OnUnload</c>:
/// <code><![CDATA[
/// ctx.Own(EditObjectKinds.Register(new MyBeaconKind()));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public static partial class EditObjectKinds
{
    static readonly object gate = new();
    static readonly List<IEditObjectKind> kinds = [new DepositKind(), new DoodadKind(), new AnimalKind()];

    /// <summary>
    /// Registers a kind; one of the same <see cref="IEditObjectKind.Kind"/> registered before is covered until this registration
    /// is disposed.
    /// </summary>
    public static IDisposable Register(IEditObjectKind kind)
    {
        lock (gate) kinds.Add(kind);
        return new Registration(kind);
    }

    /// <summary>
    /// The registered kinds, the latest of each <see cref="IEditObjectKind.Kind"/>, in the order their kinds were first registered.
    /// </summary>
    public static IReadOnlyList<IEditObjectKind> All
    {
        get
        {
            lock (gate)
            {
                var result = new List<IEditObjectKind>();
                foreach (var k in kinds)
                {
                    int at = result.FindIndex(r => r.Kind == k.Kind);
                    if (at >= 0) result[at] = k;
                    else result.Add(k);
                }
                return result;
            }
        }
    }

    /// <summary>
    /// The latest registration for a kind, or null.
    /// </summary>
    public static IEditObjectKind? Of(EntityKind kind)
    {
        lock (gate)
            for (int i = kinds.Count - 1; i >= 0; i--)
                if (kinds[i].Kind == kind) return kinds[i];
        return null;
    }

    sealed class Registration(IEditObjectKind kind) : IDisposable
    {
        public void Dispose()
        {
            lock (gate) kinds.Remove(kind);
        }
    }

    sealed record DepositToken(Deposit Deposit, int Index);

    sealed class DepositKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.Deposit;

        public object? Capture(World world, EntityId id)
        {
            var r = world.System<ResourceSystem>();
            if (r.DepositById(id) is not { } d) return null;
            int index = 0;
            foreach (var other in r.Deposits)
            {
                if (other == d) return new DepositToken(d, index);
                index++;
            }
            return null;
        }

        public void Detach(World world, object token) => world.System<ResourceSystem>().DetachDeposit(((DepositToken)token).Deposit);

        public void Reattach(World world, object token)
        {
            var t = (DepositToken)token;
            world.System<ResourceSystem>().ReattachDeposit(t.Deposit, t.Index);
        }
    }

    sealed class DoodadKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.Doodad;

        public object? Capture(World world, EntityId id) => world.System<DoodadSystem>().ById(id);

        public void Detach(World world, object token) => world.System<DoodadSystem>().Remove((Doodad)token, RemoveReason.Removed);

        public void Reattach(World world, object token) => world.System<DoodadSystem>().Reattach((Doodad)token);
    }

    sealed record AnimalToken(Animal Animal, int State);

    sealed class AnimalKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.Animal;

        public object? Capture(World world, EntityId id) =>
            world.System<ResourceSystem>().AnimalById(id) is { } a ? new AnimalToken(a, a.State) : null;

        public void Detach(World world, object token) => world.System<ResourceSystem>().DetachAnimal(((AnimalToken)token).Animal);

        public void Reattach(World world, object token)
        {
            var t = (AnimalToken)token;
            world.System<ResourceSystem>().ReattachAnimal(t.Animal, t.State);
        }
    }
}
