using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The military and one of its fights, as <see cref="IFightTactics"/> is asked about it.
/// </summary>
/// <param name="Military">The military system.</param>
/// <param name="Fight">The fight.</param>
[ModApi(Since = "0.4")]
public readonly record struct FightContext(MilitarySystem Military, Fight Fight)
{
    /// <summary>
    /// The fights and groups: the links, the side lists, the groups as a soldier sees them, the operations.
    /// </summary>
    public FightController Fights => Military.FightController;

    /// <summary>
    /// The fight's cell searches.
    /// </summary>
    public FightCellSearch Cells => Military.FightCellSearch;
}

/// <summary>
/// <c>military.fight</c>: the decisions of a fight once its soldiers are bound (military.md §3.6, §3.8): which kind of the
/// enemy's a side fights, how a soldier scores an enemy as its target, the size of the groups, the cells a soldier and a group
/// go to, whether a soldier leaves the fight, and what an attacker does with the target it reaches. The assignment pass
/// (<see cref="FightAssigner"/>, <c>FightAssigner::Update</c> S 00577ec0) and the soldiers' fight states
/// (<see cref="SoldierJobs"/>, S 006594a0) ask it; the links, the side lists and the groups stay the military's
/// (<see cref="FightController"/>). Registered by name; extend it through <see cref="FightTactics"/>, the original's.
/// <para>
/// One object serves every match of the mod set: a piece keeps no state of a match (what it needs to remember of a fight or a
/// soldier lives in a component). Every step is asked on the simulation thread, inside the tick; the scoring and the group
/// plan are asked in the assignment pass's inner loops and must not allocate.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(MilitaryNames.FightRegistry, Pieces = true)]
public interface IFightTactics
{
    /// <summary>
    /// The kind of the enemy's soldiers (a number of <see cref="MilitarySystem.Kinds"/>) that <paramref name="side"/> fights
    /// (<c>FightAssigner::Update</c> S 00577ec0: the enemy's swords, else its bows), set at the start of each assignment pass
    /// (<see cref="Fight.TargetKind"/>).
    /// </summary>
    int TargetKind(in FightContext c, int side);

    /// <summary>
    /// The score of an enemy soldier as a target seen from <paramref name="from"/> (S 00577340, S 00577420), lower is better;
    /// the assignment pass takes the first of the lowest in the side list's order.
    /// </summary>
    int Score(in FightContext c, Soldier candidate, MapPos from);

    /// <summary>
    /// The group sizes for <paramref name="own"/> soldiers of the kind on the side against <paramref name="enemy"/> targets
    /// (<c>FightGroupSizePlan::Init</c> S 00578aa0).
    /// </summary>
    FightGroupSizePlan GroupPlan(in FightContext c, int side, int kind, int own, int enemy);

    /// <summary>
    /// The cell a soldier without a group stands at, from the gathering cell of its slot (<c>Fight::FindFreeGatheringCell</c>
    /// S 00572810); <paramref name="exempt"/> counts as free.
    /// </summary>
    MapPos GatheringCell(in FightContext c, int side, Soldier s, MapPos exempt);

    /// <summary>
    /// The cell of a new group of the kind on the side (<c>Fight::FindFreeGatheringCellForGroup</c> S 00572ab0);
    /// <paramref name="exempt"/> counts as free.
    /// </summary>
    MapPos GroupCell(in FightContext c, int side, int kind, MapPos exempt);

    /// <summary>
    /// The cell a soldier of a group fights from (<c>Fight::ComputeSoldierFightCell</c> S 005728e0).
    /// </summary>
    MapPos FightCell(in FightContext c, Soldier s);

    /// <summary>
    /// The fine position beside its fight cell a soldier of a melee group that is not outnumbered steps to
    /// (<c>Fight::PickSoldierFightSlot</c> S 00572130).
    /// </summary>
    FinePos FightSlot(in FightContext c, Soldier s);

    /// <summary>
    /// Whether the soldier leaves the fight (<c>SoldierFightState::ShouldLeaveFight</c> S 0065b780), asked when it decides
    /// and when it is back on the grid.
    /// </summary>
    bool ShouldLeave(in FightContext c, Soldier s);

    /// <summary>
    /// An attacker that the target's garrison policy lets in (<see cref="IGarrisonPolicy.CanEnter"/>) stands at the target's
    /// flag: the conquest (<c>Military_SoldierCaptureTargetBuilding</c> S 00571af0).
    /// </summary>
    void Conquer(in FightContext c, Soldier s, Building target);
}

/// <summary>
/// The base game's fight, <see cref="MilitaryNames.Fight"/> (<see cref="IFightTactics"/>): the original's decisions at the
/// addresses each step names.
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the fight before
/// it (a constructor taking <see cref="IFightTactics"/>, <see cref="StackedPiece{TSelf, TContract}"/>) keeps every step of the
/// mods below it that it does not override, and <c>base.Step</c> goes one mod down.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(MilitaryNames.Fight)]
/// public sealed class WoundedFirst(IFightTactics below) : FightTactics(below)
/// {
///     public override int Score(in FightContext c, Soldier candidate, MapPos from) =>
///         base.Score(c, candidate, from) - (candidate.HitPoints < candidate.MaxHealth / 2 ? 1000 : 0);
/// }
/// ]]></code>
/// <para>
/// Completeness: the target kind of <c>FightAssigner::Update</c> S 00577ec0, the score of S 00577340 and S 00577420,
/// <c>FightGroupSizePlan::Init</c> S 00578aa0, S 00572810, S 00572ab0, S 005728e0, S 00572130, S 0065b780 and S 00571af0
/// complete, each through the code it names.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(MilitaryNames.Fight)]
public class FightTactics : StackedPiece<FightTactics, IFightTactics>, IFightTactics
{
    /// <summary>
    /// The base game's fight (or a mod's that replaces it).
    /// </summary>
    public FightTactics() { }

    /// <summary>
    /// A fight over the one registered before it.
    /// </summary>
    protected FightTactics(IFightTactics below) : base(below) { }

    /// <summary>
    /// The one object a military falls back on when no mod of the set registers <see cref="MilitaryNames.Fight"/>.
    /// </summary>
    internal static FightTactics Base { get; } = new();

    /// <summary>
    /// S 00577ec0: the enemy side's first kind of <see cref="MilitarySystem.TargetOrder"/> it has current soldiers of, else the
    /// last (<see cref="MilitarySystem.TargetKindAgainst"/>).
    /// </summary>
    public virtual int TargetKind(in FightContext c, int side) =>
        Below?.TargetKind(c, side) ?? c.Military.TargetKindAgainst(c.Fight.Sides[1 - side]);

    /// <summary>
    /// S 00577340, S 00577420: <c>life × 100 / health + 50 × (distance + (present in a building ? 100 : 0))</c>
    /// (<see cref="FightAssigner.Score"/>, the weights of <see cref="MilitaryLimitsSection"/>).
    /// </summary>
    public virtual int Score(in FightContext c, Soldier candidate, MapPos from) =>
        Below?.Score(c, candidate, from) ?? c.Military.FightAssigner.Score(candidate, from, c.Military.Config.Limits);

    /// <summary>
    /// S 00578aa0 with the kind's group cap (<see cref="ISoldierKind.GroupCap"/>: the sword's 6, none for the bow).
    /// </summary>
    public virtual FightGroupSizePlan GroupPlan(in FightContext c, int side, int kind, int own, int enemy) =>
        Below?.GroupPlan(c, side, kind, own, enemy) ?? FightGroupSizePlan.Create(c.Military.KindTable[kind].GroupCap, own, enemy);

    /// <summary>
    /// S 00572810 (<see cref="FightCellSearch.FindFreeGatheringCell"/>).
    /// </summary>
    public virtual MapPos GatheringCell(in FightContext c, int side, Soldier s, MapPos exempt) =>
        Below?.GatheringCell(c, side, s, exempt) ?? c.Cells.FindFreeGatheringCell(c.Fight, side, s, exempt);

    /// <summary>
    /// S 00572ab0 (<see cref="FightCellSearch.FindFreeGroupCell"/>).
    /// </summary>
    public virtual MapPos GroupCell(in FightContext c, int side, int kind, MapPos exempt) =>
        Below?.GroupCell(c, side, kind, exempt) ?? c.Cells.FindFreeGroupCell(c.Fight, side, kind, exempt);

    /// <summary>
    /// S 005728e0 (<see cref="FightCellSearch.ComputeSoldierFightCell"/>).
    /// </summary>
    public virtual MapPos FightCell(in FightContext c, Soldier s) => Below?.FightCell(c, s) ?? c.Cells.ComputeSoldierFightCell(c.Fight, s);

    /// <summary>
    /// S 00572130 (<see cref="FightCellSearch.PickSoldierFightSlot"/>).
    /// </summary>
    public virtual FinePos FightSlot(in FightContext c, Soldier s) => Below?.FightSlot(c, s) ?? c.Cells.PickSoldierFightSlot(c.Fight, s);

    /// <summary>
    /// <c>SoldierFightState::ShouldLeaveFight</c> S 0065b780: <c>leftFight</c>, or the fight has no target and the soldier is
    /// an attacker.
    /// </summary>
    public virtual bool ShouldLeave(in FightContext c, Soldier s) =>
        Below?.ShouldLeave(c, s) ?? (s.FightState.LeftFight || !c.Fight.Target.IsValid && FightController.SideOf(c.Fight, s) == 0);

    /// <summary>
    /// <c>Military_SoldierCaptureTargetBuilding</c> S 00571af0: the target of an enemy is destroyed when it is a headquarters
    /// (<c>!Castle was destroyed!</c> to every other player with the owner's name, removed with spilling), else it changes owner
    /// (<see cref="VillageSystem.TransferBuildingOwnership"/> with the messages) and its garrison policy keeps what it keeps of
    /// the capturer (<see cref="IGarrisonPolicy.Captured"/>: its kind); then the soldier is taken into the new building when it
    /// has room (<see cref="FightController.TryAssignSoldierToBuilding"/>, S 00574c50). The conquest is announced as
    /// <see cref="BuildingConquered"/> after the removal or the transfer, made while wanted.
    /// </summary>
    public virtual void Conquer(in FightContext c, Soldier s, Building target)
    {
        if (Below is { } below)
        {
            below.Conquer(c, s, target);
            return;
        }
        var military = c.Military;
        var players = military.Players;
        int oldOwner = target.Owner;
        if (PlayerTable.IsSlot(target.Owner) && PlayerTable.IsSlot(s.Player) && players[s.Player].IsEnemyOf(players[target.Owner]))
        {
            if (VillageSystem.IsHeadquartersType(target.Definition))
            {
                string name = players[target.Owner].Name;
                for (int p = 0; p < PlayerTable.SlotCount; p++)
                    if (p != target.Owner && players.IsActive(p))
                        military.World.Emit(new MessagePosted(p, "!Castle was destroyed!", 1, target.Cell) { Args = new[] { name } });
                military.Village.RemoveBuilding(target, true);
                if (military.World.Wants<BuildingConquered>())
                    military.World.Emit(new BuildingConquered(target.Id, EntityId.None, target.Type, oldOwner, s.Player, s.Id));
                return;
            }
            var captured = military.Village.TransferBuildingOwnership(target, s.Player, true);
            if (captured is null) return;
            if (military.World.Wants<BuildingConquered>())
                military.World.Emit(new BuildingConquered(target.Id, captured.Id, target.Type, oldOwner, s.Player, s.Id));
            var (policy, g) = military.Garrisons.PolicyOf(captured);
            policy.Captured(g, s);
            target = captured;
        }
        if (target.Owner == s.Player) c.Fights.TryAssignSoldierToBuilding(target, s);
    }
}
