using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

// The fight object and the soldiers' links to it (military.md §3.5.1, §3.6.1): creation and deletion, the fight tick
// (Fight::Update S 005715a0, read 2026-10-16), the side lists, entering and leaving (SoldierFightState::EnterFight S 0065b840,
// LeaveFight S 0065be90, ReleaseAll S 0065bfe0), the groups and the opponent links (MilitaryLink_* S 0053cf50..S 0053d1e0).
public sealed partial class MilitarySystem
{
    /// <summary>
    /// The fight with the id, or null.
    /// </summary>
    public Fight? FightById(EntityId id)
    {
        foreach (var f in fights)
            if (f.Id == id) return f;
        return null;
    }

    /// <summary>
    /// The fight a building is the target of, null when none.
    /// </summary>
    public Fight? FightOf(Building b)
    {
        if (!b.Fight.IsValid) return null;
        foreach (var f in fights)
            if (f.Id == b.Fight) return f;
        return null;
    }

    /// <summary>
    /// <c>FightList::CreateFight(attacker)</c>: a new id, <c>startCountdown = mi_setWaitForTacticTime</c>, appended; "fight added"
    /// (slot +0x34).
    /// </summary>
    Fight CreateFight(int attacker)
    {
        var f = new Fight(World.Ids.NewId(), attacker, Config.WaitForTacticTime);
        fights.Add(f);
        World.Emit(new EntityAdded(f.Id, EntityKind.Fight, null, attacker, MapPos.None, new FinePos(-1, -1), AddReason.Placed));
        return f;
    }

    /// <summary>
    /// <c>MilitaryLink_LinkFightToTargetBuilding</c> S 0053cf50: the building's three exchange slots cleared and its fight set
    /// (<c>Military::AttachFight</c> S 005606b0); the fight's target and target cell set, the defender only while −1
    /// (<c>Fight::SetTargetBuilding</c> S 00570760, with the computer players' attack watch).
    /// </summary>
    void LinkFightToTarget(Building b, Fight f)
    {
        for (int slot = 0; slot < 3; slot++) ClearSlot(b, slot);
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
    /// (<see cref="IMilitaryNavy.FightDeleted"/>).
    /// </summary>
    void DeleteFight(Fight f)
    {
        fights.Remove(f);
        Ai?.FightRemoved(f);
        if (BuildingById(f.Target) is { } b && b.Fight == f.Id) b.Fight = EntityId.None;
        for (int side = 0; side < 2; side++)
        {
            foreach (var g in f.Groups[side].ToArray()) DeleteGroup(g);
            foreach (var id in f.Sides[side].Soldiers.ToArray())
                if (SoldierById(id) is { } s && s.FightState.Fight == f) UnlinkFromFight(s, f);
        }
        Navy?.FightDeleted(f);
        World.Emit(new EntityRemoved(f.Id, EntityKind.Fight, null, f.AttackerPlayer, f.TargetCell, new FinePos(-1, -1), RemoveReason.Removed));
    }

    /// <summary>
    /// <c>Fight::GetPhase</c> S 005708a0 [known]: start countdown running → Gathering; ending → Ending; no valid target →
    /// NoTarget; target owned by the attacker → TargetCaptured; else Fighting (0, which <c>Military_IsField8A0Zero</c> S 00570d10
    /// tests).
    /// </summary>
    public FightPhase PhaseOf(Fight f) => PhaseWith(f, BuildingById(f.Target));

    /// <summary>
    /// <c>Fight::GetPhase</c> S 005708a0 with the target building given: the original reads the target through its reference's
    /// cached pointer (<c>Generic_GetDword18</c>), so a building inside its own destructor still counts; the remake has already
    /// taken it out of the village's index then (<see cref="ReleaseTargetBuilding"/>).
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
    /// slots computed and, when a side has no sword soldier (side 0 tested first), both contact flags set; then, not ending, a
    /// player in peace time while the phase is Fighting sets ending with the end countdown 0; ending, at countdown 0 every
    /// attacker is flagged and the countdown goes down (not below −1, not while the cinematic flag is set); last the assignment
    /// pass when dirty and started.
    /// </summary>
    void UpdateFight(Fight f)
    {
        if (!f.IsActive(this)) return;
        if (f.StartCountdown != 0 && --f.StartCountdown == 0)
        {
            float fraction = BuildingById(f.Target)?.Military.DefenceFraction ?? 0f;
            DispatchDefenders(f, fraction);
            Ai?.RecordFight(f);
            ComputeGatheringPositions(f);
            UpdateGatheringSlots(f);
            for (int side = 0; side < 2; side++)
                if (f.Sides[side].CountByKind[0] == 0)
                {
                    f.Contact[0] = f.Contact[1] = true;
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
            Assign(f);
            f.AssignDirty = false;
        }
        RefreshPhase(f);
    }

    /// <summary>
    /// <c>Fight::ReleaseAttackers</c> S 005714a0: every attacker gets <c>leftFight</c> and <c>retarget</c>.
    /// </summary>
    void ReleaseAttackers(Fight f)
    {
        foreach (var id in f.Sides[0].Soldiers)
            if (SoldierById(id) is { } s)
            {
                s.FightState.LeftFight = true;
                s.FightState.Retarget = true;
            }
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
    void ReleaseTargetBuilding(Fight f, Building target)
    {
        if (PhaseWith(f, target) == FightPhase.Fighting && SideHasEngageable(f, 1))
        {
            f.Ending = true;
            f.EndCountdown = Config.ActionsInFightDelayTime / 10;
        }
        f.Target = EntityId.None;
        RefreshPhase(f);
    }

    static int SideOf(Fight f, Soldier s) => s.Player != f.AttackerPlayer ? 1 : 0;

    bool SideHasEngageable(Fight f, int side)
    {
        foreach (var id in f.Sides[side].Soldiers)
            if (SoldierById(id) is { } s && !s.FightState.LeftFight) return true;
        return false;
    }

    /// <summary>
    /// <c>Fight::OpposingSideHasEngageableSoldierFor</c> S 005711c0: the other side has a soldier without <c>leftFight</c>.
    /// </summary>
    bool OpposingSideHasEngageable(Fight f, Soldier s) => SideHasEngageable(f, 1 - SideOf(f, s));

    bool AnyMemberLeftFight(FightSoldierList list)
    {
        foreach (var id in list.Soldiers)
            if (SoldierById(id) is { } s && s.FightState.LeftFight) return true;
        return false;
    }

    /// <summary>
    /// <c>SoldierFightState::ShouldLeaveFight</c> S 0065b780: <c>leftFight</c>, or the fight has no target and the soldier is an
    /// attacker.
    /// </summary>
    bool ShouldLeaveFight(Soldier s) =>
        s.FightState.LeftFight || s.FightState.Fight is { } f && !f.Target.IsValid && SideOf(f, s) == 0;

    /// <summary>
    /// <c>SoldierFightState::LinkToFight</c> S 0065b760 → <c>MilitaryLink_LinkSoldierToFight</c> S 0053cfb0: the fight reference,
    /// the side list (<c>AddSoldierToSide</c> S 00571110: counts by kind, ever added, assignDirty); <c>leftFight</c> cleared.
    /// </summary>
    void LinkToFight(Soldier s, Fight f)
    {
        s.FightState.Fight = f;
        var list = f.Sides[SideOf(f, s)];
        list.Soldiers.Add(s.Id);
        list.CountByKind[s.SoldierKind]++;
        list.EverAddedByKind[s.SoldierKind]++;
        f.AssignDirty = true;
        s.FightState.LeftFight = false;
        World.Emit(new FightChanged(f.Id));
    }

    /// <summary>
    /// <c>MilitaryLink_UnlinkSoldierFromFight</c> S 0053cfe0: <c>Fight::RemoveSoldier</c> S 005719b0 (out of the side list, the
    /// count down, assignDirty, the gathering slots again; the last attacker gone while the target stands and is not the
    /// attacker's: <c>!attack failed</c> to the attacker, <c>!attack averted</c> to the target's owner), then the reference.
    /// </summary>
    internal void UnlinkFromFight(Soldier s, Fight f)
    {
        int side = SideOf(f, s);
        var list = f.Sides[side];
        if (list.Soldiers.Remove(s.Id)) list.CountByKind[s.SoldierKind]--;
        f.AssignDirty = true;
        UpdateGatheringSlots(f);
        if (side == 0 && list.Soldiers.Count == 0 && BuildingById(f.Target) is { } target && target.Owner != f.AttackerPlayer)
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
    void EnterFight(Soldier s)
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
    void LeaveFight(Soldier s)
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
    void ReleaseAll(Soldier s)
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
    static void LinkOpponent(Soldier s, Soldier opponent)
    {
        s.FightState.Opponent = opponent.Id;
        opponent.FightState.Attackers.Add(s.Id);
    }

    /// <summary>
    /// <c>MilitaryLink_UnlinkSoldierFromOpponent</c> S 0053d120.
    /// </summary>
    void UnlinkOpponent(Soldier s, EntityId opponent)
    {
        if (s.FightState.Opponent == opponent) s.FightState.Opponent = EntityId.None;
        if (SoldierById(opponent) is { } o) o.FightState.Attackers.Remove(s.Id);
    }

    // ── groups ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A new group (<c>FightGroupList::Create</c>, a new id), linked to its fight's side (<c>MilitaryLink_LinkFightGroupToOwner</c>
    /// S 0053d0b0).
    /// </summary>
    FightGroup CreateGroup(Fight f, int side, int kind, MapPos cell)
    {
        var g = new FightGroup(World.Ids.NewId(), f, side, kind, cell);
        groups.Add(g);
        f.Groups[side].Add(g);
        return g;
    }

    static void LinkGroupTarget(FightGroup g, Soldier target)
    {
        g.Target = target.Id;
        target.FightState.TargetedBy.Add(g);
    }

    static void LinkMember(FightGroup g, Soldier s)
    {
        g.Members.Add(s.Id);
        s.FightState.Group = g;
    }

    static void UnlinkMember(FightGroup g, Soldier s)
    {
        g.Members.Remove(s.Id);
        if (s.FightState.Group == g) s.FightState.Group = null;
    }

    /// <summary>
    /// <c>FightGroupList::RemoveById</c> S 00574570 with the group's destructor: members, target and fight unlinked.
    /// </summary>
    void DeleteGroup(FightGroup g)
    {
        if (!groups.Remove(g)) return;
        foreach (var id in g.Members.ToArray())
            if (SoldierById(id) is { } m) UnlinkMember(g, m);
        g.Members.Clear();
        if (SoldierById(g.Target) is { } t) t.FightState.TargetedBy.Remove(g);
        g.Fight.Groups[g.Side].Remove(g);
    }

    // ── gathering slots ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Fight::UpdateGatheringSlots</c> S 00570710: the mode (S 00577210: side 0 without sword soldier + 1, side 1 + 2), then
    /// each side's slot (<c>GetSlotForSide</c> S 00576b10: mode 0 both centre; 1 attackers centre, defenders far; 2 attackers
    /// near, defenders centre; 3 the current slots when both are set and differ, else as 2).
    /// </summary>
    void UpdateGatheringSlots(Fight f)
    {
        f.GatheringMode = (f.Sides[0].CountByKind[0] == 0 ? 1 : 0) + (f.Sides[1].CountByKind[0] == 0 ? 2 : 0);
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
    static MapPos GatheringCellFor(Fight f, Soldier s)
    {
        int slot = f.Sides[SideOf(f, s)].GatheringSlot;
        return slot is >= 0 and < 3 ? f.Gathering[slot] : MapPos.None;
    }

    /// <summary>
    /// <c>MilitaryFight_PickGatheringSide</c> S 00576b80: a sword soldier the side's slot; a bow attacker slot 1 when the side's
    /// slot is 0, else 0; a bow defender slot 2 when the side's slot is 0, else 0.
    /// </summary>
    static int PickGatheringSlot(Fight f, int side, int kind)
    {
        int slot = f.Sides[side].GatheringSlot;
        if (kind == 0) return slot;
        if (side == 0) return slot == 0 ? 1 : 0;
        return slot == 0 ? 2 : 0;
    }
}
