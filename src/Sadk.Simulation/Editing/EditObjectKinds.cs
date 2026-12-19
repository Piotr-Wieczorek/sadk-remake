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
/// The entity kinds the map editor's undo handles (<see cref="IEditObjectKind"/>), by kind: core.game's deposits, doodads,
/// animals, buildings, chests and ships from the start, and over them what is registered (docs/remake/mods.md §14.5): a mod
/// registers its own kinds (and core.game's other map objects, which the editor's modes register as they come); they go with
/// the mod:
/// <code><![CDATA[
/// EditObjectKinds.Register(ctx.Registrar, new MyBeaconKind());
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public static partial class EditObjectKinds
{
    // core.game's own, under every registered one
    static readonly IEditObjectKind[] own = [new DepositKind(), new DoodadKind(), new AnimalKind(), new BuildingKind(), new ChestKind(), new ShipKind()];

    /// <summary>
    /// The registered kinds by the name of their <see cref="IEditObjectKind.Kind"/>: an entry covers core.game's own of that
    /// kind, and one registered before it, while it stands.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<IEditObjectKind> Registry = new("core.game.editObjectKinds", Sadk.Engine.Mods.RegistryTie.Registration);

    /// <summary>
    /// Registers a kind for the registrar's owner, under the name of its <see cref="IEditObjectKind.Kind"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static IDisposable Register(Sadk.Engine.Mods.Registrar to, IEditObjectKind kind) => to.Register(Registry, kind.Kind.Name, kind);

    /// <summary>
    /// The kinds, the latest of each <see cref="IEditObjectKind.Kind"/>: core.game's own in their order, then the registered ones
    /// in the order their kinds were first registered.
    /// </summary>
    public static IReadOnlyList<IEditObjectKind> All
    {
        get
        {
            var registered = Registry.Current.Entries;
            var result = new List<IEditObjectKind>(own.Length + registered.Count);
            result.AddRange(own);
            foreach (var e in registered)
            {
                int at = result.FindIndex(r => r.Kind == e.Value.Kind);
                if (at >= 0) result[at] = e.Value;
                else result.Add(e.Value);
            }
            return result;
        }
    }

    /// <summary>
    /// The latest registration for a kind, else core.game's own, or null.
    /// </summary>
    public static IEditObjectKind? Of(EntityKind kind)
    {
        if (Registry.Current.TryGet(kind.Name, out var registered)) return registered;
        foreach (var k in own)
            if (k.Kind == kind) return k;
        return null;
    }

    sealed record DepositToken(Deposit Deposit, int Index);

    sealed class DepositKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.Deposit;

        public object? Capture(World world, EntityId id)
        {
            var r = world.System<ResourceSystem>();
            return r.DepositById(id) is { } d && r.PlaceOf(d) is var index and >= 0 ? new DepositToken(d, index) : null;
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
