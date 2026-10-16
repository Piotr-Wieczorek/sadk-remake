using Core.Game.Map.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The path-length caches of <c>NMilitary::Attack</c> (<c>MilitaryAttack_GetCachedPathLength</c> S 00575b70): key
/// <c>(index(from) − 1) × 0x10000 + (index(to) − 1)</c> (unsigned), the A* step count or <c>0x7fffffff</c>; emptied when the tick is
/// beyond the stamp plus 111.
/// </summary>
public sealed partial class PathLengthCache
{
    readonly SortedDictionary<uint, int> lengths = new();

    /// <summary>
    /// The lifetime of the cached lengths (S 00575b70: <c>0x6f</c>).
    /// </summary>
    public const int Lifetime = 111;

    /// <summary>
    /// The stamp: the tick of the last flush.
    /// </summary>
    public uint Stamp { get; private set; }

    /// <summary>
    /// The entries in ascending key order.
    /// </summary>
    public IReadOnlyDictionary<uint, int> Lengths => lengths;

    internal int Get(int tick, uint key, Func<int> compute)
    {
        if ((uint)tick > Stamp + Lifetime)
        {
            lengths.Clear();
            Stamp = (uint)tick;
        }
        if (lengths.TryGetValue(key, out int n)) return n;
        return lengths[key] = compute();
    }

    internal void WriteChecksum(ChecksumWriter w)
    {
        w.UInt32(Stamp);
        w.UInt32((uint)lengths.Count);
        foreach (var (key, length) in lengths)
        {
            w.UInt32(key);
            w.Int32(length);
        }
    }
}

// Attacks (military.md §3.5, navy-and-military.md §2, §3): the start (StartAttack S 00576500), the dispatch of attackers and
// defenders (S 00576320, S 00576400), the soldiers one building can send (GetAvailableAttackers S 00575dc0) with the reach
// (S 00575320, overland branch; the sea branch needs harbours) and the reachability through the path cache, the soldier choice
// (AssignBestSoldiers S 005751e0), the target state and the menu's queries; then the capture (S 00571440, S 00571af0,
// S 00574c50).
public sealed partial class MilitarySystem : IAttackQueries
{
    readonly PathLengthCache persistentCache = new(), transientCache = new();
    AStar? pathSearch;

    /// <summary>
    /// The falloff of the reach (S 00574fe0): full up to 12 cells, 0 from 24.
    /// </summary>
    public const int FalloffFull = 12, FalloffEnd = 24, FalloffBase = 36;

    /// <summary>
    /// <c>falloff(a, b)</c> S 00574fe0: <c>d &gt;= 24</c> → 0, else <c>min(36 − d, 24) / 24</c> (f32).
    /// </summary>
    public static float Falloff(int distance) => distance >= FalloffEnd ? 0f : Math.Min(FalloffBase - distance, FalloffEnd) / (float)FalloffEnd;

    /// <summary>
    /// <c>MilitaryAttack_GetCachedPathLength(from, to, persistent)</c> S 00575b70.
    /// </summary>
    int CachedPathLength(MapPos from, MapPos to, bool persistent)
    {
        int w = Map.Width;
        uint key = unchecked((uint)(from.Y * w - 1 + from.X) * 0x10000u + (uint)(to.Y * w - 1 + to.X));
        return (persistent ? persistentCache : transientCache).Get(World.Tick, key, () => PathStepCount(from, to));
    }

    int PathStepCount(MapPos from, MapPos to)
    {
        if (!Map.InMap(from) || !Map.InMap(to)) return int.MaxValue;
        if (from == to) return 0;
        pathSearch ??= new AStar(Map.Grid);
        if (pathSearch.FindPath(MapGrid.Of(from), MapGrid.Of(to), new FreeWalkStepCost(Map.Grid, Map.Grid), 0) != AStarState.Found) return int.MaxValue;
        var path = new List<GridCell>();
        pathSearch.BuildPath(path, false, World.Random);
        return Math.Max(path.Count - 1, 1);
    }

    /// <summary>
    /// <c>Military_GetAttackReachFactor</c> S 00575320, the overland branch: on one landmass the falloff; otherwise (or a falloff
    /// of 0) the sea branch, which needs harbours (none: 0).
    /// </summary>
    float Reach(Building b, Building target)
    {
        var map = Map;
        if (map.InMap(b.Cell) && map.InMap(target.Cell) && map.ContinentAt(b.Cell) == map.ContinentAt(target.Cell))
        {
            float f = Falloff(HexGrid.Distance(b.Cell, target.Cell));
            if (f != 0f) return f;
        }
        return 0f;
    }

    /// <summary>
    /// <c>Military_IsTargetReachable</c> S 00575cb0: the cached walk from the cell in front of the target to the cell in front of
    /// the building is shorter than twice their hex distance (the sea branch needs harbours).
    /// </summary>
    bool IsTargetReachable(Building target, Building b, bool persistent)
    {
        int d = HexGrid.Distance(target.Cell, b.Cell);
        return CachedPathLength(HexGrid.Step(target.Cell, 1), HexGrid.Step(b.Cell, 1), persistent) < 2 * d;
    }

    /// <summary>
    /// <c>Military::CanProvideAttackers</c> S 0055fc60: not a depot, finished, every soldier of the building's kind.
    /// </summary>
    bool CanProvideAttackers(Building b) => !b.Definition.Depot && b.Finished && AllSoldiersOfKind(b, b.SoldierKind);

    /// <summary>
    /// <c>NMilitary::Attack::GetAvailableAttackers(target, building, persistent)</c> S 00575dc0:
    /// <c>trunc(available × reach)</c>, 0 when the building cannot provide, is bound to another fight, or (not being the target)
    /// cannot reach the target.
    /// </summary>
    float AvailableAttackers(Building target, Building b, bool persistent)
    {
        if (!CanProvideAttackers(b) || b.Fight.IsValid && b != target) return 0;
        float reach = Reach(b, target);
        if (reach <= 0f) return 0;
        float n = GarrisonOf(b).Count(IsAvailableInBuilding);
        int result = (int)(n * reach);
        if (result > 0 && (b == target || IsTargetReachable(target, b, persistent))) return result;
        return 0;
    }

    /// <summary>
    /// <c>NVillage::Military::GetAttackTargetState</c> S 0055fd90: 1 under construction, 5 owner in peace time, 4 already a
    /// target, 3 unoccupied (not a headquarters, with a soldier limit), 2 its own zone B is not near, else 0.
    /// </summary>
    public int AttackTargetState(Building b)
    {
        if (!b.Finished) return 1;
        if (IsPeaceTime(b.Owner)) return 5;
        if (b.Fight.IsValid) return 4;
        if (!VillageSystem.IsHeadquartersType(b.Definition) && b.Definition.Military.SoldierLimit != 0 && !b.TerritoryActive) return 3;
        if (ProximityZoneB(b) != 2) return 2;
        return 0;
    }

    /// <summary>
    /// <c>NMilitary::Attack::StartAttack(attacker, target, fraction)</c> S 00576500: the fight made and bound, the owner's defence
    /// fraction copied into the target, the attackers dispatched (<c>trunc(available × fraction + 0.5)</c> per territory building
    /// of the attacker in list order, overland: there is no sea), <c>!You are under attack!</c> to the defender.
    /// </summary>
    public Fight StartAttack(int attacker, Building target, float fraction)
    {
        var f = CreateFight(attacker);
        LinkFightToTarget(target, f);
        target.Military.DefenceFraction = PlayerTable.IsSlot(target.Owner) ? Players[target.Owner].Military.DefenseFactor : 0.5f;
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b.Owner != attacker) continue;
            int n = (int)(AvailableAttackers(target, b, true) * (double)fraction + 0.5);
            if (n > 0) SendSoldiers(f, b, n);
        }
        Village.PostMilitaryMessage(target.Owner, "!You are under attack!", target);
        return f;
    }

    /// <summary>
    /// <c>Attack::DispatchDefenders</c> S 00576400: the target's own garrison completely, every other territory building of the
    /// defender <c>trunc(available × fraction + 0.5)</c>, overland.
    /// </summary>
    void DispatchDefenders(Fight f, float fraction)
    {
        if (BuildingById(f.Target) is not { } target) return;
        int defender = target.Owner;
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b == target) SendSoldiers(f, b, int.MaxValue);
            else if (b.Owner == defender)
            {
                int n = (int)(AvailableAttackers(target, b, true) * (double)fraction + 0.5);
                if (n > 0) SendSoldiers(f, b, n);
            }
        }
    }

    /// <summary>
    /// <c>AttackConnector::SendSoldiersFromBuilding</c> S 00575490: a depot turns its whole stock into soldiers
    /// (<see cref="SpawnAllStockedSoldiers"/>) and sends every sword, then every bow soldier, leaving its kind at 1; another
    /// building sends up to <paramref name="count"/> (<see cref="AssignBestSoldiers"/>).
    /// </summary>
    void SendSoldiers(Fight f, Building b, int count)
    {
        if (b.Definition.Depot)
        {
            SpawnAllStockedSoldiers(b);
            b.SoldierKind = 0;
            AssignBestSoldiers(f, b, int.MaxValue);
            b.SoldierKind = 1;
            AssignBestSoldiers(f, b, int.MaxValue);
            return;
        }
        AssignBestSoldiers(f, b, count);
    }

    /// <summary>
    /// <c>AttackConnector::AssignBestSoldiers</c> S 005751e0: the levels of the building's kind from the highest down; at each the
    /// available soldier with the most life points (strictly more; 0 is never taken) is bound to the fight, until none is left at
    /// that level or the count is reached.
    /// </summary>
    void AssignBestSoldiers(Fight f, Building b, int count)
    {
        if (TribeOf(b.Owner) is not { } tribe) return;
        int assigned = 0;
        foreach (int level in SoldierTable.LevelRange(Config, tribe, b.SoldierKind, false))
        {
            while (assigned < count)
            {
                Soldier? best = null;
                int bestValue = 0;
                foreach (var s in GarrisonOf(b))
                    if (IsAvailableInBuilding(s) && LevelOf(s) == level && bestValue < s.HitPoints)
                    {
                        bestValue = s.HitPoints;
                        best = s;
                    }
                if (best is null) break;
                LinkToFight(best, f);
                assigned++;
            }
            if (assigned >= count) return;
        }
    }

    /// <summary>
    /// <c>Military_SpawnAllStockedSoldiers</c> S 005750e0: per round up to two soldiers of kind 0 and one of kind 1 (each kind from
    /// its highest level down) are made from the stock at the door, garrison members in state 0xc with their remembered life
    /// points (<c>StockSoldierCursor::SpawnNext</c>), until both kinds are exhausted.
    /// </summary>
    void SpawnAllStockedSoldiers(Building b)
    {
        if (TribeOf(b.Owner) is not { } tribe) return;
        var kinds = new[] { new Queue<int>(SoldierTable.LevelRange(Config, tribe, 0, false)), new Queue<int>(SoldierTable.LevelRange(Config, tribe, 1, false)) };
        bool[] done = new bool[2];
        bool SpawnNext(int kind)
        {
            var q = kinds[kind];
            while (q.Count > 0)
            {
                var good = SoldierTable.GetSoldier(Config, tribe, kind, q.Peek())?.Entry;
                if (good is not null && b.OutputStock.HasGood(good))
                {
                    if (Village.SpawnStockedSoldier(b, good) is Soldier s)
                    {
                        LinkSoldier(b, s);
                        s.State = States.InBuilding;
                    }
                    return true;
                }
                q.Dequeue();
            }
            return false;
        }
        while (!done[0] || !done[1])
        {
            if (!done[0] && !SpawnNext(0)) done[0] = true;
            if (!done[0] && !SpawnNext(0)) done[0] = true;
            if (!done[1] && !SpawnNext(1)) done[1] = true;
        }
    }

    // ── the menu's queries (pure: the transient cache) ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Attack::GetAttackAvailability</c> S 005759f0, simplified to the parts that exist: the target state, then 6 when no own
    /// building can send a soldier; 0 otherwise. The original's other codes come with the navy.
    /// </summary>
    public int Availability(int player, EntityId target)
    {
        if (BuildingById(target) is not { } b) return -1;
        int state = AttackTargetState(b);
        if (state != 0) return state;
        foreach (var own in Village.TerritoryBuildings)
            if (own.Owner == player && AvailableAttackers(b, own, false) > 0) return 0;
        return 6;
    }

    /// <summary>
    /// <c>Military_GetMinAttackerFraction</c> S 00575f00: the minimum of <c>1 / (2n)</c> over the player's territory buildings
    /// with <c>n &gt; 0</c> available soldiers, from 1.0.
    /// </summary>
    public float MinAttackerFraction(int player, EntityId target)
    {
        float min = 1f;
        if (BuildingById(target) is not { } b) return min;
        foreach (var own in Village.TerritoryBuildings)
        {
            if (own.Owner != player) continue;
            float n = AvailableAttackers(b, own, false);
            if (n > 0f && 1f / (2f * n) < min) min = 1f / (2f * n);
        }
        return min;
    }

    /// <summary>
    /// <c>Military_CountAttackersByKind</c> S 00575fd0.
    /// </summary>
    public int CountAttackers(int player, EntityId target, int kind)
    {
        if (BuildingById(target) is not { } b) return 0;
        int n = 0;
        foreach (var own in Village.TerritoryBuildings)
            if (own.Owner == player && own.SoldierKind == kind) n += (int)AvailableAttackers(b, own, false);
        return n;
    }

    // ── capture (military.md §3.8) ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Fight::CanSoldierEnterTargetBuilding</c> S 00571440 with <c>CanSoldierOccupyTarget</c> S 005707d0 and
    /// <c>HasFreeSlotForSoldier</c> S 00576900: the target is the attacker's or the defenders have no engageable soldier; the
    /// soldier is of the required kind (the target's kind when it is the attacker's, else the majority kind of the attackers,
    /// sword on a tie); fewer better attackers of its kind than the capacity left.
    /// </summary>
    bool CanSoldierEnterTargetBuilding(Fight f, Soldier s)
    {
        if (BuildingById(f.Target) is not { } target) return false;
        bool owned = target.Owner == f.AttackerPlayer;
        if (!owned && SideHasEngageable(f, 1)) return false;
        int required = owned ? target.SoldierKind : (Math.Max(0, f.Sides[0].CountByKind[0]) < f.Sides[0].CountByKind[1] ? 1 : 0);
        if (s.SoldierKind != required) return false;
        int better = 0;
        foreach (var a in SideSoldiers(f, 0))
            if (a.SoldierKind == s.SoldierKind && a.Building != target.Id && a.HitPoints > s.HitPoints) better++;
        int inside = GarrisonOf(target).Count(g => g.Player == s.Player);
        return better < Capacity(target) - inside;
    }

    /// <summary>
    /// <c>Military_SoldierCaptureTargetBuilding</c> S 00571af0: the target of an enemy is destroyed when it is a headquarters
    /// (<c>!Castle was destroyed!</c> to every other player with the owner's name, removed with spilling), else it changes owner
    /// (<see cref="VillageSystem.TransferBuildingOwnership"/> with the messages) and takes the capturer's kind; then the
    /// soldier is taken into the new building when it has room (<c>TryAssignSoldierToBuilding</c> S 00574c50).
    /// </summary>
    void CaptureTargetBuilding(Soldier s)
    {
        if (s.FightState.Fight is not { } f || BuildingById(f.Target) is not { } target) return;
        if (PlayerTable.IsSlot(target.Owner) && PlayerTable.IsSlot(s.Player) && Players[s.Player].IsEnemyOf(Players[target.Owner]))
        {
            if (VillageSystem.IsHeadquartersType(target.Definition))
            {
                string name = Players[target.Owner].Name;
                for (int p = 0; p < PlayerTable.SlotCount; p++)
                    if (p != target.Owner && Players.IsActive(p))
                        World.Emit(new MessagePosted(p, "!Castle was destroyed!", 1, target.Cell) { Args = new[] { name } });
                Village.RemoveBuilding(target, true);
                return;
            }
            var captured = Village.TransferBuildingOwnership(target, s.Player, true);
            if (captured is null) return;
            captured.SoldierKind = s.SoldierKind;
            target = captured;
        }
        if (target.Owner == s.Player) TryAssignSoldierToBuilding(target, s);
    }

    /// <summary>
    /// <c>Military_TryAssignSoldierToBuilding</c> S 00574c50: while <c>wanted − garrison − orders − 1 &lt; 0</c> an open order is
    /// cancelled; with none left and still negative the soldier is not taken; else it leaves its old home and joins the garrison.
    /// </summary>
    void TryAssignSoldierToBuilding(Building b, Soldier s)
    {
        while (WantedGarrison(b) - b.Military.Garrison.Count - b.Orders.Count - 1 < 0)
        {
            if (b.Orders.Count == 0) return;
            Village.RemoveOrder(b.Orders[0]);
        }
        if (BuildingById(s.Building) is { } old) UnlinkSoldierQuietly(old, s);
        s.Ship = EntityId.None;
        LinkSoldier(b, s);
    }

    // the home link alone (the capture moves the soldier, it does not leave)
    void UnlinkSoldierQuietly(Building b, Soldier s)
    {
        b.Military.Garrison.Remove(s.Id);
        s.Building = EntityId.None;
        GarrisonChangedOf(b);
    }

    /// <summary>
    /// The village removes a building (<c>Military::dtor</c>): the fight's target released (<see cref="ReleaseTargetBuilding"/>),
    /// the exchange slots cleared, the garrison released (<c>Soldiers::ReleaseAll</c>), the attacker and defender links ended;
    /// the projectiles flying at it and the catapult's own lose it (<see cref="UnlinkBuildingProjectiles"/>). Returns the soldiers
    /// that attacked it, for a transfer.
    /// </summary>
    internal List<EntityId> BuildingRemoved(Building b)
    {
        if (FightOf(b) is { } f) ReleaseTargetBuilding(f);
        for (int slot = 0; slot < 3; slot++) ClearSlot(b, slot);
        foreach (var id in b.Military.Garrison.ToArray())
            if (SoldierById(id) is { } s) UnlinkSoldier(b, s);
        b.Military.Garrison.Clear();
        var attackers = b.Military.Attackers.ToList();
        foreach (var id in attackers)
            if (SoldierById(id) is { } a && a.FightState.AttackedBuilding == b.Id) a.FightState.AttackedBuilding = EntityId.None;
        foreach (var id in b.Military.Defenders)
            if (SoldierById(id) is { } d && d.FightState.DefendedBuilding == b.Id) d.FightState.DefendedBuilding = EntityId.None;
        b.Military.Attackers.Clear();
        b.Military.Defenders.Clear();
        b.Fight = EntityId.None;
        UnlinkBuildingProjectiles(b);
        return attackers;
    }

    /// <summary>
    /// The transfer's re-binding (<c>TransferBuildingOwnership</c> S 0055a210 step 7): the remembered attackers into the new
    /// building's attacker list, the remembered fight re-attached (<c>LinkFightToTargetBuilding</c>; the defender stays).
    /// </summary>
    internal void Rebind(Building b, List<EntityId> attackers, EntityId fight)
    {
        foreach (var id in attackers)
            if (SoldierById(id) is { } a)
            {
                b.Military.Attackers.Add(id);
                a.FightState.AttackedBuilding = b.Id;
            }
        foreach (var f in fights)
            if (f.Id == fight)
            {
                LinkFightToTarget(b, f);
                break;
            }
    }
}
