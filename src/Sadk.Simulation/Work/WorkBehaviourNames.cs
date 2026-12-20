using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Work;

/// <summary>
/// The names of the work behaviours (docs/remake/mods.md §14.1): what a building's worker does is the behaviour its type
/// names (<see cref="ProductionSection.Behaviour"/>), registered by name in the mod set's registry
/// <see cref="Registry"/> (<see cref="SimulationCatalog.Named"/>; the contract is <see cref="IWorkBehaviour"/>). A type whose
/// data names none runs the base behaviour of its working mode, the original's data value (<c>BuildingProperty +0x80</c>,
/// <c>bp_setWorkingMode</c>): core.game's data stage writes that name into the type (<see cref="WriteBaseNames"/>), so every
/// building type of a mod set names its behaviour and the load checks it as any other (<see cref="SlotUses.Check"/>).
/// </summary>
[ModApi]
public static class WorkBehaviourNames
{
    /// <summary>
    /// The registry of the work behaviours.
    /// </summary>
    public const string Registry = SlotRegistries.WorkBehaviour;

    public const string Foresting = "work.foresting";
    public const string Mining = "work.mining";
    public const string Farming = "work.farming";
    public const string Fishing = "work.fishing";
    public const string SettlerBreeding = "work.settlerBreeding";
    public const string Catapult = "work.catapult";
    public const string Producing = "work.producing";
    public const string Hunting = "work.hunting";
    public const string Idling = "work.idling";
    public const string Sacrifice = "work.sacrifice";
    public const string AnimalBreeding = "work.animalBreeding";
    public const string Scholar = "work.scholar";

    /// <summary>
    /// The base behaviour of a working mode; a value outside the original's 0..11 gives <c>work.&lt;value&gt;</c>, which
    /// nothing registers.
    /// </summary>
    public static string BaseName(BuildingWorkingMode mode) => mode switch
    {
        BuildingWorkingMode.Foresting => Foresting,
        BuildingWorkingMode.Mining => Mining,
        BuildingWorkingMode.Farming => Farming,
        BuildingWorkingMode.Fishing => Fishing,
        BuildingWorkingMode.SettlerBreeding => SettlerBreeding,
        BuildingWorkingMode.Catapult => Catapult,
        BuildingWorkingMode.Producing => Producing,
        BuildingWorkingMode.Hunting => Hunting,
        BuildingWorkingMode.Idling => Idling,
        BuildingWorkingMode.Sacrifice => Sacrifice,
        BuildingWorkingMode.AnimalBreeding => AnimalBreeding,
        BuildingWorkingMode.Scholar => Scholar,
        _ => $"work.{(int)mode}",
    };

    /// <summary>
    /// The behaviour a building type runs: the name of <see cref="ProductionSection.Behaviour"/>; for a type that names
    /// none (a definition no data stage of core.game finished: a test's, or one a later mod's final fix made) the base
    /// behaviour of its working mode.
    /// </summary>
    public static string Of(BuildingDef type) =>
        type.Production.Behaviour.Use.Length > 0 ? type.Production.Behaviour.Use : BaseName(type.Production.WorkingMode);

    /// <summary>
    /// core.game's final fix of the data stage: every building type that names no behaviour gets the base behaviour of its
    /// working mode (<see cref="BaseName"/>) written into <see cref="ProductionSection.Behaviour"/>; returns how many. The
    /// name is part of the definition from then on (the registry checksum covers it). It runs before the final fixes of the
    /// mods after core.game: a final fix that changes a type's working mode sets or clears its behaviour too.
    /// </summary>
    public static int WriteBaseNames(Registry registry)
    {
        int written = 0;
        if (!registry.TryGetKind(BaseKinds.Building, out var kind)) return 0;
        foreach (var e in kind.Entries)
        {
            if (e.Definition is not BuildingDef d || d.Production.Behaviour.Use.Length > 0) continue;
            d.Production.Behaviour = new SlotUse(BaseName(d.Production.WorkingMode));
            written++;
        }
        return written;
    }
}
