using Sadk.Engine;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// One running sacrifice (<c>ai::logic::Sacrifice</c>, 0x58 bytes, ctor S 00661850; quests-sacrifices-stats.md §2.2): its unique
/// id, the building it was started at, owner, target player, start tick, definition and one fired bit per effect.
/// </summary>
[ModApi]
public sealed class RunningSacrifice
{
    internal RunningSacrifice(EntityId id, int owner, int target, RegistryEntry definition, int startTick)
    {
        Id = id;
        Owner = owner;
        Target = target;
        Definition = definition;
        StartTick = startTick;
        Fired = new bool[Def.Effects.Count + Def.NamedEffects.Count];
    }

    /// <summary>
    /// +0x08: the unique id (<c>NLogic::Unique::AssignNew</c>).
    /// </summary>
    public EntityId Id { get; }

    /// <summary>
    /// +0x10: the sacrifice building (<c>NLogic::ReferenceBuilding</c>); none once unlinked.
    /// </summary>
    public EntityId Building { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x30: the owner's player index.
    /// </summary>
    public int Owner { get; }

    /// <summary>
    /// +0x34: the player whose modifier table it changes.
    /// </summary>
    public int Target { get; }

    /// <summary>
    /// +0x38: the logic tick of the start; shifted forward after a cinematic.
    /// </summary>
    public int StartTick { get; internal set; }

    /// <summary>
    /// +0x40: the definition's registry entry.
    /// </summary>
    public RegistryEntry Definition { get; }

    public SacrificeDef Def => (SacrificeDef)Definition.Definition;

    /// <summary>
    /// The definition's original id (<c>SacrificeProperty +0x00</c>).
    /// </summary>
    public int DefinitionId => Definition.Id;

    /// <summary>
    /// +0x44: one bit per entry of the definition's effect list (then one per named effect, <see cref="SacrificeDef.NamedEffects"/>),
    /// set when a one-shot fired.
    /// </summary>
    public bool[] Fired { get; }

    /// <summary>
    /// <c>Sacrifice::IsExpired</c> S 00660050: <c>u32(tick − startTick) &gt;= u32(duration)</c>.
    /// </summary>
    public bool IsExpired(int tick) => unchecked((uint)(tick - StartTick)) >= unchecked((uint)Def.Duration);

    /// <summary>
    /// <c>Sacrifice::GetProgress</c> S 00660090: both values converted as unsigned 32-bit to float, divided in float32.
    /// </summary>
    public float Progress(int tick) => (float)unchecked((uint)(tick - StartTick)) / (float)unchecked((uint)Def.Duration);

    /// <summary>
    /// <c>Sacrifice::GetRemainingTicks</c> S 00660070: <c>duration − tick + startTick</c>.
    /// </summary>
    public int RemainingTicks(int tick) => unchecked(Def.Duration - tick + StartTick);
}

/// <summary>
/// A player's sacrifice research (<c>ai::logic::SacrificeResearch</c>, 0x40 bytes, S 0065ff30; §3.2.10): the researched
/// definitions and the one research that may run.
/// </summary>
public sealed class SacrificeResearch
{
    /// <summary>
    /// +0x00: definition id → logic tick at which its research completed (only the keys are saved).
    /// </summary>
    public SortedDictionary<int, int> Researched { get; } = new();

    /// <summary>
    /// +0x0c: the definition being researched; null before the first research.
    /// </summary>
    public RegistryEntry? Definition { get; internal set; }

    /// <summary>
    /// +0x10.
    /// </summary>
    public int StartTick { get; internal set; }

    /// <summary>
    /// +0x14.
    /// </summary>
    public bool Running { get; internal set; }

    /// <summary>
    /// +0x18: the building the research runs in.
    /// </summary>
    public EntityId Building { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x38: set by <c>SetPlayerIndex</c> S 0065fa40, cleared by <c>Reset</c> S 0065fa80.
    /// </summary>
    public bool HasPlayer { get; internal set; }

    /// <summary>
    /// +0x3c: the player index (−1 after <c>Reset</c>); a building's research reference stores this value as its id.
    /// </summary>
    public int PlayerIndex { get; internal set; } = -1;

    public SacrificeDef? Def => Definition?.Definition as SacrificeDef;

    /// <summary>
    /// <c>SacrificeResearch::GetProgress</c> S 0065fb40: <c>float(u32(tick − start)) / float(researchDuration)</c>, 0 when not
    /// running.
    /// </summary>
    public float Progress(int tick) =>
        Running && Def is { } d ? (float)unchecked((uint)(tick - StartTick)) / (float)d.ResearchDuration : 0f;

    /// <summary>
    /// <c>SacrificeResearch::IsAtBuilding</c> S 0065fb80: running and naming this building.
    /// </summary>
    public bool IsAtBuilding(EntityId building) => Running && Building == building;
}

/// <summary>
/// One player's sacrifice record (<c>ai::logic::SacrificePlayerData</c>, 0x188 bytes, S 00662dd0; §2.2): the running sacrifices
/// the player owns in start order, the modifier table, the cool-downs, the research, the (unreachable) dependencies and free
/// tickets. The lock maps 1 (sacrifices locked for the player) and 2 (sacrifices added to the offer) that the original keeps
/// in the player entry (<c>Player::IsLocked</c> S 005be970, players-victory.md §3.10; not saved) are kept here.
/// </summary>
public sealed class SacrificePlayerData
{
    internal SacrificePlayerData(int index)
    {
        PlayerIndex = index;
        Modifiers = new SacrificeModifiers(index);
    }

    /// <summary>
    /// +0x00: the running sacrifices this player owns, in start order.
    /// </summary>
    public List<RunningSacrifice> Sacrifices { get; } = new();

    /// <summary>
    /// +0x10: set by <c>Init</c>.
    /// </summary>
    public bool HasPlayer { get; internal set; }

    /// <summary>
    /// +0x14: the player index again; the argument of the territory recomputation of the toggle effects.
    /// </summary>
    public int PlayerHandle { get; internal set; } = -1;

    /// <summary>
    /// +0x18: the modifier table other systems read.
    /// </summary>
    public SacrificeModifiers Modifiers { get; }

    /// <summary>
    /// +0x110: definition id → logic tick at which its cool-down began.
    /// </summary>
    public SortedDictionary<int, int> Regenerations { get; } = new();

    /// <summary>
    /// +0x120.
    /// </summary>
    public SacrificeResearch Research { get; } = new();

    /// <summary>
    /// +0x160 <c>SacrificeDependencies</c>: definition id → flag; nothing inserts into it in this build (§3.2.3), kept for the
    /// save.
    /// </summary>
    public SortedDictionary<int, bool> Dependencies { get; } = new();

    /// <summary>
    /// <c>SacrificeDependencies +0x0c</c> / +0x0d / +0x10.
    /// </summary>
    public bool DependenciesHasPlayer { get; internal set; }
    public bool DependenciesFlag0D { get; internal set; }
    public int DependenciesPlayer { get; internal set; } = -1;

    /// <summary>
    /// +0x174: free tickets; nothing increments it (§3.2.3).
    /// </summary>
    public int FreeTickets { get; internal set; }

    /// <summary>
    /// +0x178.
    /// </summary>
    public int PlayerIndex { get; }

    /// <summary>
    /// +0x17c.
    /// </summary>
    public bool Initialized { get; internal set; }

    /// <summary>
    /// The player's lock map 1 for sacrifices (<c>menu.lockSacrifice</c> / <c>unlockSacrifice</c>): a true entry blocks ordering
    /// (code 6) and starting (code 8). Not saved (the scripts set it again in <c>onLoaded</c>).
    /// </summary>
    public SortedDictionary<int, bool> Locks { get; } = new();

    /// <summary>
    /// The player's lock map 2 (<c>menu.addSacrifice</c>): definitions added to the offer after the map's list (§3.2.1). Not saved.
    /// </summary>
    public SortedDictionary<int, bool> AddedOffers { get; } = new();

    /// <summary>
    /// <c>SacrificePlayerData::HasSacrificeOfDef</c> S 00662040.
    /// </summary>
    public bool HasSacrificeOf(int definitionId) => Sacrifices.Exists(s => s.DefinitionId == definitionId);

    /// <summary>
    /// <c>Player::IsLocked(owner, 1, id)</c> S 005be970: a true entry of lock map 1.
    /// </summary>
    public bool IsLocked(int definitionId) => Locks.TryGetValue(definitionId, out bool locked) && locked;
}

/// <summary>
/// The sacrifice part of a building (<c>ai::village::VillageSacrifice</c>, 0x38 bytes, ctor S 00560bd0; §3.2.2; the building's
/// +0x128, <see cref="Building.Sacrifice"/>): allocated for every building, used by buildings of working mode 9, with the
/// building's research reference (+0x12c). The rules are the sacrifice system's (SacrificeSystem.Building.cs); its save, load,
/// checksum and state parts are the building record's (Building.Store.cs).
/// </summary>
public sealed class VillageSacrifice
{
    internal VillageSacrifice(Building building) => Building = building;

    /// <summary>
    /// +0x00: the owner building.
    /// </summary>
    public Building Building { get; }

    /// <summary>
    /// +0x04: 0 spent (waiting for the output stock to empty), 1 running, 2 ready, 3 ordered.
    /// </summary>
    public int State { get; internal set; } = Ready;

    /// <summary>
    /// +0x08: the order was placed with a free ticket (unreachable, §3.2.3).
    /// </summary>
    public bool FreeTicket { get; internal set; }

    /// <summary>
    /// +0x0c: the start parameter, valid only between the start command and the start.
    /// </summary>
    public int TargetPlayer { get; internal set; } = -1;

    /// <summary>
    /// +0x10: the ordered or running definition's id; −1 for none.
    /// </summary>
    public int SacrificeDefId { get; internal set; } = -1;

    /// <summary>
    /// +0x18: the running sacrifice (<c>NLogic::ReferenceSacrifice</c>); none when no sacrifice runs here.
    /// </summary>
    public EntityId Active { get; internal set; } = EntityId.None;

    /// <summary>
    /// Building +0x12c, beside the component: the reference to a research running in the building; its id is the researching
    /// player's index (the research's <c>playerIndex</c>), −1 for none. It may stay set on a building whose research was moved
    /// elsewhere by command 0x20027 (game-commands.md §3.4).
    /// </summary>
    public int ResearchRef { get; internal set; } = -1;

    public static int Spent => 0;
    public static int Running => 1;
    public static int Ready => 2;
    public static int Ordered => 3;
}
