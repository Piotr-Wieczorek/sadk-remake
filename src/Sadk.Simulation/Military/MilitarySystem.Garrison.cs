using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

// The garrison of military buildings (military.md §2.4, §3.1..§3.3): the soldier links (VillageLink_LinkSoldier S 0053c4c0,
// VillageLink_UnlinkSoldier S 0053c4f0), the presence tests, the HP-scaled capacity, the enemy distances and zones, the
// allocation pass, the per-building upkeep with its three exchanges, and the kind toggle. Each read in Ghidra 2026-10-16.
public sealed partial class MilitarySystem
{
    /// <summary>
    /// The zone limits of <c>ClassifyIndex_0_1_2</c> S 00553f20: below 19 near (2), up to 24 medium (1), beyond far (0).
    /// </summary>
    public const int NearLimit = 19, MediumLimit = 24;

    /// <summary>
    /// The start value of the enemy distance search (S 005337e0).
    /// </summary>
    public const int NoEnemyDistance = 1000;

    /// <summary>
    /// The release cooldown (<c>Military::ReleaseSoldier</c> S 0055fc40, <c>StartSoldierLeaveCooldown</c> S 0055fc30).
    /// </summary>
    public const int ReleaseCooldown = 10;

    /// <summary>
    /// The upkeep period of the promotion and replacement (S 005609b0: <c>(tick + unique) mod 0x14</c>).
    /// </summary>
    public const int UpkeepPeriod = 20;

    /// <summary>
    /// The period of the "not connected" message (S 005609b0).
    /// </summary>
    public const int UnconnectedPeriod = 600;

    /// <summary>
    /// The flag's soldier cap (S 0055fd40).
    /// </summary>
    public const int FlagSoldierCap = 10;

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
    static void LinkPair(Soldier a, Soldier b)
    {
        a.PairedSoldier = b.Id;
        b.PairedSoldier = a.Id;
    }

    /// <summary>
    /// <c>MilitaryLink_UnlinkSoldierPair</c> S 0053d290: <c>UnlinkPairedSoldier</c> S 006587f0 both ways; a soldier waiting in an
    /// order slot leaves the slot and loses its order building.
    /// </summary>
    void UnlinkPair(Soldier a, Soldier b)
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
    void LinkToOrderSlot(Soldier s, Building b, int slot)
    {
        b.Military.Slots[slot].Waiting.Add(s.Id);
        s.OrderBuilding = b.Id;
    }

    /// <summary>
    /// <c>MilitaryLink_UnlinkSoldierFromOrderSlot</c> S 0053d400: out of whichever slot holds it, the order building cleared.
    /// </summary>
    void UnlinkFromOrderSlot(Soldier s, Building b)
    {
        foreach (var slot in b.Military.Slots)
            if (slot.Waiting.Remove(s.Id)) break;
        s.OrderBuilding = EntityId.None;
    }

    /// <summary>
    /// <c>Soldier::UnlinkOrderAndPairing</c> S 006588d0: out of the order building's slot, the pairing dissolved, the order removed.
    /// </summary>
    void UnlinkOrderAndPairing(Soldier s)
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
    bool IsOnHomeBuildingCell(Soldier s) => BuildingById(s.Building) is { } b && s.Cell == b.Cell;

    /// <summary>
    /// The level of a soldier's good for its owner's tribe (<c>FindSoldierLevel</c>), −1 when it is none.
    /// </summary>
    public int LevelOf(Soldier s) => TribeOf(s.Player) is { } tribe ? SoldierTable.FindSoldierLevel(Config, tribe, s.Profession) : -1;

    RegistryEntry? TribeOf(int player) => PlayerTable.IsSlot(player) ? Players[player].Tribe : null;

    IEnumerable<Soldier> GarrisonOf(Building b)
    {
        foreach (var id in b.Military.Garrison)
            if (SoldierById(id) is { } s) yield return s;
    }

    Soldier? GarrisonAt(Building b, int i) => i >= 0 && i < b.Military.Garrison.Count ? SoldierById(b.Military.Garrison[i]) : null;

    /// <summary>
    /// <c>Soldiers::AllSoldiersOfKind</c>: every garrison soldier is of the kind.
    /// </summary>
    bool AllSoldiersOfKind(Building b, int kind)
    {
        foreach (var s in GarrisonOf(b))
            if (s.SoldierKind != kind) return false;
        return true;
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
    /// <c>ClassifyIndex_0_1_2</c> S 00553f20: <c>d &lt; 19</c> → 2, <c>19..24</c> → 1, above → 0 (−1 classifies as 2).
    /// </summary>
    public static int Zone(int distance) => distance < NearLimit ? 2 : distance <= MediumLimit ? 1 : 0;

    /// <summary>
    /// <c>GetProximityZoneA</c>: −1 for a building that is not occupied, else the zone of <c>enemyDistanceA</c>.
    /// </summary>
    public static int ProximityZoneA(Building b) => b.TerritoryActive ? Zone(b.Military.EnemyDistanceA) : -1;

    /// <summary>
    /// <c>GetProximityZoneB</c>.
    /// </summary>
    public static int ProximityZoneB(Building b) => b.TerritoryActive ? Zone(b.Military.EnemyDistanceB) : -1;

    /// <summary>
    /// The owner's garrison fraction of a zone (<c>NPlayer::Military+0x08</c>: far, medium, near).
    /// </summary>
    float Fraction(int player, int zone)
    {
        var m = Players[player].Military;
        return zone switch { 0 => m.FarFactor, 1 => m.MediumFactor, _ => m.NearFactor };
    }

    /// <summary>
    /// <c>Military_GetDesiredGarrisonSize</c> S 00574980: <c>max(occupied ? 0 : 1, trunc(capacity × fraction[zone(A)] + 0.5))</c>,
    /// the product in the FPU's precision and the 0.5 the double at S 007d4a90.
    /// </summary>
    public int WantedGarrison(Building b)
    {
        int zone = Zone(b.Military.EnemyDistanceA);
        int wanted = (int)(Capacity(b) * (double)Fraction(b.Owner, zone) + 0.5);
        int minimum = b.TerritoryActive ? 0 : 1;
        return minimum <= wanted ? wanted : minimum;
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

    // ── distances (every 11th update) ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::Distances::UpdateBuildingEnemyDistances</c> S 00574e40: when the countdown is 0, every territory building that
    /// is not a depot gets its distances A (with the owner's ignore flags) and B (without), and the countdown is 10 again;
    /// otherwise the countdown goes down.
    /// </summary>
    void UpdateDistances()
    {
        if (DistancesCountdown != 0)
        {
            DistancesCountdown--;
            return;
        }
        foreach (var b in Village.TerritoryBuildings)
        {
            if (b.Definition.Depot) continue;
            UpdateBuildingDistances(b);
        }
        DistancesCountdown = DistancesPeriod;
    }

    /// <summary>
    /// <c>Distances::UpdateBuilding</c> S 00574d60.
    /// </summary>
    internal void UpdateBuildingDistances(Building b)
    {
        int zoneBefore = ProximityZoneA(b);
        b.Military.EnemyDistanceA = MinDistanceToEnemyMilitaryBuilding(b.Cell, b.Owner, true);
        b.Military.EnemyDistanceB = MinDistanceToEnemyMilitaryBuilding(b.Cell, b.Owner, false);
        if (ProximityZoneA(b) != zoneBefore) GarrisonChangedOf(b);
    }

    /// <summary>
    /// <c>GameQueryHelper::MinDistanceToEnemyMilitaryBuilding</c> S 005337e0: from 1000, the smallest hex distance to an occupied
    /// territory building of an enemy (with the flags, not of an ignored player); then a nearer own harbour with a route to an
    /// enemy harbour on the cell's landmass replaces it (<see cref="IMilitaryNavy.NearestHarbourWithEnemyRoute"/>, with the same
    /// filter flag).
    /// </summary>
    public int MinDistanceToEnemyMilitaryBuilding(MapPos cell, int player, bool useIgnoreFlags)
    {
        int best = NoEnemyDistance;
        if (!PlayerTable.IsSlot(player)) return best;
        var me = Players[player];
        foreach (var other in Village.TerritoryBuildings)
        {
            if (!PlayerTable.IsSlot(other.Owner) || !me.IsEnemyOf(Players[other.Owner]) || !other.TerritoryActive) continue;
            if (useIgnoreFlags && me.Military.IgnoresDistanceTo(other.Owner)) continue;
            int d = HexGrid.Distance(cell, other.Cell);
            if (d < best) best = d;
        }
        if (Navy?.NearestHarbourWithEnemyRoute(cell, player, useIgnoreFlags) is { } harbour and >= 0 && harbour < best) best = harbour;
        return best;
    }

    // ── allocation (every 21st update) ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NMilitary::Allocation::Update</c> S 00574a00 (military.md §3.2): over the territory buildings that are not depots,
    /// finished and not under attack: <c>deficit = wanted − garrison − open orders</c>; above 0 one order for the level-0
    /// soldier of the building's kind; below 0 the oldest orders are cancelled, absent garrison entries unlinked (no
    /// cooldown), and when the cooldown is 0 the weakest present soldier in no fight is dismissed (cooldown 10).
    /// <para>
    /// [deviation: crash] S 00566140: the original passes the index −1 unchecked when every present soldier is in a fight and
    /// ends the process (<c>Soldiers::GetSoldierObject</c> → <c>_invalid_parameter</c>); here nobody is dismissed then
    /// (military.md §10 Q4).
    /// </para>
    /// </summary>
    void UpdateAllocation()
    {
        if (AllocationCountdown != 0)
        {
            AllocationCountdown--;
            return;
        }
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b.Definition.Depot || !b.Finished || b.Fight.IsValid) continue;
            AllocateBuilding(b);
        }
        AllocationCountdown = AllocationPeriod;
    }

    void AllocateBuilding(Building b)
    {
        int size = WantedGarrison(b);
        int pending = b.Orders.Count;
        int present = b.Military.Garrison.Count;
        int deficit = size - present - pending;
        if (deficit > 0)
        {
            if (TribeOf(b.Owner) is { } tribe && SoldierTable.GetSoldier(Config, tribe, b.SoldierKind, 0)?.Entry is { } good)
                Village.CreateBuildingOrder(b, good);
            return;
        }
        if (deficit == 0) return;
        while (pending != 0 && deficit < 0)
        {
            Village.RemoveOrder(b.Orders[0]);
            deficit++;
            pending--;
        }
        int i = 0;
        while (present != 0)
        {
            if (deficit >= 0 || i >= present)
            {
                if (deficit < 0 && b.Military.CooldownTicks == 0)
                {
                    int weakest = FindWeakestSoldier(b, true);
                    if (GarrisonAt(b, weakest) is { } s) ReleaseSoldier(b, s);
                }
                break;
            }
            var soldier = GarrisonAt(b, i);
            if (soldier is not null && IsPresentInBuilding(soldier, true)) i++;
            else
            {
                if (soldier is not null) UnlinkSoldier(b, soldier);
                else b.Military.Garrison.RemoveAt(i);
                deficit++;
                present--;
            }
        }
    }

    /// <summary>
    /// <c>Soldiers::FindWeakestSoldier(presentOnly)</c> S 00566220: the index of the lowest level (from 5 down, strict, the first
    /// of that level in list order), with <paramref name="presentOnly"/> among the soldiers present in no fight; −1 for none.
    /// </summary>
    int FindWeakestSoldier(Building b, bool presentOnly)
    {
        int bestIndex = -1, bestLevel = SoldierTable.Levels;
        for (int i = 0; i < b.Military.Garrison.Count; i++)
        {
            if (GarrisonAt(b, i) is not { } s) continue;
            if (presentOnly && !IsPresentInBuilding(s, false)) continue;
            int level = LevelOf(s);
            if (level < bestLevel)
            {
                bestLevel = level;
                bestIndex = i;
            }
        }
        return bestIndex;
    }

    /// <summary>
    /// <c>Military::ReleaseSoldier</c> S 0055fc40: unlinked from the building, the cooldown set to 10.
    /// </summary>
    public void ReleaseSoldier(Building b, Soldier s)
    {
        UnlinkSoldier(b, s);
        b.Military.CooldownTicks = ReleaseCooldown;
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
        if (!AllSoldiersOfKind(b, b.SoldierKind))
        {
            ExchangeWrongKindSoldiers(b);
            return;
        }
        if (((ulong)b.Id.Value + (uint)World.Tick) % UpkeepPeriod == 0 && ProximityZoneA(b) != 0)
        {
            UpgradeLowestSoldier(b);
            ReplaceSoldiers(b);
        }
        if (m.Garrison.Count == 0 && b.Orders.Count != 0 && ++m.UnconnectedTicks % UnconnectedPeriod == 0
            && Village.GetSupplyStatus(b, b.Orders[0].Good) == 1)
            Village.PostMilitaryMessage(b.Owner, "!Building is not connected", b, refresh: true);
    }

    /// <summary>
    /// <c>Military::NotifyDestruction</c> S 00560890: <c>!Military Building Destruction executed</c> to the owner and, under
    /// attack, <c>!Attack Target has been destructed</c> to the attacker.
    /// </summary>
    void NotifyDestruction(Building b)
    {
        Village.PostMilitaryMessage(b.Owner, "!Military Building Destruction executed", b);
        if (FightOf(b) is { } f) Village.PostMilitaryMessage(f.AttackerPlayer, "!Attack Target has been destructed", b);
    }

    /// <summary>
    /// <c>Military::ExchangeWrongKindSoldiers</c> S 00560190: per garrison soldier of the wrong kind, in list order: absent →
    /// unlinked (the index still advances); idle → a level-0 soldier of the wanted kind ordered through slot 1; otherwise when
    /// <see cref="IsPairedSettlerTypeEqualSoldierType"/> holds its order and pairing are dissolved.
    /// </summary>
    void ExchangeWrongKindSoldiers(Building b)
    {
        for (int i = 0; i < b.Military.Garrison.Count; i++)
        {
            if (GarrisonAt(b, i) is not { } s || s.SoldierKind == b.SoldierKind) continue;
            if (!IsPresentInBuilding(s, true)) UnlinkSoldier(b, s);
            else if (IsIdleInBuilding(s))
            {
                if (TribeOf(b.Owner) is { } tribe && SoldierTable.GetSoldier(Config, tribe, b.SoldierKind, 0)?.Entry is { } good)
                    CreateSoldierOrder(b, 1, s, good);
            }
            else if (IsPairedSettlerTypeEqualSoldierType(s)) UnlinkOrderAndPairing(s);
        }
    }

    /// <summary>
    /// <c>Soldier::IsPairedSettlerTypeEqualSoldierType</c> S 00658df0: a paired soldier, no order building, and the paired
    /// soldier's <b>settler type</b> (<c>GoodProperty+0x7c</c>, 3 for every soldier) equal to this soldier's <b>soldier kind</b>
    /// (<c>+0x80</c>, 0 or 1): never true with the shipped data. [original-bug] S 00658df0: kept as the original compares it;
    /// whether the Refined mod compares the soldier types instead is an open decision (military.md §3.3, spec Q3).
    /// </summary>
    bool IsPairedSettlerTypeEqualSoldierType(Soldier s) =>
        SoldierById(s.PairedSoldier) is { } paired && !s.OrderBuilding.IsValid && (int)paired.SettlerType == s.SoldierKind;

    /// <summary>
    /// <c>Military::UpgradeLowestSoldier</c> S 00560250: the lowest level among the idle soldiers; below the tribe's maximum of the
    /// building's kind, the first idle soldier of that level gets a soldier of the next level of its own kind ordered through
    /// slot 0.
    /// </summary>
    void UpgradeLowestSoldier(Building b)
    {
        if (TribeOf(b.Owner) is not { } tribe) return;
        int minLevel = SoldierTable.Levels;
        foreach (var s in GarrisonOf(b))
            if (IsIdleInBuilding(s))
            {
                int level = SoldierTable.FindSoldierLevel(Config, tribe, s.Profession);
                if (level < minLevel) minLevel = level;
            }
        if (minLevel == SoldierTable.Levels || minLevel >= SoldierTable.GetMaxSoldierLevel(Config, tribe, b.SoldierKind)) return;
        foreach (var s in GarrisonOf(b).ToArray())
            if (IsIdleInBuilding(s) && SoldierTable.FindSoldierLevel(Config, tribe, s.Profession) == minLevel)
            {
                if (SoldierTable.GetSoldier(Config, tribe, s.SoldierKind, minLevel + 1)?.Entry is { } good) CreateSoldierOrder(b, 0, s, good);
                return;
            }
    }

    /// <summary>
    /// <c>Military::ReplaceSoldiers</c> S 00560110: per garrison soldier at or below half its health (<c>max / 2</c>, S 0065da50) for
    /// which <see cref="IsPairedSettlerTypeEqualSoldierType"/> is false: a pending promotion order without pairing is dissolved
    /// first (<c>HasUnpairedUpgradeOrder</c> S 00659390), then an idle soldier gets the same good ordered through slot 2.
    /// </summary>
    void ReplaceSoldiers(Building b)
    {
        foreach (var s in GarrisonOf(b).ToArray())
        {
            if (s.HitPoints > s.MaxHealth / 2 || IsPairedSettlerTypeEqualSoldierType(s)) continue;
            if (!s.PairedSoldier.IsValid && !s.OrderBuilding.IsValid && s.Order is { SoldierSlot: 0 }) UnlinkOrderAndPairing(s);
            if (IsIdleInBuilding(s)) CreateSoldierOrder(b, 2, s, s.Profession);
        }
    }

    /// <summary>
    /// <c>MilitaryOrderSlot::CreateSoldierOrder(oldSoldier, good)</c> S 00568970 → <c>OrderLink_LinkMilitarySlotSoldier</c>
    /// S 0053d2f0: a village order for the good, its slot record holding the building and the old soldier, in the slot's
    /// container and the index; the old soldier's order points at it.
    /// </summary>
    void CreateSoldierOrder(Building b, int slot, Soldier old, RegistryEntry good)
    {
        var order = Village.CreateSlotOrder(b, slot, old.Id, good);
        b.Military.Slots[slot].Orders.Add(order);
        old.Order = order;
    }

    /// <summary>
    /// <c>VillageMilitaryOrderSlot_Clear</c> S 005689f0: the slot's open orders cancelled and every waiting soldier taken out
    /// (its order building cleared, its pairing dissolved; S 0053d400).
    /// </summary>
    void ClearSlot(Building b, int slot)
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
    internal void OnSlotOrderRemoved(SettlerOrder order)
    {
        if (order.SlotBuilding is { } b) b.Military.Slots[order.SoldierSlot].Orders.Remove(order);
        if (SoldierById(order.SlotSoldier) is { } old && old.Order == order) old.Order = null;
    }

    /// <summary>
    /// <c>Military::GetToggleSoldierKindBlockReason</c> S 0055fe50 (read 2026-10-16): 2 under attack, 1 a garrison soldier of
    /// another kind, 3 a garrison soldier in a fight, else 0; the same tests as <see cref="CanToggleSoldierKind"/>.
    /// </summary>
    public int ToggleSoldierKindBlockReason(Building b) =>
        b.Fight.IsValid ? 2 : !AllSoldiersOfKind(b, b.SoldierKind) ? 1 : GarrisonOf(b).Any(s => s.FightState.IsInFight) ? 3 : 0;

    int IMilitaryQueries.ToggleSoldierKindBlockReason(EntityId building) =>
        BuildingById(building) is { } b ? ToggleSoldierKindBlockReason(b) : -1;

    bool IMilitaryQueries.IsOccupied(EntityId building) => BuildingById(building) is { } b && Village.IsOccupied(b);

    /// <summary>
    /// <c>Military::CanToggleSoldierKind</c> S 00560390: not under attack, every soldier of the current kind, none in a fight.
    /// </summary>
    public bool CanToggleSoldierKind(Building b) =>
        !b.Fight.IsValid && AllSoldiersOfKind(b, b.SoldierKind) && !GarrisonOf(b).Any(s => s.FightState.IsInFight);

    /// <summary>
    /// <c>Military::ToggleSoldierKind</c> S 005600d0: the kind flipped, the building's orders cancelled, slots 0 and 2 cleared.
    /// </summary>
    public void ToggleSoldierKind(Building b)
    {
        b.SoldierKind = (b.SoldierKind + 1) % 2;
        Village.CancelAllOrdersOf(b);
        ClearSlot(b, 0);
        ClearSlot(b, 2);
        GarrisonChangedOf(b);
    }

    /// <summary>
    /// <c>Soldiers::SpawnSoldier(level)</c> S 00566440: a soldier of kind 0 and the level for the owner's tribe made at the door,
    /// linked to the garrison, in state 0xc (S 00658770).
    /// </summary>
    public Soldier? SpawnSoldier(Building b, int level)
    {
        if (TribeOf(b.Owner) is not { } tribe || SoldierTable.GetSoldier(Config, tribe, 0, level)?.Entry is not { } good) return null;
        if (World.System<SettlerSystem>().CreateSettler(b.Owner, b.Entrance, good, false) is not Soldier s) return null;
        LinkSoldier(b, s);
        s.State = SettlerStates.IdleOutside;
        return s;
    }

    /// <summary>
    /// <c>Depot::CountStoredSoldiers</c>: the soldier goods in the building's store (its output stock), the flag's count of a
    /// headquarters (S 0055fd40).
    /// </summary>
    internal static int StoredSoldiers(Building b) =>
        b.OutputStock.Entries.Where(e => e.Key.Definition is GoodDef { SettlerType: SettlerType.Soldier }).Sum(e => e.Value);

    /// <summary>
    /// The view's copies: the zone and the flag's soldier count (S 0055fd40: the present soldiers, the stocked soldiers of a
    /// headquarters; at most 10), announced when they change.
    /// </summary>
    void GarrisonChangedOf(Building b)
    {
        int count;
        if (VillageSystem.IsHeadquartersType(b.Definition)) count = StoredSoldiers(b);
        else count = GarrisonOf(b).Count(s => IsPresentInBuilding(s, true));
        if (count > FlagSoldierCap) count = FlagSoldierCap;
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
    internal void LinkSlotSoldier(Soldier soldier, SettlerOrder order)
    {
        if (order.SlotBuilding is not { } b) return;
        if (SoldierById(order.SlotSoldier) is { } old) LinkPair(soldier, old);
        LinkToOrderSlot(soldier, b, order.SoldierSlot);
    }
}
