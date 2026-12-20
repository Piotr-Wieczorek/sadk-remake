using Sadk.Engine;
using System.Runtime.CompilerServices;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The fights and the fight groups of the field military (<c>FightList</c>, <c>FightGroupList</c>; military.md §3.5.1, §3.6.1,
/// §3.8), owned by <see cref="MilitarySystem"/>: creation and deletion, the fight tick (<c>Fight::Update</c> S 005715a0), the side
/// lists, entering and leaving (<c>SoldierFightState::EnterFight</c> S 0065b840, <c>LeaveFight</c> S 0065be90, <c>ReleaseAll</c>
/// S 0065bfe0), the groups and the opponent links (<c>MilitaryLink_*</c> S 0053cf50..S 0053d1e0), the gathering slots, the groups
/// as a soldier sees them, and the capture of the target (S 00571440, S 00571af0, S 00574c50).
/// </summary>
public sealed class FightController : MilitaryPart
{
    internal FightController(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    AttackDispatch AttackDispatch => Military.AttackDispatch;

    FightAssigner FightAssigner => Military.FightAssigner;

    FightCellSearch FightCellSearch => Military.FightCellSearch;

    Garrisons Garrisons => Military.Garrisons;

    /// <summary>
    /// The fights in creation order (<c>FightList</c>).
    /// </summary>
    internal List<Fight> List { get; } = new();

    /// <summary>
    /// The fight groups in creation order (<c>FightGroupList</c>).
    /// </summary>
    internal List<FightGroup> GroupList { get; } = new();

    /// <summary>
    /// The fights' pass of <c>NMilitary::System::Update</c> S 0056ffb0: in creation order, each updated
    /// (<see cref="UpdateFight"/>), then deleted when inactive.
    /// [decision: closed — a step of the military's tick; a fight's decisions are military.fight's]
    /// </summary>
    internal void UpdateFights()
    {
        for (int i = 0; i < List.Count;)
        {
            var f = List[i];
            UpdateFight(f);
            if (!f.IsActive(Military))
            {
                DeleteFight(f);
                continue;
            }
            i++;
        }
    }

    /// <summary>
    /// The fight with the id, or null.
    /// </summary>
    public Fight? FightById(EntityId id)
    {
        foreach (var f in List)
            if (f.Id == id) return f;
        return null;
    }

    /// <summary>
    /// The fight a building is the target of, null when none.
    /// </summary>
    public Fight? FightOf(Building b)
    {
        if (!b.Fight.IsValid) return null;
        foreach (var f in List)
            if (f.Id == b.Fight) return f;
        return null;
    }

    /// <summary>
    /// <c>FightList::CreateFight(attacker)</c>: a new id, <c>startCountdown = mi_setWaitForTacticTime</c>, appended; "fight added"
    /// (slot +0x34).
    /// </summary>
    internal Fight CreateFight(int attacker)
    {
        var f = new Fight(World.Ids.NewId(), attacker, Config.WaitForTacticTime, Military.KindCount);
        List.Add(f);
        World.Emit(new EntityAdded(f.Id, EntityKind.Fight, null, attacker, MapPos.None, new FinePos(-1, -1), AddReason.Placed));
        return f;
    }

    /// <summary>
    /// <c>MilitaryLink_LinkFightToTargetBuilding</c> S 0053cf50: the building's three exchange slots cleared and its fight set
    /// (<c>Military::AttachFight</c> S 005606b0); the fight's target and target cell set, the defender only while −1
    /// (<c>Fight::SetTargetBuilding</c> S 00570760, with the computer players' attack watch).
    /// </summary>
    public void LinkFightToTarget(Building b, Fight f)
    {
        for (int slot = 0; slot < 3; slot++) Garrisons.ClearSlot(b, slot);
        b.Fight = f.Id;
        f.Target = b.Id;
        f.TargetCell = b.Cell;
        if (f.DefenderPlayer == -1)
        {
            f.DefenderPlayer = b.Owner;
            Ai?.FightCreated(f);
        }
        RefreshPhase(f);
    }

    /// <summary>
    /// <c>Fight::dtor</c> S 00571790: "fight removed", the watch removed, the target unlinked, the groups deleted; a side's
    /// remaining soldiers are unlinked (the soldier lists' destructors); then the ships, last first
    /// (<see cref="IMilitaryNavy.FightDeleted"/>). The remake's <see cref="FightEnded"/> (its target and outcome read as the
    /// deletion begins, <see cref="OutcomeOf"/>) goes right before the fight's <see cref="EntityRemoved"/>.
    /// [decision: closed — a step of the fights' pass, after the fight's end (FightEnded); a fight ends by its phase]
    /// </summary>
    void DeleteFight(Fight f)
    {
        var ended = new FightEnded(f.Id, f.AttackerPlayer, f.DefenderPlayer, BuildingById(f.Target)?.Id ?? EntityId.None, f.TargetCell,
            OutcomeOf(f));
        List.Remove(f);
        Ai?.FightRemoved(f);
        if (BuildingById(f.Target) is { } b && b.Fight == f.Id) b.Fight = EntityId.None;
        for (int side = 0; side < 2; side++)
        {
            foreach (var g in f.GroupsOf(side).ToArray()) DeleteGroup(g);
            foreach (var id in f.Sides[side].SoldierList.ToArray())
                if (SoldierById(id) is { } s && s.FightState.Fight == f) UnlinkFromFight(s, f);
        }
        Navy?.FightDeleted(f);
        World.Emit(ended);
        World.Emit(new EntityRemoved(f.Id, EntityKind.Fight, null, f.AttackerPlayer, f.TargetCell, new FinePos(-1, -1), RemoveReason.Removed));
    }

    /// <summary>
    /// How the fight would end if it ended now (<see cref="FightEnded"/>, which reports it at the deletion), from what
    /// <c>Fight::GetPhase</c> S 005708a0 reads after its countdown test: no target that resolves →
    /// <see cref="FightOutcome.NoTarget"/>; the target the attacker's → <see cref="FightOutcome.Won"/>; else the ending flag set →
    /// <see cref="FightOutcome.Cancelled"/>, not set → <see cref="FightOutcome.Lost"/>. Reads only; a ship that carries the
    /// fight's soldiers keeps the fight alive, so a sea mission may ask while its soldiers come back.
    /// </summary>
    [ModApi]
    public FightOutcome OutcomeOf(Fight f)
    {
        if (BuildingById(f.Target) is not { } target) return FightOutcome.NoTarget;
        if (target.Owner == f.AttackerPlayer) return FightOutcome.Won;
        return f.Ending ? FightOutcome.Cancelled : FightOutcome.Lost;
    }

    /// <summary>
    /// <c>Fight::GetPhase</c> S 005708a0 [known]: start countdown running → Gathering; ending → Ending; no valid target →
    /// NoTarget; target owned by the attacker → TargetCaptured; else Fighting (0, which <c>Military_IsField8A0Zero</c> S 00570d10
    /// tests).
    /// </summary>
    [ModApi(Since = "0.4")]
    public FightPhase PhaseOf(Fight f) => PhaseWith(f, BuildingById(f.Target));

    /// <summary>
    /// <c>Fight::GetPhase</c> S 005708a0 with the target building given: the original reads the target through its reference's
    /// cached pointer (<c>Generic_GetDword18</c>), so a building inside its own destructor still counts; the remake has already
    /// taken it out of the village's index then (<see cref="ReleaseTargetBuilding"/>).
    /// [decision: closed — the phase test of the fight's deletion with its dying target; a fight's phase is OutcomeOf and Fight's state]
    /// </summary>
    static FightPhase PhaseWith(Fight f, Building? target)
    {
        if (f.StartCountdown != 0) return FightPhase.Gathering;
        if (f.Ending) return FightPhase.Ending;
        if (target is null) return FightPhase.NoTarget;
        return target.Owner == f.AttackerPlayer ? FightPhase.TargetCaptured : FightPhase.Fighting;
    }

    void RefreshPhase(Fight f)
    {
        var phase = PhaseOf(f);
        if (phase == f.Phase) return;
        f.Phase = phase;
        World.Emit(new FightChanged(f.Id));
    }

    /// <summary>
    /// <c>NMilitary::Fight::Update</c> S 005715a0: inactive → nothing; the start countdown goes down and at 0 the defenders are
    /// dispatched with the target's defence fraction, the fight recorded for the computer players, the gathering positions and
    /// slots computed and, when a side has no sword soldier (side 0 tested first; no soldier of a kind that fights at close
    /// quarters, <see cref="MilitarySystem.HasNoMelee"/>), both contact flags set; then, not ending, a
    /// player in peace time while the phase is Fighting sets ending with the end countdown 0; ending, at countdown 0 every
    /// attacker is flagged and the countdown goes down (not below −1, not while the cinematic flag is set); last the assignment
    /// pass when dirty and started.
    /// [decision: closed — a step of the fights' pass; a fight's decisions are military.fight's]
    /// </summary>
    void UpdateFight(Fight f)
    {
        if (!f.IsActive(Military)) return;
        if (f.StartCountdown != 0 && --f.StartCountdown == 0)
        {
            float fraction = BuildingById(f.Target)?.Military.DefenceFraction ?? 0f;
            AttackDispatch.DispatchDefenders(f, fraction);
            Ai?.RecordFight(f);
            FightCellSearch.ComputeGatheringPositions(f);
            UpdateGatheringSlots(f);
            for (int side = 0; side < 2; side++)
                if (Military.HasNoMelee(f.Sides[side]))
                {
                    f.OpenFire();
                    break;
                }
        }
        if (!f.Ending)
        {
            if ((IsPeaceTime(f.AttackerPlayer) || IsPeaceTime(f.DefenderPlayer)) && PhaseOf(f) == FightPhase.Fighting)
            {
                f.Ending = true;
                f.EndCountdown = 0;
            }
        }
        else
        {
            if (f.EndCountdown == 0) ReleaseAttackers(f);
            if (f.EndCountdown > -1 && !CinematicActive) f.EndCountdown--;
        }
        if (f.StartCountdown == 0 && f.AssignDirty)
        {
            FightAssigner.Assign(f);
            f.AssignDirty = false;
        }
        RefreshPhase(f);
    }

    /// <summary>
    /// <c>Fight::ReleaseAttackers</c> S 005714a0: every attacker retreats (<see cref="Retreat"/>).
    /// </summary>
    public void ReleaseAttackers(Fight f)
    {
        foreach (var id in f.Sides[0].SoldierList)
            if (SoldierById(id) is { } s) Retreat(s);
    }

    /// <summary>
    /// One soldier leaves its fight as the attackers do when a retreat's countdown runs out (the per-soldier body of
    /// <c>Fight::ReleaseAttackers</c> S 005714a0): <c>leftFight</c> and <c>retarget</c> set; at its next decision it walks
    /// home (<see cref="IFightTactics.ShouldLeave"/>). The whole side's retreat is <see cref="RequestCancel"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void Retreat(Soldier s)
    {
        s.FightState.LeftFight = true;
        s.FightState.Retarget = true;
    }

    /// <summary>
    /// <c>Military_RequestCancel</c> S 00570900 (retreat 0x2000E) [known]: fight+0xb4 = properties+0x5c → +0x118
    /// (<c>actionsInFightDelayTime</c>), fight+0xb8 (ending) = 1.
    /// </summary>
    public void RequestCancel(Fight f)
    {
        f.Ending = true;
        f.EndCountdown = Config.ActionsInFightDelayTime;
        RefreshPhase(f);
    }

    /// <summary>
    /// <c>Fight::ReleaseTargetBuilding</c> S 00571720, when the target building goes (<c>Military::dtor</c> S 005706f0 →
    /// <c>UnlinkFightFromTargetBuilding</c> S 0053cf80): in phase Fighting (<c>GetPhase</c> S 005708a0, evaluated with the
    /// building being removed, which the original still reaches through the target reference) with an engageable defender left
    /// (<c>OpposingSideHasEngageableSoldier(this, 0)</c> S 00571140) the fight ends after <c>actionsInFightDelayTime / 10</c>;
    /// the target is cleared.
    /// </summary>
    public void ReleaseTargetBuilding(Fight f, Building target)
    {
        if (PhaseWith(f, target) == FightPhase.Fighting && SideHasEngageable(f, 1))
        {
            f.Ending = true;
            f.EndCountdown = Config.ActionsInFightDelayTime / 10;
        }
        f.Target = EntityId.None;
        RefreshPhase(f);
    }

    public static int SideOf(Fight f, Soldier s) => s.Player != f.AttackerPlayer ? 1 : 0;

    public bool SideHasEngageable(Fight f, int side)
    {
        foreach (var id in f.Sides[side].SoldierList)
            if (SoldierById(id) is { } s && !s.FightState.LeftFight) return true;
        return false;
    }

    /// <summary>
    /// <c>Fight::OpposingSideHasEngageableSoldierFor</c> S 005711c0: the other side has a soldier without <c>leftFight</c>.
    /// </summary>
    public bool OpposingSideHasEngageable(Fight f, Soldier s) => SideHasEngageable(f, 1 - SideOf(f, s));

    public bool AnyMemberLeftFight(FightSoldierList list)
    {
        foreach (var id in list.SoldierList)
            if (SoldierById(id) is { } s && s.FightState.LeftFight) return true;
        return false;
    }

    /// <summary>
    /// <c>SoldierFightState::ShouldLeaveFight</c> S 0065b780: <c>military.fight</c>'s answer for the soldier's fight
    /// (<see cref="IFightTactics.ShouldLeave"/>); without a fight, <c>leftFight</c>.
    /// </summary>
    public bool ShouldLeaveFight(Soldier s) =>
        s.FightState.Fight is { } f ? Military.Tactics.ShouldLeave(new FightContext(Military, f), s) : s.FightState.LeftFight;

    /// <summary>
    /// <c>SoldierFightState::LinkToFight</c> S 0065b760 → <c>MilitaryLink_LinkSoldierToFight</c> S 0053cfb0: the fight reference,
    /// the side list (<c>AddSoldierToSide</c> S 00571110: counts by kind, ever added, assignDirty); <c>leftFight</c> cleared. The
    /// soldier's side is its owner's (the attacker's or not). A soldier in its building leaves to join it as a defender bound
    /// by its home's fight does (state 0xc, <see cref="SoldierJobs"/>); one bound elsewhere follows the fight's states from
    /// wherever it stands.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void LinkToFight(Soldier s, Fight f)
    {
        s.FightState.Fight = f;
        var list = f.Sides[SideOf(f, s)];
        list.Add(s.Id, s.SoldierKind);
        f.AssignDirty = true;
        s.FightState.LeftFight = false;
        World.Emit(new FightChanged(f.Id));
    }

    /// <summary>
    /// <c>MilitaryLink_UnlinkSoldierFromFight</c> S 0053cfe0: <c>Fight::RemoveSoldier</c> S 005719b0 (out of the side list, the
    /// count down, assignDirty, the gathering slots again; the last attacker gone while the target stands and is not the
    /// attacker's: <c>!attack failed</c> to the attacker, <c>!attack averted</c> to the target's owner), then the reference.
    /// </summary>
    [ModApi]
    public void UnlinkFromFight(Soldier s, Fight f)
    {
        int side = SideOf(f, s);
        var list = f.Sides[side];
        list.Remove(s.Id, s.SoldierKind);
        f.AssignDirty = true;
        UpdateGatheringSlots(f);
        if (side == 0 && list.SoldierList.Count == 0 && BuildingById(f.Target) is { } target && target.Owner != f.AttackerPlayer)
        {
            Village.PostMilitaryMessage(f.AttackerPlayer, "!attack failed", target);
            Village.PostMilitaryMessage(target.Owner, "!attack averted", target);
        }
        s.FightState.Fight = null;
        World.Emit(new FightChanged(f.Id));
    }

    /// <summary>
    /// <c>SoldierFightState::EnterFight</c> S 0065b840: "entered fight" (slot +0x28); an attacker joins the target's attacker list,
    /// a defender its defender list; <c>inFight</c> set, <c>retarget</c> cleared.
    /// </summary>
    public void EnterFight(Soldier s)
    {
        var fs = s.FightState;
        var f = fs.Fight!;
        World.Emit(new SoldierFightLinkChanged(s.Id, f.Id, true));
        if (BuildingById(f.Target) is { } b)
        {
            if (s.Player == f.AttackerPlayer)
            {
                b.Military.Attackers.Add(s.Id);
                fs.AttackedBuilding = b.Id;
            }
            else
            {
                b.Military.Defenders.Add(s.Id);
                fs.DefendedBuilding = b.Id;
            }
        }
        fs.InFight = true;
        fs.Retarget = false;
    }

    /// <summary>
    /// <c>SoldierFightState::LeaveFight</c> S 0065be90: "left fight" (slot +0x2c) when inside; out of the target's attacker and
    /// defender lists, the opponent and the group unlinked, every group targeting it deleted, the three cells −1,
    /// <c>leftFight</c> set, the hit flag and <c>inFight</c> cleared.
    /// </summary>
    public void LeaveFight(Soldier s)
    {
        var fs = s.FightState;
        if (fs.InFight) World.Emit(new SoldierFightLinkChanged(s.Id, fs.Fight?.Id ?? EntityId.None, false));
        if (fs.AttackedBuilding.IsValid)
        {
            BuildingById(fs.AttackedBuilding)?.Military.Attackers.Remove(s.Id);
            fs.AttackedBuilding = EntityId.None;
        }
        if (fs.DefendedBuilding.IsValid)
        {
            BuildingById(fs.DefendedBuilding)?.Military.Defenders.Remove(s.Id);
            fs.DefendedBuilding = EntityId.None;
        }
        if (fs.Opponent.IsValid) UnlinkOpponent(s, fs.Opponent);
        if (fs.Group is { } g) UnlinkMember(g, s);
        while (fs.TargetedBy.Count > 0) DeleteGroup(fs.TargetedBy[0]);
        fs.CellA = fs.CellB = MapPos.None;
        fs.CellC = new FinePos(-1, -1);
        fs.LeftFight = true;
        fs.StrikeHits = false;
        fs.InFight = false;
    }

    /// <summary>
    /// <c>SoldierFightState::ReleaseAll</c> S 0065bfe0 (death, entering a building, unbinding): <see cref="LeaveFight"/>, every
    /// soldier attacking it loses its opponent, out of the fight, off its ship.
    /// </summary>
    public void ReleaseAll(Soldier s)
    {
        LeaveFight(s);
        var fs = s.FightState;
        while (fs.Attackers.Count > 0)
        {
            var id = fs.Attackers[0];
            if (SoldierById(id) is { } attacker) UnlinkOpponent(attacker, s.Id);
            else fs.Attackers.RemoveAt(0);
        }
        if (fs.Fight is { } f) UnlinkFromFight(s, f);
        // NavyLink_UnlinkMilitarySoldier S 0053c0a0
        if (Navy is { } navy) navy.UnlinkMilitarySoldier(s);
        else s.Ship = EntityId.None;
    }

    /// <summary>
    /// <c>MilitaryLink_LinkSoldierToOpponent</c> S 0053d0f0.
    /// </summary>
    public static void LinkOpponent(Soldier s, Soldier opponent)
    {
        s.FightState.Opponent = opponent.Id;
        opponent.FightState.Attackers.Add(s.Id);
    }

    /// <summary>
    /// <c>MilitaryLink_UnlinkSoldierFromOpponent</c> S 0053d120.
    /// </summary>
    public void UnlinkOpponent(Soldier s, EntityId opponent)
    {
        if (s.FightState.Opponent == opponent) s.FightState.Opponent = EntityId.None;
        if (SoldierById(opponent) is { } o) o.FightState.Attackers.Remove(s.Id);
    }

    // ── groups ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A new group (<c>FightGroupList::Create</c>, a new id), linked to its fight's side (<c>MilitaryLink_LinkFightGroupToOwner</c>
    /// S 0053d0b0).
    /// </summary>
    public FightGroup CreateGroup(Fight f, int side, int kind, MapPos cell)
    {
        var g = new FightGroup(World.Ids.NewId(), f, side, kind, cell);
        GroupList.Add(g);
        f.GroupsOf(side).Add(g);
        return g;
    }

    public static void LinkGroupTarget(FightGroup g, Soldier target)
    {
        g.Target = target.Id;
        target.FightState.TargetedBy.Add(g);
    }

    public static void LinkMember(FightGroup g, Soldier s)
    {
        g.MemberList.Add(s.Id);
        s.FightState.Group = g;
    }

    public static void UnlinkMember(FightGroup g, Soldier s)
    {
        g.MemberList.Remove(s.Id);
        if (s.FightState.Group == g) s.FightState.Group = null;
    }

    /// <summary>
    /// <c>FightGroupList::RemoveById</c> S 00574570 with the group's destructor: members, target and fight unlinked.
    /// [decision: closed — a step of the fight's deletion and of RemoveDeadGroups]
    /// </summary>
    void DeleteGroup(FightGroup g)
    {
        if (!GroupList.Remove(g)) return;
        foreach (var id in g.Members.ToArray())
            if (SoldierById(id) is { } m) UnlinkMember(g, m);
        g.MemberList.Clear();
        if (SoldierById(g.Target) is { } t) t.FightState.TargetedBy.Remove(g);
        g.Fight.GroupsOf(g.Side).Remove(g);
    }

    // ── gathering slots ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Fight::UpdateGatheringSlots</c> S 00570710: the mode (S 00577210: side 0 without sword soldier + 1, side 1 + 2; without a
    /// soldier of a kind that fights at close quarters, <see cref="MilitarySystem.HasNoMelee"/>), then
    /// each side's slot (<c>GetSlotForSide</c> S 00576b10: mode 0 both centre; 1 attackers centre, defenders far; 2 attackers
    /// near, defenders centre; 3 the current slots when both are set and differ, else as 2).
    /// </summary>
    public void UpdateGatheringSlots(Fight f)
    {
        f.GatheringMode = (Military.HasNoMelee(f.Sides[0]) ? 1 : 0) + (Military.HasNoMelee(f.Sides[1]) ? 2 : 0);
        for (int side = 0; side < 2; side++) f.Sides[side].GatheringSlot = SlotForSide(f, side, f.GatheringMode);
    }

    static int SlotForSide(Fight f, int side, int mode)
    {
        switch (mode)
        {
            case 0: return 0;
            case 1: return side != 0 ? 1 : 0;
            case 3:
                int a = f.Sides[0].GatheringSlot, b = f.Sides[1].GatheringSlot;
                if (a != -1 && b != -1 && a != b) return side == 0 ? a : b;
                goto case 2;
            case 2: return side != 0 ? 0 : 2;
            default: return -1;
        }
    }

    /// <summary>
    /// <c>Fight::GetGatheringCellForSoldier</c> S 00570c60: the cell of the soldier's side's slot.
    /// </summary>
    public static MapPos GatheringCellFor(Fight f, Soldier s)
    {
        int slot = f.Sides[SideOf(f, s)].GatheringSlot;
        return slot is >= 0 and < 3 ? f.Gathering[slot] : MapPos.None;
    }

    /// <summary>
    /// <c>MilitaryFight_PickGatheringSide</c> S 00576b80: the gathering slot the soldier kind <paramref name="kind"/> gives on the
    /// side (<see cref="ISoldierKind.GatheringSlot"/>; the original's: a sword soldier, one that fights at its opponent's side,
    /// the side's slot; a bow attacker, one that fights from afar, slot 1 when the side's slot is 0, else 0; a bow defender slot
    /// 2 when the side's slot is 0, else 0).
    /// </summary>
    public int PickGatheringSlot(Fight f, int side, int kind, bool ranged) =>
        Military.KindTable[kind].Kind.GatheringSlot(side, f.Sides[side].GatheringSlot, ranged);

    /// <summary>
    /// <c>Fight::RequestReassignForSoldier</c> S 00570c90: assignDirty; a sword soldier whose opponent stands still sets both
    /// contact flags (the first melee contact opens fire for the archers).
    /// </summary>
    public void RequestReassign(Fight f, Soldier s)
    {
        f.AssignDirty = true;
        if (!s.IsRanged && SoldierById(s.FightState.Opponent) is { } o && !o.Movement.IsBusy) f.OpenFire();
    }

    // ── groups as the soldier sees them ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Fight::FindGroupContainingSoldier</c> S 00571e50 / <c>_B</c> S 00571f20: the first group of the side with the soldier as a
    /// member.
    /// </summary>
    public static FightGroup? GroupContaining(Fight f, int side, Soldier s)
    {
        foreach (var g in f.GroupsOf(side))
            if (g.Members.Contains(s.Id)) return g;
        return null;
    }

    /// <summary>
    /// <c>Fight::FindGroupOfSoldier</c> S 00571c60: the first group of the side with the soldier as a member or as its target.
    /// </summary>
    public static FightGroup? GroupOf(Fight f, int side, Soldier s)
    {
        foreach (var g in f.GroupsOf(side))
            if (g.Members.Contains(s.Id) || g.Target == s.Id) return g;
        return null;
    }

    /// <summary>
    /// <c>Fight::FindGroupByMemberAndAnchor</c> S 00571d60: the first group of the side with <paramref name="member"/> as a member
    /// and <paramref name="target"/> as its target.
    /// </summary>
    public static FightGroup? GroupByMemberAndTarget(Fight f, int side, EntityId member, EntityId target)
    {
        foreach (var g in f.GroupsOf(side))
            if (g.Target == target && g.Members.Contains(member)) return g;
        return null;
    }

    /// <summary>
    /// <c>Fight::GetSoldierGroupTarget</c> S 00572020: the target of the group containing the soldier, null without.
    /// </summary>
    public Soldier? GroupTargetOf(Fight f, Soldier s) => GroupContaining(f, SideOf(f, s), s) is { } g ? SoldierById(g.Target) : null;

    /// <summary>
    /// <c>Fight::IsMeleeGroupNotOutnumbered</c> S 00572060.
    /// </summary>
    public bool IsMeleeGroupNotOutnumbered(Fight f, Soldier s)
    {
        if (s.IsRanged) return false;
        int side = SideOf(f, s);
        if (GroupContaining(f, side, s) is not { } own) return false;
        var g = GroupByMemberAndTarget(f, 1 - side, own.Target, s.Id);
        if (g is null || !Military.IsMeleeKind(g.Kind)) return true;
        if (own.Members.Count < g.Members.Count) return false;
        if (own.Members.Count > g.Members.Count) return true;
        return side == 0;
    }

    public IEnumerable<Soldier> SideSoldiers(Fight f, int side)
    {
        foreach (var id in f.Sides[side].SoldierList.ToArray())
            if (SoldierById(id) is { } s) yield return s;
    }

    // ── capture (military.md §3.8) ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Fight::CanSoldierEnterTargetBuilding</c> S 00571440: the fight's target's garrison policy decides
    /// (<see cref="IGarrisonPolicy.CanEnter"/>, the original's test in <see cref="GarrisonPolicy.CanEnter"/>); false without a
    /// target.
    /// </summary>
    public bool CanSoldierEnterTargetBuilding(Fight f, Soldier s)
    {
        if (BuildingById(f.Target) is not { } target) return false;
        var (policy, g) = Garrisons.PolicyOf(target);
        return policy.CanEnter(g, f, s);
    }

    /// <summary>
    /// <c>Military_SoldierCaptureTargetBuilding</c> S 00571af0: <c>military.fight</c>'s conquest of the soldier's fight's target
    /// (<see cref="IFightTactics.Conquer"/>); nothing without a fight or a target.
    /// </summary>
    public void CaptureTargetBuilding(Soldier s)
    {
        if (s.FightState.Fight is not { } f || BuildingById(f.Target) is not { } target) return;
        Military.Tactics.Conquer(new FightContext(Military, f), s, target);
    }

    /// <summary>
    /// <c>Military_TryAssignSoldierToBuilding</c> S 00574c50: the building's garrison policy makes room or refuses
    /// (<see cref="IGarrisonPolicy.TakeIn"/>: while <c>wanted − garrison − orders − 1 &lt; 0</c> an open order is cancelled; with
    /// none left and still negative the soldier is not taken); a soldier taken leaves its old home, leaves the mission of
    /// the ship that brought it (<c>NavyLink_UnlinkMilitarySoldier</c> S 0053c0a0) and joins the garrison.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void TryAssignSoldierToBuilding(Building b, Soldier s)
    {
        var (policy, g) = Garrisons.PolicyOf(b);
        if (!policy.TakeIn(g, s)) return;
        if (BuildingById(s.Building) is { } old) UnlinkSoldierQuietly(old, s);
        // [known] S 00574c50 unlinks a valid ship reference (+0xf8) through NavyLink_UnlinkMilitarySoldier: the soldier's link and
        // its entry in the mission's soldiers. Without the list entry the mission (S 005ba250 state 5) would wait for a soldier
        // that sits in the captured building, the ship would never come home and its fight would stay active.
        if (s.Ship.IsValid)
        {
            if (Navy is { } navy) navy.UnlinkMilitarySoldier(s);
            else s.Ship = EntityId.None;
        }
        Garrisons.LinkSoldier(b, s);
    }

    // the home link alone (the capture moves the soldier, it does not leave)
    void UnlinkSoldierQuietly(Building b, Soldier s)
    {
        b.Military.Garrison.Remove(s.Id);
        s.Building = EntityId.None;
        Garrisons.GarrisonChangedOf(b);
    }

    /// <summary>
    /// The transfer's re-binding (<c>TransferBuildingOwnership</c> S 0055a210 step 7): the remembered attackers into the new
    /// building's attacker list, the remembered fight re-attached (<c>LinkFightToTargetBuilding</c>; the defender stays).
    /// </summary>
    [ModApi]
    public void Rebind(Building b, List<EntityId> attackers, EntityId fight)
    {
        foreach (var id in attackers)
            if (SoldierById(id) is { } a)
            {
                b.Military.Attackers.Add(id);
                a.FightState.AttackedBuilding = b.Id;
            }
        foreach (var f in List)
            if (f.Id == fight)
            {
                LinkFightToTarget(b, f);
                break;
            }
    }

    /// <summary>
    /// <c>FightGroupList::FindById</c> S 005742f0: the fight group with the id, linear; null when none.
    /// </summary>
    public FightGroup? GroupById(EntityId id)
    {
        if (!id.IsValid) return null;
        foreach (var g in GroupList)
            if (g.Id == id) return g;
        return null;
    }

    /// <summary>
    /// <c>FightList::IsPlayerInvolved</c> S 00573ad0, over the fights in list order: the player is a fight's attacker, or the owner
    /// of its target building while the target reference is valid, or the owner of the first soldier of its second side
    /// (<c>+0x7c</c>, the defenders). Reads only.
    /// </summary>
    public bool IsPlayerInvolved(int player)
    {
        foreach (var f in List)
        {
            if (f.AttackerPlayer == player) return true;
            if (f.Target.IsValid && World.TryGet<IBuildingView>(f.Target, out var target) && target.Owner == player) return true;
            if (f.Sides[1].SoldierList.Count > 0 && World.TryGet<IEntityView>(f.Sides[1].SoldierList[0], out var soldier) && soldier.Owner == player)
                return true;
        }
        return false;
    }

    /// <summary>
    /// <c>FightGroupList::Update</c> S 005744c0: groups whose target is gone or that have no member are deleted.
    /// [decision: closed — a step of the military's tick]
    /// </summary>
    internal void RemoveDeadGroups()
    {
        for (int i = 0; i < GroupList.Count;)
        {
            var g = GroupList[i];
            if (SoldierById(g.Target) is null || g.Members.Count == 0)
            {
                DeleteGroup(g);
                continue;
            }
            i++;
        }
    }
}
