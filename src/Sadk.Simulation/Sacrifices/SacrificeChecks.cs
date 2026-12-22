using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// What <see cref="ISacrificeOrderRule"/> is asked: may the sacrifice building <paramref name="Building"/> of
/// <paramref name="Owner"/> order the sacrifice <paramref name="Definition"/> (<paramref name="Def"/> its definition) now. The
/// facts are what <c>VillageSacrifice::CheckCanOrder</c> S 00561240 reads, each read before the rule is asked (no fact changes
/// the world, so reading all of them changes no answer).
/// </summary>
/// <param name="Building">the sacrifice building</param>
/// <param name="Owner">its owner, a player slot</param>
/// <param name="Definition">the sacrifice asked about</param>
/// <param name="Def">its definition</param>
[ModApi(Since = "0.4")]
public readonly record struct SacrificeOrderQuery(EntityId Building, int Owner, RegistryEntry Definition, SacrificeDef Def)
{
    /// <summary>The building's sacrifice is ready (state 2: nothing ordered, running or spent).</summary>
    public bool Ready { get; init; }

    /// <summary>The owner's research runs at this building (<c>SacrificeResearch::IsAtBuilding</c> S 0065fb80).</summary>
    public bool ResearchHere { get; init; }

    /// <summary>The owner has researched the definition.</summary>
    public bool Researched { get; init; }

    /// <summary>The definition cools down for the owner (a cool-down entry, <c>Sacrifice DataRegenerations</c>).</summary>
    public bool CoolingDown { get; init; }

    /// <summary>The owner has an active enemy (<c>PlayerTable::HasEnemyOf</c> S 005bdf30).</summary>
    public bool HasEnemy { get; init; }

    /// <summary>The definition is locked for the owner (<c>Player::IsLocked(owner, 1, id)</c> S 005be970).</summary>
    public bool Locked { get; init; }
}

/// <summary>
/// <c>sacrifice.order</c>: whether a sacrifice building may order a sacrifice now, as the original's code
/// (<c>VillageSacrifice::CheckCanOrder</c> S 00561240, quests-sacrifices-stats.md §3.2.3): 0 when it may, else the reason. Every
/// caller asks it through <see cref="SacrificeSystem.CheckCanOrder"/>: the order command, the computer players, the map
/// scripts and the interface's button. A layer refuses with a code of its own (above 100, so the base codes stay apart) and
/// names its text key (<see cref="RefusalText"/>), or allows what the base refuses.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("sacrifice.order")]
public interface ISacrificeOrderRule
{
    /// <summary>
    /// 0 the sacrifice can be ordered; otherwise the first reason: 1 not ready, 5 the owner's research runs here, 4 the
    /// definition needs research not done, 7 it cools down, 2 it is aimed at enemies and the owner has none, 6 it is locked.
    /// </summary>
    int CanOrder(in SacrificeOrderQuery q);

    /// <summary>
    /// The text key of a refusal code this layer gives (a code of its own, above 100), null for none: the commands refuse with
    /// it (<see cref="CommandResult.Text"/>) and the interface shows it for the code (<see cref="SacrificeSystem.RefusalText"/>).
    /// A layer names its own codes' texts and leaves the others to the rule below (<c>base.RefusalText(code)</c>); core.game
    /// names none (the original's codes have the layouts' texts).
    /// </summary>
    string? RefusalText(int code) => null;
}

/// <summary>
/// core.game's <c>sacrifice.order</c>: the original's tests in its order (S 00561240). Code 3, a building dependence not met,
/// is never given: no definition has one in this build (<c>sf_addBuildingDependence</c> discards its arguments).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSacrificeOrder : ISacrificeOrderRule
{
    /// <inheritdoc/>
    public virtual int CanOrder(in SacrificeOrderQuery q)
    {
        if (!q.Ready) return 1;
        if (q.ResearchHere) return 5;
        if (q.Def.ResearchDuration > 0 && !q.Researched) return 4;
        if (q.CoolingDown) return 7;
        if (q.Def.Target == SacrificeTarget.Enemies && !q.HasEnemy) return 2;
        if (q.Locked) return 6;
        return 0;
    }
}

/// <summary>
/// What <see cref="ISacrificeStartRule"/> is asked: may the sacrifice building <paramref name="Building"/> of
/// <paramref name="Owner"/> start its ordered sacrifice <paramref name="Definition"/> now. The facts are what
/// <c>VillageSacrifice::CheckCanStart</c> S 00560f20 reads, each read before the rule is asked.
/// </summary>
/// <param name="Building">the sacrifice building</param>
/// <param name="Owner">its owner, a player slot</param>
/// <param name="Definition">the ordered sacrifice</param>
/// <param name="Def">its definition</param>
[ModApi(Since = "0.4")]
public readonly record struct SacrificeStartQuery(EntityId Building, int Owner, RegistryEntry Definition, SacrificeDef Def)
{
    /// <summary>A sacrifice runs at this building.</summary>
    public bool Running { get; init; }

    /// <summary>The building's sacrifice is spent (state 0: waiting for its output stock to empty).</summary>
    public bool Spent { get; init; }

    /// <summary>The input stock holds every cost entry, or the order used a free ticket.</summary>
    public bool Paid { get; init; }

    /// <summary>The definition cools down for the owner.</summary>
    public bool CoolingDown { get; init; }

    /// <summary>The owner runs a sacrifice of this definition already (<c>SacrificePlayerData::HasSacrificeOfDef</c> S 00662040).</summary>
    public bool RunsOne { get; init; }

    /// <summary>The owner has an active enemy (<c>PlayerTable::HasEnemyOf</c> S 005bdf30).</summary>
    public bool HasEnemy { get; init; }

    /// <summary>The definition is locked for the owner (<c>Player::IsLocked(owner, 1, id)</c> S 005be970).</summary>
    public bool Locked { get; init; }
}

/// <summary>
/// <c>sacrifice.start</c>: whether a sacrifice building may start its ordered sacrifice now, as the original's code
/// (<c>VillageSacrifice::CheckCanStart</c> S 00560f20, quests-sacrifices-stats.md §3.2.4): 0 when it may, else the reason. Every
/// caller asks it through <see cref="SacrificeSystem.CheckCanStart"/>: the start command, the automatic start of an ordered
/// building of the automatic class (every tick while it waits), the computer players, the map scripts and the interface. A
/// building with nothing ordered gives 1 before the rule is asked.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("sacrifice.start")]
public interface ISacrificeStartRule
{
    /// <summary>
    /// 0 the sacrifice can start; otherwise the first reason: 2 a sacrifice runs here, 4 spent, 3 the input stock lacks a cost
    /// entry, 6 it cools down, 5 the owner runs one of this definition, 7 it is aimed at enemies and the owner has none, 8 it
    /// is locked.
    /// </summary>
    int CanStart(in SacrificeStartQuery q);

    /// <summary>
    /// The text key of a refusal code this layer gives (a code of its own, above 100), null for none: the commands refuse with
    /// it (<see cref="CommandResult.Text"/>) and the interface shows it for the code (<see cref="SacrificeSystem.RefusalText"/>).
    /// A layer names its own codes' texts and leaves the others to the rule below (<c>base.RefusalText(code)</c>); core.game
    /// names none (the original's codes have the layouts' texts).
    /// </summary>
    string? RefusalText(int code) => null;
}

/// <summary>
/// core.game's <c>sacrifice.start</c>: the original's tests in its order (S 00560f20).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSacrificeStart : ISacrificeStartRule
{
    /// <inheritdoc/>
    public virtual int CanStart(in SacrificeStartQuery q)
    {
        if (q.Running) return 2;
        if (q.Spent) return 4;
        if (!q.Paid) return 3;
        if (q.CoolingDown) return 6;
        if (q.RunsOne) return 5;
        if (q.Def.Target == SacrificeTarget.Enemies && !q.HasEnemy) return 7;
        if (q.Locked) return 8;
        return 0;
    }
}

/// <summary>
/// What <see cref="ISacrificeAbortRule"/> is asked: may the sacrifice building <paramref name="Building"/> (of the type
/// <paramref name="Type"/>) abort its running sacrifice or cancel its order now. The facts are what
/// <c>VillageSacrifice::GetAbortOrCancelBlockReason</c> S 00560ed0 reads.
/// </summary>
/// <param name="Building">the sacrifice building</param>
/// <param name="Owner">its owner</param>
/// <param name="Type">the building's type</param>
/// <param name="Definition">the ordered or running sacrifice, null for none (or one the registry lacks)</param>
[ModApi(Since = "0.4")]
public readonly record struct SacrificeAbortQuery(EntityId Building, int Owner, BuildingDef Type, RegistryEntry? Definition)
{
    /// <summary>A sacrifice runs at this building (state 1).</summary>
    public bool Running { get; init; }

    /// <summary>A definition is ordered or running here (the component's definition is not −1).</summary>
    public bool Ordered { get; init; }

    /// <summary>The running sacrifice's definition may be aborted (<c>abortable</c>); false when none runs.</summary>
    public bool Abortable { get; init; }

    /// <summary>The building's sacrifice is spent (state 0).</summary>
    public bool Spent { get; init; }

    /// <summary>The building is of the automatic class (<see cref="SacrificeSystem.IsAutomaticClass"/>), which cannot cancel.</summary>
    public bool Automatic { get; init; }
}

/// <summary>
/// <c>sacrifice.abort</c>: whether a sacrifice building may abort its running sacrifice or cancel its order now, as the
/// original's code (<c>VillageSacrifice::GetAbortOrCancelBlockReason</c> S 00560ed0, quests-sacrifices-stats.md §3.2.8): 0 when
/// it may, else the reason. The abort command and the interface ask it through
/// <see cref="SacrificeSystem.AbortOrCancelBlockReason"/>.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("sacrifice.abort")]
public interface ISacrificeAbortRule
{
    /// <summary>
    /// 0 it may; otherwise: running, 3 when its definition is not abortable; else 1 nothing ordered, 2 spent, 3 a building of
    /// the automatic class.
    /// </summary>
    int CanAbortOrCancel(in SacrificeAbortQuery q);

    /// <summary>
    /// The text key of a refusal code this layer gives (a code of its own, above 100), null for none: the commands refuse with
    /// it (<see cref="CommandResult.Text"/>) and the interface shows it for the code (<see cref="SacrificeSystem.RefusalText"/>).
    /// A layer names its own codes' texts and leaves the others to the rule below (<c>base.RefusalText(code)</c>); core.game
    /// names none (the original's codes have the layouts' texts).
    /// </summary>
    string? RefusalText(int code) => null;
}

/// <summary>
/// core.game's <c>sacrifice.abort</c>: the original's tests in its order (S 00560ed0).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSacrificeAbort : ISacrificeAbortRule
{
    /// <inheritdoc/>
    public virtual int CanAbortOrCancel(in SacrificeAbortQuery q)
    {
        if (q.Running) return q.Abortable ? 0 : 3;
        if (!q.Ordered) return 1;
        if (q.Spent) return 2;
        return q.Automatic ? 3 : 0;
    }
}

/// <summary>
/// What <see cref="ISacrificeResearchRule"/> is asked: may the owner of the sacrifice building <paramref name="Building"/>
/// research the sacrifice <paramref name="Definition"/> there now. The facts are what <c>VillageSacrifice::GetResearchState</c>
/// S 005610c0 reads.
/// </summary>
/// <param name="Building">the sacrifice building</param>
/// <param name="Owner">its owner, a player slot</param>
/// <param name="Definition">the sacrifice asked about</param>
/// <param name="Def">its definition</param>
[ModApi(Since = "0.4")]
public readonly record struct SacrificeResearchQuery(EntityId Building, int Owner, RegistryEntry Definition, SacrificeDef Def)
{
    /// <summary>The owner's research runs (any definition, at any building).</summary>
    public bool ResearchRunning { get; init; }

    /// <summary>The owner has researched the definition.</summary>
    public bool Researched { get; init; }
}

/// <summary>
/// <c>sacrifice.research</c>: whether the owner of a sacrifice building may research a sacrifice there now, as the original's
/// code (<c>VillageSacrifice::GetResearchState</c> S 005610c0, quests-sacrifices-stats.md §3.2.10): 0 when it may, else the
/// state. The computer players and the interface's button ask it through <see cref="SacrificeSystem.ResearchState"/>; a
/// definition the registry lacks gives 2 before the rule is asked.
/// </summary>
[ModApi(Since = "0.4")]
[Slot("sacrifice.research")]
public interface ISacrificeResearchRule
{
    /// <summary>
    /// 0 the research can start; otherwise 2 the definition needs none, 1 the owner's research runs, 3 already researched.
    /// </summary>
    int ResearchState(in SacrificeResearchQuery q);

    /// <summary>
    /// The text key of a refusal code this layer gives (a code of its own, above 100), null for none: the commands refuse with
    /// it (<see cref="CommandResult.Text"/>) and the interface shows it for the code (<see cref="SacrificeSystem.RefusalText"/>).
    /// A layer names its own codes' texts and leaves the others to the rule below (<c>base.RefusalText(code)</c>); core.game
    /// names none (the original's codes have the layouts' texts).
    /// </summary>
    string? RefusalText(int code) => null;
}

/// <summary>
/// core.game's <c>sacrifice.research</c>: the original's tests in its order (S 005610c0).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameSacrificeResearch : ISacrificeResearchRule
{
    /// <inheritdoc/>
    public virtual int ResearchState(in SacrificeResearchQuery q)
    {
        if (q.Def.ResearchDuration <= 0) return 2;
        if (q.ResearchRunning) return 1;
        return q.Researched ? 3 : 0;
    }
}
