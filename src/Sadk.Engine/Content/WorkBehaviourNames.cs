using Sadk.Engine.Simulation;

namespace Sadk.Engine.Content;

/// <summary>
/// The names of the work behaviours (docs/remake/mods.md §14.1): what a building's worker does is the behaviour its type
/// names (<see cref="ProductionSection.Behaviour"/>), registered by name in the mod set's registry
/// <see cref="Registry"/> (<see cref="SimulationCatalog.Named"/>; the contract is core.game's <c>IWorkBehaviour</c>). A
/// type that names none runs the base behaviour of its working mode, the original's data value
/// (<c>BuildingProperty +0x80</c>, <c>bp_setWorkingMode</c>), whose names core.game registers.
/// </summary>
[ModApi]
public static class WorkBehaviourNames
{
    /// <summary>
    /// The registry of the work behaviours.
    /// </summary>
    public const string Registry = "workBehaviour";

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
    /// The behaviour a building type runs: the name of <see cref="ProductionSection.Behaviour"/>, or when it names none the
    /// base behaviour of its working mode.
    /// </summary>
    public static string Of(BuildingDef type) =>
        type.Production.Behaviour.Use.Length > 0 ? type.Production.Behaviour.Use : BaseName(type.Production.WorkingMode);

    /// <summary>
    /// The load errors of a mod set's building types against its work behaviours: one per type whose behaviour (<see cref="Of"/>)
    /// no mod of the set registers, naming the type and the mod that defined it. A set without work behaviours (no mod
    /// declares the contract: a set without core.game, which owns the workers) runs no workers, so its types need none.
    /// </summary>
    public static IEnumerable<Diagnostic> Unresolved(Registry.Registry registry, NamedImplementations named)
    {
        if (named.Registry(Registry) is null) yield break;
        foreach (var e in registry.Entries(BaseKinds.Building))
            if (e.Definition is BuildingDef d && Of(d) is var name && !named.Contains(Registry, name))
                yield return new Diagnostic(e.Owner, DiagnosticSeverity.Error, null, $"the building {e.Key} runs the work behaviour {name}, which no mod of the set registers");
    }

    /// <summary>
    /// The load's check of a mod set's building types against its work behaviours: the <see cref="Unresolved"/> errors, and
    /// for every type that names its behaviour (<see cref="ProductionSection.Behaviour"/>) the problems the behaviour finds in
    /// the use (<see cref="ISlotUseCheck.CheckParameters"/>), each naming the type's owner, the type and the use:
    /// <c>[salzfeld] building 'salzfeld.saltworks': work behaviour work.steps: defs/salzfeld.xml:12: step 2 &lt;WalkTo/&gt;: …</c>.
    /// A base behaviour picked by the working mode has no use to check.
    /// </summary>
    public static void Check(Registry.Registry registry, NamedImplementations named, Diagnostics diagnostics)
    {
        diagnostics.AddRange(Unresolved(registry, named));
        foreach (var e in registry.Entries(BaseKinds.Building))
        {
            if (e.Definition is not BuildingDef d || d.Production.Behaviour is not { Use.Length: > 0 } use) continue;
            if (!named.TryGet<ISlotUseCheck>(Registry, use.Use, out var behaviour)) continue;
            IEnumerable<string> problems;
            try
            {
                problems = (behaviour is INamedSlotUseCheck withNames ? withNames.CheckParameters(use, registry, named)
                    : behaviour.CheckParameters(use, registry)).ToList();
            }
            catch (Exception x) when (x is FormatException or ArgumentException) { problems = new[] { x.Message }; }
            foreach (var p in problems) diagnostics.Error(e.Owner, $"work behaviour {use.Use}: {p}", e.ToString());
        }
    }
}
