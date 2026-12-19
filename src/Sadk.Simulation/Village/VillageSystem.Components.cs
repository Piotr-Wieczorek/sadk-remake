using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The remake's components with their own state (docs/remake/mods.md §14.2), a remake addition without a counterpart in the
/// original: a building type lists components by name (BuildingDef.Components, each a use of an IComponentType of the mod set),
/// a type may attach itself to every building, and an operation attaches one to a single building. The states are in the
/// world's store (ComponentStore), whose building kind the village owns: it makes their states when the building is finished
/// (at placement for a type that asks for its construction site), ticks them after its own update
/// (VillageRemakeStateSystem.Update), keeps them on an upgrade (by name) and a change of owner, and removes them with the
/// building. VillageRemakeStateSystem saves and checksums them. A building of the original's data has none: nothing here
/// changes its state.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IComponentView
{
    static ComponentHolder HolderOf(Building b) => ComponentHolder.Entity(EntityKind.Building, b.Id);

    /// <summary>
    /// The village as the owner of the buildings' components in the world's store (<see cref="ComponentStore.Claim"/>).
    /// </summary>
    sealed class BuildingComponents(VillageSystem village) : IComponentKindOwner
    {
        /// <summary>
        /// The store gave a building its first component or took its last (an operation's attach or detach): the building's
        /// own reference follows.
        /// </summary>
        public void ComponentsChanged(ComponentHolder holder, ComponentSet? set)
        {
            if (village.ById(holder.EntityId) is { } b) b.ComponentSet = set;
        }
    }

    /// <summary>
    /// At the world's start: every definition's components named by a type of the world's catalog, their parameters as the
    /// type wants them; a problem is the load error of a world built outside a mod set (<see cref="ComponentTypes.Check"/>).
    /// </summary>
    void ResolveComponentTypes()
    {
        World.Components.Claim(EntityKind.Building, new BuildingComponents(this));
        if (World.Registry is not { } registry) return;
        var diagnostics = new Diagnostics();
        ComponentTypes.Check(World.Catalog, registry, diagnostics);
        if (diagnostics.HasErrors) throw new InvalidOperationException(diagnostics.Errors.First().ToString());
    }

    /// <summary>
    /// Brings a building's components in line with its type: for every component the type lists, in its order, the
    /// building's state of that name and type is kept, a missing one made (<see cref="IComponentType.Create"/>) once the
    /// building is finished, or already on its construction site when the type asks for it
    /// (<see cref="IComponentType.OnConstructionSite"/>); a component the type no longer lists is dropped. Called where a
    /// building's construction completes, where its type changes (an upgrade), at placement and after a load; for a type
    /// without components (every type of the original) it does nothing.
    /// </summary>
    internal void SyncComponents(Building b)
    {
        var store = World.Components;
        if (!store.Active) return;
        b.ComponentSet = store.Sync(HolderOf(b), b.Definition, site: !b.Finished);
    }

    /// <summary>
    /// The building's components leave with it (its removal).
    /// </summary>
    internal void DropComponents(Building b)
    {
        if (b.ComponentSet is null) return;
        World.Components.Remove(HolderOf(b));
        b.ComponentSet = null;
    }

    /// <summary>
    /// Takes the building's components out of the store, for the building that follows it (a change of owner).
    /// </summary>
    internal ComponentSet? TakeComponents(Building b)
    {
        if (b.ComponentSet is null) return null;
        var taken = World.Components.Take(HolderOf(b));
        b.ComponentSet = null;
        return taken;
    }

    /// <summary>
    /// Gives the components taken from the building before it (<see cref="TakeComponents"/>) to <paramref name="b"/>.
    /// </summary>
    internal void GiveComponents(Building b, ComponentSet? taken)
    {
        if (taken is null) return;
        World.Components.Give(HolderOf(b), taken);
        b.ComponentSet = taken;
    }

    /// <summary>
    /// One tick of the components: building by building in vector order, a building's components in its type's order. A
    /// component's tick reads and changes the world through its systems; it does not remove buildings (a demolition counts
    /// down in the village's own update).
    /// </summary>
    internal void UpdateComponents()
    {
        if (World.Components.Count == 0) return;
        for (int i = 0; i < buildings.Count; i++) buildings[i].ComponentSet?.Tick(World);
    }

    /// <summary>
    /// Whether some building has a component state (what decides whether the remake's component record is saved, checksummed
    /// and hashed at all).
    /// </summary>
    internal bool AnyComponents()
    {
        foreach (var b in buildings)
            if (b.ComponentStates.Count > 0) return true;
        return false;
    }

    /// <inheritdoc/>
    public IReadOnlyList<ComponentSection> SectionsOf(EntityId entity) => World.Components.SectionsOf(entity);

    /// <inheritdoc/>
    public TView? StateOf<TView>(EntityId entity, string? component = null) where TView : class => World.Components.StateOf<TView>(entity, component);

    /// <inheritdoc/>
    public IReadOnlyList<ComponentSection> SectionsOf(ComponentHolder holder) => World.Components.SectionsOf(holder);

    /// <inheritdoc/>
    public TView? StateOf<TView>(ComponentHolder holder, string? component = null) where TView : class => World.Components.StateOf<TView>(holder, component);
}

/// <summary>
/// A button of a component's panel section (mods.md §14.2, <see cref="ComponentButton"/>): the action <c>Action</c> of the
/// component named <c>Component</c> of the entity <c>Entity</c> (a building, or any other entity with components), validated
/// and executed by the component's type
/// (<see cref="IComponentType.Validate"/>, <see cref="IComponentType.Execute"/>). A remake command without an original id.
/// </summary>
[ModApi]
[GameCommand("core.game.componentaction")]
public sealed record ComponentAction(long Entity, string Component, int Action) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.Components.Of(new EntityId(Entity))?.Get(Component) is not { } found
            ? CommandResult.Refused("no-such-component")
            : found.Type.Validate(found.State, Action, found.Context(ctx.World), ctx);

    public void Execute(CommandContext ctx)
    {
        if (ctx.World.Components.Of(new EntityId(Entity))?.Get(Component) is { } found)
            found.Type.Execute(found.State, Action, found.Context(ctx.World), ctx);
    }
}
