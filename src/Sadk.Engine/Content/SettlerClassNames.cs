using Sadk.Engine.Simulation;

namespace Sadk.Engine.Content;

/// <summary>
/// The names of the settler classes (docs/remake/mods.md §14.4): what a settler of a profession is, its state machine and its
/// saved state, is the class registered under the name its good gives (<see cref="GoodDef.SettlerClass"/>) in the mod set's
/// registry <see cref="Registry"/> (<see cref="SimulationCatalog.Named"/>; the contract is core.game's <c>ISettlerClass</c>).
/// A good that names none is made of the base class of its settler type (<see cref="Of(SettlerType)"/>), as the original's
/// creator picks one by the type (<c>NSettlers::System::CreateSettler</c> S 00656500, the creators S 006560d0..006563a0);
/// core.game registers the six under these names.
/// </summary>
[ModApi]
public static class SettlerClassNames
{
    /// <summary>
    /// The registry of the settler classes.
    /// </summary>
    public const string Registry = "settlerClass";

    /// <summary>
    /// <c>NSettlers::Worker</c>: works in a building (settler type 0).
    /// </summary>
    public const string Worker = "settler.worker";

    /// <summary>
    /// <c>NSettlers::Constructor</c>: builds a building or a ship (settler type 1).
    /// </summary>
    public const string Constructor = "settler.constructor";

    /// <summary>
    /// <c>NSettlers::Carrier</c>: carries packages on a street (settler type 2).
    /// </summary>
    public const string Carrier = "settler.carrier";

    /// <summary>
    /// <c>NSettlers::Soldier</c>: serves in a military building and fights (settler type 3).
    /// </summary>
    public const string Soldier = "settler.soldier";

    /// <summary>
    /// <c>NSettlers::Specialist</c>: digs at a flag (settler type 4).
    /// </summary>
    public const string Specialist = "settler.specialist";

    /// <summary>
    /// <c>NSettlers::NPC</c>: a figure of the map scripts (settler type 5).
    /// </summary>
    public const string Npc = "settler.npc";

    /// <summary>
    /// The base class of a settler type; null for <see cref="SettlerType.None"/> (no settler is made of such a good).
    /// </summary>
    public static string? Of(SettlerType type) => type switch
    {
        SettlerType.Worker => Worker,
        SettlerType.Constructor => Constructor,
        SettlerType.Carrier => Carrier,
        SettlerType.Soldier => Soldier,
        SettlerType.Specialist => Specialist,
        SettlerType.Npc => Npc,
        _ => null,
    };

    /// <summary>
    /// The class a settler of the good is made of: its <see cref="GoodDef.SettlerClass"/>, else the base class of its settler
    /// type; null for a good of no settler type.
    /// </summary>
    public static string? Of(GoodDef good) =>
        Of(good.SettlerType) is null ? null : good.SettlerClass.Length > 0 ? good.SettlerClass : Of(good.SettlerType);

    /// <summary>
    /// The load's check of a mod set's goods against its settler classes: a good that names a class has a settler type (its
    /// list) and names a class some mod registers; each error names the good's owner and the good. A set without settler
    /// classes (no mod declares the contract) checks nothing.
    /// </summary>
    public static void Check(Registry.Registry registry, NamedImplementations named, Diagnostics diagnostics)
    {
        if (named.Registry(Registry) is null) return;
        foreach (var e in registry.Entries(BaseKinds.Good))
        {
            if (e.Definition is not GoodDef { SettlerClass.Length: > 0 } d) continue;
            if (Of(d.SettlerType) is null)
                diagnostics.Error(e.Owner, $"the good names the settler class {d.SettlerClass} but no SettlerType (Worker, Constructor, Carrier, Soldier, Specialist or Npc: the list its settlers are in)", e.ToString());
            else if (!named.Contains(Registry, d.SettlerClass))
                diagnostics.Error(e.Owner, $"the settler class {d.SettlerClass} is registered by no mod of the set", e.ToString());
        }
    }
}
