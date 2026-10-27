using Sadk.Engine;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The work behaviours of the building types (docs/remake/mods.md §14.1): each type's behaviour by name from the mod set's
/// registry (SimulationCatalog.Named), resolved once per type, and the view of their properties for the presentation.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IWorkBehaviourView
{
    readonly Dictionary<BuildingDef, IWorkBehaviour> works = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The work behaviour of the building's type.
    /// </summary>
    public IWorkBehaviour WorkOf(Building b) => WorkOf(b.Definition);

    /// <summary>
    /// The work behaviour a building type runs (<see cref="WorkBehaviourNames.Of"/>) in the world's mod set; a name no mod
    /// registers is an <c>InvalidOperationException</c> naming the type (a mod set checks its types when it loads,
    /// <see cref="WorkBehaviourNames.Check"/>).
    /// </summary>
    public IWorkBehaviour WorkOf(BuildingDef type)
    {
        if (works.TryGetValue(type, out var work)) return work;
        var name = WorkBehaviourNames.Of(type);
        if (!World.Catalog.Named.TryGet<IWorkBehaviour>(WorkBehaviourNames.Registry, name, out work))
            throw new InvalidOperationException($"the building {type.Name} runs the work behaviour {name}, which no mod of the set registers");
        works[type] = work;
        return work;
    }

    /// <summary>
    /// At the world's start: every building type of the world's registry resolved, a type whose behaviour no mod registers
    /// or whose behaviour refuses its use the load error of a world built outside a mod set (<see cref="WorkBehaviourNames.Check"/>).
    /// </summary>
    void ResolveWorkBehaviours()
    {
        if (World.Registry is not { } registry) return;
        var diagnostics = new Diagnostics();
        WorkBehaviourNames.Check(registry, World.Catalog.Named, diagnostics);
        if (diagnostics.HasErrors) throw new InvalidOperationException(diagnostics.Errors.First().ToString());
        foreach (var e in registry.Entries(BaseKinds.Building))
            if (e.Definition is BuildingDef d) WorkOf(d);
    }

    /// <inheritdoc/>
    public WorkBehaviourTraits TraitsOf(BuildingDef type)
    {
        var work = WorkOf(type);
        return new WorkBehaviourTraits(WorkBehaviourNames.Of(type), work.IsSacrifice, work.IsMine(type), work.IsScholar, work.WorksAtDeposit);
    }
}
