using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The remake's components with their own state (docs/remake/mods.md §14.2), a remake addition without a counterpart in the
/// original: a building type lists components by name (BuildingDef.Components, each a use of an IComponentType of the mod set);
/// the village makes their states when the building is finished (at placement for a type that asks for its construction site),
/// ticks them after its own update (VillageRemakeStateSystem.Update), keeps them on an upgrade (by name) and a change of owner,
/// and removes them with the building. VillageRemakeStateSystem saves and checksums them. A building of the original's data has
/// none: nothing here changes its state.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IComponentView
{
    /// <summary>
    /// At the world's start: every definition's components named by a type of the world's catalog, their parameters as the
    /// type wants them; a problem is the load error of a world built outside a mod set (<see cref="ComponentTypes.Check"/>).
    /// </summary>
    void ResolveComponentTypes()
    {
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
        var uses = b.Definition.Components;
        if (uses.Count == 0 && b.ComponentStates.Count == 0) return;
        List<BuildingComponent>? next = null;
        foreach (var use in uses)
        {
            var type = ComponentTypes.Of(World, use)
                ?? throw new InvalidOperationException($"{b.Definition.Name}: no component type '{use.Use}' is registered");
            if (!b.Finished && !type.OnConstructionSite) continue;
            var c = b.Component(use.Use);
            if (c is null || !ReferenceEquals(c.Type, type)) c = new BuildingComponent(use, type, type.Create(new ComponentContext(World, b.Id, use)));
            (next ??= new()).Add(c);
        }
        b.SetComponents(next);
    }

    /// <summary>
    /// One tick of the components: building by building in vector order, a building's components in its type's order. A
    /// component's tick reads and changes the world through its systems; it does not remove buildings (a demolition counts
    /// down in the village's own update).
    /// </summary>
    internal void UpdateComponents()
    {
        for (int i = 0; i < buildings.Count; i++)
        {
            var b = buildings[i];
            var components = b.ComponentStates;
            for (int k = 0; k < components.Count; k++)
            {
                var c = components[k];
                c.State.Tick(new ComponentContext(World, b.Id, c.Use));
            }
        }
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

    /// <summary>
    /// The building and component an action of <see cref="ComponentAction"/> names, with the context its type sees; null when
    /// the building or the component is not there.
    /// </summary>
    internal (BuildingComponent Component, ComponentContext Context)? ComponentOf(long building, string name) =>
        ById(new EntityId(building)) is { } b && b.Component(name) is { } c ? (c, new ComponentContext(World, b.Id, c.Use)) : null;

    /// <inheritdoc/>
    public IReadOnlyList<ComponentSection> SectionsOf(EntityId entity)
    {
        if (ById(entity) is not { } b || b.ComponentStates.Count == 0) return Array.Empty<ComponentSection>();
        List<ComponentSection>? sections = null;
        foreach (var c in b.ComponentStates)
        {
            var context = new ComponentContext(World, b.Id, c.Use);
            var rows = new List<ComponentRow>();
            string title;
            // a section written as data takes the place of the one the state describes
            if (World.Registry is { } registry && ComponentSections.Of(registry, c.Name) is { } written)
            {
                ComponentSections.Describe(written, c.State, context, rows);
                title = ComponentSections.TitleOf(written, c.State, context);
            }
            else if (c.State is IInspectable inspectable)
            {
                inspectable.Describe(context, rows);
                title = inspectable.Title;
            }
            else continue;
            (sections ??= new()).Add(new ComponentSection(c.Name, title, rows));
        }
        return (IReadOnlyList<ComponentSection>?)sections ?? Array.Empty<ComponentSection>();
    }

    /// <inheritdoc/>
    public TView? StateOf<TView>(EntityId entity, string? component = null) where TView : class
    {
        if (typeof(ComponentState).IsAssignableFrom(typeof(TView)))
            throw new ArgumentException($"{typeof(TView).Name} is a component state; ask for a snapshot type of its own");
        if (ById(entity) is not { } b) return null;
        foreach (var c in b.ComponentStates)
            if ((component is null || c.Name == component) && c.State is IComponentStateView<TView> view)
                return view.View(new ComponentContext(World, b.Id, c.Use));
        return null;
    }
}

/// <summary>
/// A button of a component's panel section (mods.md §14.2, <see cref="ComponentButton"/>): the action <c>Action</c> of the
/// component named <c>Component</c> of the building <c>Entity</c>, validated and executed by the component's type
/// (<see cref="IComponentType.Validate"/>, <see cref="IComponentType.Execute"/>). A remake command without an original id.
/// </summary>
[ModApi]
[GameCommand("core.game.componentaction")]
public sealed record ComponentAction(long Entity, string Component, int Action) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx) =>
        ctx.World.System<VillageSystem>().ComponentOf(Entity, Component) is not { } found
            ? CommandResult.Refused("no-such-component")
            : found.Component.Type.Validate(found.Component.State, Action, found.Context, ctx);

    public void Execute(CommandContext ctx)
    {
        if (ctx.World.System<VillageSystem>().ComponentOf(Entity, Component) is { } found)
            found.Component.Type.Execute(found.Component.State, Action, found.Context, ctx);
    }
}
