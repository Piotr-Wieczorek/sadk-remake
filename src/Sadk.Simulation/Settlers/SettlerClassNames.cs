using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// The names of the settler classes (docs/remake/mods.md §14.4): what a settler of a profession is, its state machine and its
/// saved state, is the class registered under the name its good gives (<see cref="GoodDef.SettlerClass"/>) in the mod set's
/// registry <see cref="Registry"/> (<see cref="SimulationCatalog.Named"/>; the contract is <see cref="ISettlerClass"/>).
/// A good whose data names none is made of the base class of its settler type (<see cref="Of(SettlerType)"/>), as the
/// original's creator picks one by the type (<c>NSettlers::System::CreateSettler</c> S 00656500, the creators
/// S 006560d0..006563a0): core.game registers the six under these names, and its data stage writes the name into the good
/// (<see cref="WriteBaseNames"/>).
/// </summary>
[ModApi]
public static class SettlerClassNames
{
    /// <summary>
    /// The registry of the settler classes.
    /// </summary>
    public const string Registry = SlotRegistries.SettlerClass;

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
    /// core.game's final fix of the data stage: every good of a settler type that names no class gets the base class of the
    /// type (<see cref="Of(SettlerType)"/>) written into <see cref="GoodDef.SettlerClass"/>; returns how many. The name is
    /// part of the definition from then on (the registry checksum covers it).
    /// </summary>
    public static int WriteBaseNames(Registry registry)
    {
        int written = 0;
        if (!registry.TryGetKind(BaseKinds.Good, out var kind)) return 0;
        foreach (var e in kind.Entries)
        {
            if (e.Definition is not GoodDef { SettlerClass.Length: 0 } d || Of(d.SettlerType) is not { } name) continue;
            d.SettlerClass = name;
            written++;
        }
        return written;
    }

    /// <summary>
    /// core.game's load check of the goods (<see cref="CoreGameLoadCheck"/>), beside the engine's check that a named class is
    /// registered (<see cref="SlotUses.Check"/>): a good that names a class has a settler type, the list its settlers are in.
    /// </summary>
    public static void Check(Registry registry, Diagnostics diagnostics)
    {
        if (!registry.TryGetKind(BaseKinds.Good, out var kind)) return;
        foreach (var e in kind.Entries)
            if (e.Definition is GoodDef { SettlerClass.Length: > 0 } d && Of(d.SettlerType) is null)
                diagnostics.Error(e.Owner, $"the good names the settler class {d.SettlerClass} but no SettlerType (Worker, Constructor, Carrier, Soldier, Specialist or Npc: the list its settlers are in)", e.ToString());
    }
}
