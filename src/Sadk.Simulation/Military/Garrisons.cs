using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using States = Core.Game.Military.MilitarySystem.States;

namespace Core.Game.Military;

/// <summary>
/// The garrisons of the military buildings (military.md §2.4, §3.1, §3.3), owned by <see cref="MilitarySystem"/>: the soldier
/// links (<c>VillageLink_LinkSoldier</c> S 0053c4c0, <c>VillageLink_UnlinkSoldier</c> S 0053c4f0), the pairs and the order slots,
/// the presence tests, the HP-scaled capacity, the zones and the wanted size, the per-building upkeep with its three exchanges
/// (<c>NVillage::Military::Update</c> S 005609b0), and the kind toggle.
/// </summary>
[ModApi]
public sealed class Garrisons : MilitaryPart
{
    internal Garrisons(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    FightController FightController => Military.FightController;

    /// <summary>
    /// The military's constants (<see cref="MilitaryConfigDef.Limits"/>: the zone limits, the release cooldown, the upkeep and
    /// message periods, the flag's soldier cap, the replacement's health divisor).
    /// </summary>
    MilitaryLimitsSection Limits => Config.Limits;

    readonly Dictionary<BuildingDef, IGarrisonPolicy> policies = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The garrison policy a building type runs (<see cref="GarrisonPolicies.Of"/>) in the world's mod set; the original's
    /// when no mod registers <see cref="GarrisonPolicies.Original"/>; a name no mod registers is an
    /// <c>InvalidOperationException</c> naming the type.
    /// </summary>
    public IGarrisonPolicy PolicyOf(BuildingDef type)
    {
        if (policies.TryGetValue(type, out var known)) return known;
        var name = GarrisonPolicies.Of(type);
        IGarrisonPolicy policy = World.Named.TryGet<IGarrisonPolicy>(GarrisonPolicies.Registry, name, out var named) ? named
            : name == GarrisonPolicies.Original ? GarrisonPolicy.Base
            : throw new InvalidOperationException($"the building {type.Name} runs the garrison policy {name}, which no mod of the set registers");
        policies[type] = policy;
        return policy;
    }

    /// <summary>
    /// The policy of the building's type and the context it decides in.
    /// </summary>
    public (IGarrisonPolicy Policy, GarrisonContext Context) PolicyOf(Building b) => (PolicyOf(b.Definition), new GarrisonContext(Military, b));

    /// <summary>
    /// The cell of a building's entrance flag (<c>Building+0xa0</c> → flag <c>+0x28</c>); the anchor stepped in direction 1 when
    /// the flag cannot be resolved; (−1, −1) for no building.
    /// </summary>
    public MapPos EntranceFlagCell(EntityId building)
    {
        if (BuildingById(building) is not { } b) return MapPos.None;
        if (b.EntranceFlag.IsValid && World.TryGetSystem<StreetNetSystem>(out var net) && net.FlagById(b.EntranceFlag) is { } flag) return flag.Cell;
        return HexGrid.Step(b.Cell, 1);
    }

    // ── links ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>VillageLink_LinkSoldier</c> S 0053c4c0: the soldier into the garrison and its home reference set (S 00658740).
    /// </summary>
    public void LinkSoldier(Building b, Soldier s)
    {
        b.Military.Garrison.Add(s.Id);
        s.Building = b.Id;
        GarrisonChangedOf(b);
    }

    /// <summary>
    /// <c>VillageLink_UnlinkSoldier</c> S 0053c4f0: out of the garrison, then <see cref="OnUnlinkedFromHome"/>.
    /// </summary>
    public void UnlinkSoldier(Building b, Soldier s)
    {
        b.Military.Garrison.Remove(s.Id);
        OnUnlinkedFromHome(s);
        GarrisonChangedOf(b);
    }

    /// <summary>
    /// <c>Soldier::OnUnlinkedFromHome</c> S 00659140: a soldier standing idle on its home's door and in no fight goes back into
    /// stock when the home is a headquarters type (state 2), else leaves the building (state 7); in every case its order is
    /// removed, its pairing dissolved and its home cleared.
    /// [decision: closed — a step of UnlinkSoldier, which a mod calls]
    /// </summary>
    void OnUnlinkedFromHome(Soldier s)
    {
        if (BuildingById(s.Building) is { } home && !s.Movement.IsBusy && s.Cell == home.Entrance && !s.FightState.IsInFight)
        {
            if (VillageSystem.IsHeadquartersType(home.Definition)) s.State = SettlerStates.Entered;
            else s.SetStateAndStartMovie(s.OwnLeaveBuilding, SettlerStates.SoldierLeaveToFight);
        }
        if (s.Order is { } order) Village.RemoveOrder(order);
        if (SoldierById(s.PairedSoldier) is { } paired) UnlinkPair(paired, s);
        s.Building = EntityId.None;
    }

    /// <summary>
    /// <c>MilitaryLink_LinkSoldierPair</c> S 0053d270: each soldier's paired reference points at the other.
    /// </summary>
    public static void LinkPair(Soldier a, Soldier b)
    {
        a.PairedSoldier = b.Id;
        b.PairedSoldier = a.Id;
    }

    /// <summary>
    /// <c>MilitaryLink_UnlinkSoldierPair</c> S 0053d290: <c>UnlinkPairedSoldier</c> S 006587f0 both ways; a soldier waiting in an
    /// order slot leaves the slot and loses its order building.
    /// </summary>
    public void UnlinkPair(Soldier a, Soldier b)
    {
        UnlinkPairedSoldier(a);
        UnlinkPairedSoldier(b);
    }

    void UnlinkPairedSoldier(Soldier s)
    {
        s.PairedSoldier = EntityId.None;
        if (BuildingById(s.OrderBuilding) is { } ob) UnlinkFromOrderSlot(s, ob);
    }

    /// <summary>
    /// <c>MilitaryLink_LinkSoldierToOrderSlot</c> S 0053d3d0: into the slot's waiting list, the order building set.
    /// </summary>
    public void LinkToOrderSlot(Soldier s, Building b, int slot)
    {
        b.Military.Slots[slot].Waiting.Add(s.Id);
        s.OrderBuilding = b.Id;
    }

    /// <summary>
    /// <c>MilitaryLink_UnlinkSoldierFromOrderSlot</c> S 0053d400: out of whichever slot holds it, the order building cleared.
    /// </summary>
    public void UnlinkFromOrderSlot(Soldier s, Building b)
    {
        foreach (var slot in b.Military.Slots)
            if (slot.Waiting.Remove(s.Id)) break;
        s.OrderBuilding = EntityId.None;
    }

    /// <summary>
    /// <c>Soldier::UnlinkOrderAndPairing</c> S 006588d0: out of the order building's slot, the pairing dissolved, the order removed.
    /// </summary>
    public void UnlinkOrderAndPairing(Soldier s)
    {
        if (BuildingById(s.OrderBuilding) is { } ob) UnlinkFromOrderSlot(s, ob);
        if (SoldierById(s.PairedSoldier) is { } paired) UnlinkPair(paired, s);
        if (s.Order is { } order) Village.RemoveOrder(order);
    }

    // ── presence ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Soldier::IsPresentInBuilding</c> S 00658f90: a home, not moving, on the home's door cell (<c>+0xf8</c>), and in no fight
    /// unless <paramref name="ignoreFight"/>.
    /// </summary>
    public bool IsPresentInBuilding(Soldier s, bool ignoreFight) =>
        BuildingById(s.Building) is { } b && !s.Movement.IsBusy && s.Cell == b.Entrance && (ignoreFight || !s.FightState.IsInFight);

    /// <summary>
    /// <c>Soldier::IsIdleInBuilding</c> S 00659060: present, in no fight, no order building, no paired soldier, no order.
    /// </summary>
    public bool IsIdleInBuilding(Soldier s) =>
        IsPresentInBuilding(s, false) && !s.OrderBuilding.IsValid && !s.PairedSoldier.IsValid && s.Order is null;

    /// <summary>
    /// <c>Soldier::IsAvailableInBuilding</c> S 00659370: state 0xc and present (fight not ignored).
    /// </summary>
    public bool IsAvailableInBuilding(Soldier s) => s.State == SettlerStates.IdleOutside && IsPresentInBuilding(s, false);

    /// <summary>
    /// <c>Soldier::IsOnHomeBuildingCell</c> S 00659010: on the home's anchor cell (<c>+0x20</c>).
    /// </summary>
    public bool IsOnHomeBuildingCell(Soldier s) => BuildingById(s.Building) is { } b && s.Cell == b.Cell;

    /// <summary>
    /// The level of a soldier's good for its owner's tribe (<c>FindSoldierLevel</c>), −1 when it is none.
    /// </summary>
    public int LevelOf(Soldier s) => TribeOf(s.Player) is { } tribe ? SoldierTable.FindSoldierLevel(Config, tribe, s.Profession) : -1;

    /// <summary>
    /// The tribe of a player slot, null for none.
    /// </summary>
    public RegistryEntry? TribeOf(int player) => PlayerTable.IsSlot(player) ? Players[player].Tribe : null;

    /// <summary>
    /// The garrison's soldiers in list order (the entries whose soldier still exists).
    /// </summary>
    public IEnumerable<Soldier> GarrisonOf(Building b)
    {
        foreach (var id in b.Military.Garrison)
            if (SoldierById(id) is { } s) yield return s;
    }

    /// <summary>
    /// The soldier of the garrison's entry <paramref name="i"/>, null when the index is outside or the soldier gone.
    /// </summary>
    public Soldier? GarrisonAt(Building b, int i) => i >= 0 && i < b.Military.Garrison.Count ? SoldierById(b.Military.Garrison[i]) : null;

    /// <summary>
    /// <c>Soldiers::AllSoldiersOfKind</c>: every garrison soldier is of the kind.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool AllSoldiersOfKind(Building b, int kind)
    {
        var garrison = b.Military.Garrison;
        for (int i = 0; i < garrison.Count; i++)
            if (SoldierById(garrison[i]) is { } s && s.SoldierKind != kind) return false;
        return true;
    }

    // whether a garrison soldier is in a fight (the walk of GarrisonOf without its iterator: the buildings ask every tick)
    bool AnySoldierInFight(Building b)
    {
        var garrison = b.Military.Garrison;
        for (int i = 0; i < garrison.Count; i++)
            if (SoldierById(garrison[i]) is { } s && s.FightState.IsInFight) return true;
        return false;
    }

    // ── capacity, zones, wanted size ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Building::GetHpScaledSoldierCapacity</c> S 0055c1a0: <c>max(1, trunc(hitpointRatio × soldierLimit))</c>.
    /// </summary>
    public static int Capacity(Building b) => Capacity(b.HitpointRatio, b.Definition.Military.SoldierLimit);

    /// <summary>
    /// The capacity from the float32 hit-point ratio and the soldier limit.
    /// </summary>
    public static int Capacity(float hitpointRatio, int soldierLimit)
    {
        int n = (int)((double)hitpointRatio * soldierLimit);
        return n > 1 ? n : 1;
    }

    /// <summary>
    /// <c>ClassifyIndex_0_1_2</c> S 00553f20: below <see cref="MilitaryLimitsSection.NearZone"/> (19) → 2, up to
    /// <see cref="MilitaryLimitsSection.MediumZone"/> (24) → 1, above → 0 (−1 classifies as 2).
    /// </summary>
    public int Zone(int distance) => Zone(Limits, distance);

    /// <summary>
    /// <see cref="Zone(int)"/> by the limits of a military configuration.
    /// </summary>
    public static int Zone(MilitaryLimitsSection limits, int distance) =>
        distance < limits.NearZone ? 2 : distance <= limits.MediumZone ? 1 : 0;

    /// <summary>
    /// <c>GetProximityZoneA</c>: −1 for a building that is not occupied, else the zone of <c>enemyDistanceA</c>.
    /// </summary>
    public static int ProximityZoneA(Building b) => b.TerritoryActive ? Zone(b.Village.MilitaryConfig.Limits, b.Military.EnemyDistanceA) : -1;

    /// <summary>
    /// <c>GetProximityZoneB</c>.
    /// </summary>
    public static int ProximityZoneB(Building b) => b.TerritoryActive ? Zone(b.Village.MilitaryConfig.Limits, b.Military.EnemyDistanceB) : -1;

    /// <summary>
    /// The owner's garrison fraction of a zone (<c>NPlayer::Military+0x08</c>: far, medium, near).
    /// </summary>
    public float Fraction(int player, int zone)
    {
        var m = Players[player].Military;
        return zone switch { 0 => m.FarFactor, 1 => m.MediumFactor, _ => m.NearFactor };
    }

    /// <summary>
    /// The building's capacity in soldiers by its garrison policy (<see cref="IGarrisonPolicy.Capacity"/>; the original's
    /// <see cref="Capacity(Building)"/>).
    /// </summary>
    public int CapacityOf(Building b)
    {
        var (policy, g) = PolicyOf(b);
        return policy.Capacity(g);
    }

    /// <summary>
    /// The wanted garrison size by the building's policy (<see cref="IGarrisonPolicy.WantedSize"/>; the original's
    /// <c>Military_GetDesiredGarrisonSize</c> S 00574980).
    /// </summary>
    public int WantedGarrison(Building b)
    {
        var (policy, g) = PolicyOf(b);
        return policy.WantedSize(g);
    }

    /// <summary>
    /// The computer players' threat of the building by its policy (<see cref="IGarrisonPolicy.Threat"/>).
    /// </summary>
    public int ThreatOf(Building b, int typeThreat)
    {
        var (policy, g) = PolicyOf(b);
        return policy.Threat(g, typeThreat);
    }

    /// <summary>
    /// The wanted size from the parts, for the tests: <c>max(min, trunc(capacity × fraction + 0.5))</c>.
    /// </summary>
    public static int WantedGarrison(int capacity, float fraction, bool occupied)
    {
        int wanted = (int)(capacity * (double)fraction + 0.5);
        int minimum = occupied ? 0 : 1;
        return minimum <= wanted ? wanted : minimum;
    }

    /// <summary>
    /// <c>Military::ReleaseSoldier</c> S 0055fc40: unlinked from the building, the cooldown set to 10.
    /// </summary>
    public void ReleaseSoldier(Building b, Soldier s)
    {
        UnlinkSoldier(b, s);
        b.Military.CooldownTicks = Limits.ReleaseCooldown;
    }

    // ── per-building upkeep (village step) ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NVillage::Military::Update</c> S 005609b0, every tick with its finished building: the cooldown down; nothing more for a
    /// headquarters type; the destroy countdown (down unless the cinematic flag is set; at 0 the two messages, the village then
    /// removes the building); when not under attack and a territory building: wrong-kind soldiers are exchanged and nothing
    /// more, else on <c>(tick + unique) mod 20 == 0</c> with zone A not 0 the promotion and the replacement, then with an empty
    /// garrison and open orders the "not connected" counter (the message every 600 counts when no supplier is reachable).
    /// </summary>
    public void UpdateBuilding(Building b)
    {
        var m = b.Military;
        if (m.CooldownTicks != 0) m.CooldownTicks--;
        var d = b.Definition;
        if (VillageSystem.IsHeadquartersType(d)) return;
        if (b.DestroyCountdown < 1)
        {
            if (b.DestroyCountdown == 0) NotifyDestruction(b);
        }
        else if (!CinematicActive) b.DestroyCountdown--;
        if (b.Fight.IsValid || !d.Military.TerritoryBuilding) return;
        var (policy, g) = PolicyOf(b);
        if (HasMisfits(policy, g))
        {
            ExchangeWrongKindSoldiers(policy, g);
            return;
        }
        if (((ulong)b.Id.Value + (uint)World.Tick) % (ulong)Limits.UpkeepPeriod == 0 && ProximityZoneA(b) != 0)
        {
            UpgradeLowestSoldier(policy, g);
            ReplaceSoldiers(b);
        }
        if (m.Garrison.Count == 0 && b.Orders.Count != 0 && ++m.UnconnectedTicks % Limits.UnconnectedMessagePeriod == 0
            && Village.GetSupplyStatus(b, b.Orders[0].Good) == 1)
            Village.PostMilitaryMessage(b.Owner, "!Building is not connected", b, refresh: true);
    }

    /// <summary>
    /// <c>NVillage::Military::StartDestroyCountdown</c> S 0055fc10: the destroy countdown set to <c>mi_setActionsInFightDelayTime</c>;
    /// <see cref="UpdateBuilding"/> counts it down, at 0 the village removes the building.
    /// </summary>
    public void StartDestroyCountdown(Building b) => b.DestroyCountdown = Config.ActionsInFightDelayTime;

    /// <summary>
    /// <c>Military::NotifyDestruction</c> S 00560890: <c>!Military Building Destruction executed</c> to the owner and, under
    /// attack, <c>!Attack Target has been destructed</c> to the attacker.
    /// [decision: closed — the messages of the destroy countdown's end in the garrison's upkeep]
    /// </summary>
    void NotifyDestruction(Building b)
    {
        Village.PostMilitaryMessage(b.Owner, "!Military Building Destruction executed", b);
        if (FightController.FightOf(b) is { } f) Village.PostMilitaryMessage(f.AttackerPlayer, "!Attack Target has been destructed", b);
    }

    // S 005609b0's test (Soldiers::AllSoldiersOfKind, the original policy's Fits): a garrison soldier that does not fit
    // [decision: closed — a step of the garrison's upkeep (UpdateBuilding); its choice is the garrison policy's Fits]
    bool HasMisfits(IGarrisonPolicy policy, in GarrisonContext g)
    {
        var garrison = g.Building.Military.Garrison;
        for (int i = 0; i < garrison.Count; i++)
            if (SoldierById(garrison[i]) is { } s && !policy.Fits(g, s)) return true;
        return false;
    }

    /// <summary>
    /// <c>Military::ExchangeWrongKindSoldiers</c> S 00560190: per garrison soldier that does not fit
    /// (<see cref="IGarrisonPolicy.Fits"/>: of the wrong kind), in list order: absent → unlinked (the index still advances);
    /// idle → its replacement (<see cref="IGarrisonPolicy.Replacement"/>: a level-0 soldier of the wanted kind) ordered through
    /// slot 1 (slot 2 for an exact one, <see cref="GarrisonOrder.Exact"/>); otherwise when <see cref="IsPairedSettlerTypeEqualSoldierType"/> holds its order and pairing are dissolved.
    /// [decision: closed — a step of the garrison's upkeep (UpdateBuilding); its choices are the garrison policy's (Fits, Replacement)]
    /// </summary>
    void ExchangeWrongKindSoldiers(IGarrisonPolicy policy, in GarrisonContext g)
    {
        var b = g.Building;
        for (int i = 0; i < b.Military.Garrison.Count; i++)
        {
            if (GarrisonAt(b, i) is not { } s || policy.Fits(g, s)) continue;
            if (!IsPresentInBuilding(s, true)) UnlinkSoldier(b, s);
            else if (IsIdleInBuilding(s))
            {
                if (policy.Replacement(g, s) is { } r) CreateSoldierOrder(b, r.Exact ? 2 : 1, s, r.Good);
            }
            else if (IsPairedSettlerTypeEqualSoldierType(s)) UnlinkOrderAndPairing(s);
        }
    }

    /// <summary>
    /// <c>Soldier::IsPairedSettlerTypeEqualSoldierType</c> S 00658df0: a paired soldier, no order building, and the paired
    /// soldier's <b>settler type</b> (<c>GoodProperty+0x7c</c>, 3 for every soldier) equal to this soldier's <b>soldier kind</b>
    /// (<c>+0x80</c>, 0 or 1): never true with the shipped data. [original-bug] S 00658df0: kept as the original compares it, a
    /// fix candidate; whether the remake compares the soldier types instead is an open decision (military.md §3.3, spec Q3).
    /// [decision: closed — the original's test inside the exchange and the replacement (S 00560190, S 00560110), kept with its bug; no decision of its own]
    /// </summary>
    bool IsPairedSettlerTypeEqualSoldierType(Soldier s) =>
        SoldierById(s.PairedSoldier) is { } paired && !s.OrderBuilding.IsValid && (int)paired.SettlerType == s.SoldierKind;

    /// <summary>
    /// <c>Military::UpgradeLowestSoldier</c> S 00560250: the promotion the policy picks (<see cref="IGarrisonPolicy.Promotion"/>:
    /// the first idle soldier of the lowest level below the tribe's maximum, a soldier of the next level of its own kind)
    /// ordered through slot 0.
    /// [decision: closed — a step of the garrison's upkeep (UpdateBuilding); its choice is the garrison policy's Promotion]
    /// </summary>
    void UpgradeLowestSoldier(IGarrisonPolicy policy, in GarrisonContext g)
    {
        if (policy.Promotion(g) is { } p) CreateSoldierOrder(g.Building, 0, p.Soldier, p.Good);
    }

    /// <summary>
    /// <c>Military::ReplaceSoldiers</c> S 00560110: per garrison soldier at or below half its health (<c>max / 2</c>, S 0065da50; the divisor
    /// <see cref="MilitaryLimitsSection.ReplacementHealthDivisor"/>) for
    /// which <see cref="IsPairedSettlerTypeEqualSoldierType"/> is false: a pending promotion order without pairing is dissolved
    /// first (<c>HasUnpairedUpgradeOrder</c> S 00659390), then an idle soldier gets the same good ordered through slot 2.
    /// [decision: closed — a step of the garrison's upkeep (UpdateBuilding)]
    /// </summary>
    void ReplaceSoldiers(Building b)
    {
        // the garrison's soldiers as they were at the start (GarrisonOf), in a list of its own; a nested call takes a new one
        var soldiers = replaceSoldiers ?? new List<Soldier>();
        replaceSoldiers = null;
        var garrison = b.Military.Garrison;
        for (int i = 0; i < garrison.Count; i++)
            if (SoldierById(garrison[i]) is { } soldier) soldiers.Add(soldier);
        try
        {
            foreach (var s in soldiers)
            {
                if (s.HitPoints > s.MaxHealth / Limits.ReplacementHealthDivisor || IsPairedSettlerTypeEqualSoldierType(s)) continue;
                if (!s.PairedSoldier.IsValid && !s.OrderBuilding.IsValid && s.Order is { SoldierSlot: 0 }) UnlinkOrderAndPairing(s);
                if (IsIdleInBuilding(s)) CreateSoldierOrder(b, 2, s, s.Profession);
            }
        }
        finally
        {
            soldiers.Clear();
            replaceSoldiers = soldiers;
        }
    }

    List<Soldier>? replaceSoldiers = new();

    /// <summary>
    /// <c>MilitaryOrderSlot::CreateSoldierOrder(oldSoldier, good)</c> S 00568970 → <c>OrderLink_LinkMilitarySlotSoldier</c>
    /// S 0053d2f0: a village order for the good, its slot record holding the building and the old soldier, in the slot's
    /// container and the index; the old soldier's order points at it.
    /// </summary>
    public void CreateSoldierOrder(Building b, int slot, Soldier old, RegistryEntry good)
    {
        var order = Village.CreateSlotOrder(b, slot, old.Id, good);
        b.Military.Slots[slot].Orders.Add(order);
        old.Order = order;
    }

    /// <summary>
    /// <c>VillageMilitaryOrderSlot_Clear</c> S 005689f0: the slot's open orders cancelled and every waiting soldier taken out
    /// (its order building cleared, its pairing dissolved; S 0053d400).
    /// </summary>
    public void ClearSlot(Building b, int slot)
    {
        var s = b.Military.Slots[slot];
        for (int i = s.Orders.Count - 1; i >= 0; i--) Village.RemoveOrder(s.Orders[i]);
        while (s.Waiting.Count > 0)
        {
            var id = s.Waiting[0];
            s.Waiting.RemoveAt(0);
            if (SoldierById(id) is { } w)
            {
                w.OrderBuilding = EntityId.None;
                if (SoldierById(w.PairedSoldier) is { } paired) UnlinkPair(paired, w);
            }
        }
    }

    /// <summary>
    /// The village removed an order of a slot (the order's destructor S 00568c40): out of the slot's container, the old
    /// soldier's order reference cleared.
    /// </summary>
    public void OnSlotOrderRemoved(SettlerOrder order)
    {
        if (order.SlotBuilding is { } b) b.Military.Slots[order.SoldierSlot].Orders.Remove(order);
        if (SoldierById(order.SlotSoldier) is { } old && old.Order == order) old.Order = null;
    }

    /// <summary>
    /// <c>Military::GetToggleSoldierKindBlockReason</c> S 0055fe50 (read 2026-10-16): 2 under attack, 1 a garrison soldier of
    /// another kind, 3 a garrison soldier in a fight, else 0; the same tests as <see cref="CanToggleSoldierKind"/>.
    /// </summary>
    public int ToggleSoldierKindBlockReason(Building b) =>
        b.Fight.IsValid ? 2 : !AllSoldiersOfKind(b, b.SoldierKind) ? 1 : AnySoldierInFight(b) ? 3 : 0;

    /// <summary>
    /// <c>Military::CanToggleSoldierKind</c> S 00560390: not under attack, every soldier of the current kind, none in a fight.
    /// </summary>
    public bool CanToggleSoldierKind(Building b) =>
        !b.Fight.IsValid && AllSoldiersOfKind(b, b.SoldierKind) && !AnySoldierInFight(b);

    /// <summary>
    /// <c>Military::ToggleSoldierKind</c> S 005600d0: the kind flipped (<see cref="ChangeSoldierKind"/>). The base game's toggle
    /// switches between its own two kinds (decision 5 of docs/remake/mod-api.md §4): a building that wants the sword gets the bow,
    /// any other the sword.
    /// </summary>
    public void ToggleSoldierKind(Building b) =>
        ChangeSoldierKind(b, b.SoldierKind == SoldierKind.Sword ? SoldierKind.Bow : SoldierKind.Sword);

    /// <summary>
    /// The building wants soldiers of the kind (a number of <see cref="MilitarySystem.Kinds"/>): <c>Military::ToggleSoldierKind</c>
    /// S 005600d0 with the kind given (the original's toggle flips 0 and 1): the kind set, the building's orders cancelled, the
    /// exchange slots 0 and 2 cleared, the garrison announced. It tests nothing (<see cref="CanToggleSoldierKind"/> is the
    /// toggle's test); its garrison then exchanges the soldiers of the other kind as the toggle's does.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">the match has no kind of the number</exception>
    [ModApi(Since = "0.4")]
    public void ChangeSoldierKind(Building b, int kind)
    {
        if (Military.KindOf(kind) is null) throw new ArgumentOutOfRangeException(nameof(kind), kind, "no soldier kind of the match has the number");
        b.SoldierKind = kind;
        Village.CancelAllOrdersOf(b);
        ClearSlot(b, 0);
        ClearSlot(b, 2);
        GarrisonChangedOf(b);
    }

    /// <summary>
    /// <c>Soldiers::SpawnSoldier(level)</c> S 00566440: a soldier of kind 0 and the level for the owner's tribe made at the door,
    /// linked to the garrison, in state 0xc (S 00658770).
    /// </summary>
    public Soldier? SpawnSoldier(Building b, int level) => SpawnSoldier(b, SoldierKind.Sword, level);

    /// <summary>
    /// <see cref="SpawnSoldier(Building, int)"/> for a soldier of the kind (a number of <see cref="MilitarySystem.Kinds"/>; the
    /// original makes kind 0): the soldier of the kind and the level for the owner's tribe (<see cref="SoldierTable.GetSoldier"/>)
    /// made at the door, linked to the garrison, in state 0xc; null when the tribe has no such soldier. A mod's training of its
    /// own kind makes its soldiers with it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public Soldier? SpawnSoldier(Building b, int kind, int level)
    {
        if (TribeOf(b.Owner) is not { } tribe || SoldierTable.GetSoldier(Config, tribe, kind, level)?.Entry is not { } good) return null;
        if (World.System<SettlerSystem>().CreateSettler(b.Owner, b.Entrance, good, false) is not Soldier s) return null;
        LinkSoldier(b, s);
        s.State = SettlerStates.IdleOutside;
        return s;
    }

    /// <summary>
    /// <c>Depot::CountStoredSoldiers</c>: the soldier goods in the building's store (its output stock), the flag's count of a
    /// headquarters (S 0055fd40).
    /// </summary>
    public static int StoredSoldiers(Building b) => b.OutputStock.SumOf(static good => good.Definition is GoodDef { SettlerType: SettlerType.Soldier });

    /// <summary>
    /// The view's copies: the zone and the flag's soldier count (S 0055fd40: the present soldiers, the stocked soldiers of a
    /// headquarters; at most 10), announced when they change.
    /// [decision: closed — the garrison's change event, emitted by the links (LinkSoldier, UnlinkSoldier), which a mod calls]
    /// </summary>
    internal void GarrisonChangedOf(Building b)
    {
        int count;
        if (VillageSystem.IsHeadquartersType(b.Definition)) count = StoredSoldiers(b);
        else
        {
            count = 0;
            for (int i = 0; i < b.Military.Garrison.Count; i++)
                if (GarrisonAt(b, i) is { } s && IsPresentInBuilding(s, true)) count++;
        }
        if (count > Limits.FlagSoldierCap) count = Limits.FlagSoldierCap;
        int zone = ProximityZoneA(b);
        if (count == b.ViewFlagSoldiers && zone == b.ViewZone) return;
        b.ViewFlagSoldiers = count;
        b.ViewZone = zone;
        World.Emit(new GarrisonChanged(b.Id, count, zone));
    }

    /// <summary>
    /// <c>VillageOrder_LinkSettlerToDestination</c> S 00561e20 for a slot order (categories 4, 1, 5 → slots 1, 0, 2;
    /// <c>VillageOrder_LinkSoldierToMilitarySlot</c> S 00561dd0): the new soldier paired with the old one and put into the slot's
    /// waiting list with the building as its order building.
    /// </summary>
    public void LinkSlotSoldier(Soldier soldier, SettlerOrder order)
    {
        if (order.SlotBuilding is not { } b) return;
        if (SoldierById(order.SlotSoldier) is { } old) LinkPair(soldier, old);
        LinkToOrderSlot(soldier, b, order.SoldierSlot);
    }
}
