using Sadk.Engine;
using System.Runtime.CompilerServices;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using States = Core.Game.Military.MilitarySystem.States;

namespace Core.Game.Military;

/// <summary>
/// <c>NMilitary::Attack</c> (military.md §3.5, navy-and-military.md §2, §3, §5), owned by <see cref="MilitarySystem"/>: the start
/// (<c>StartAttack</c> S 00576500), the dispatch of attackers and defenders (S 00576320, S 00576400) overland or by sea
/// (<c>ShouldAttackBySea</c> S 00576250, <c>SendSoldiersBySea</c> S 00575510), the soldiers one building can send
/// (<c>GetAvailableAttackers</c> S 00575dc0) with the reach (S 00575320) and the reachability through the path caches
/// (S 00575b70, S 00575cb0), the harbour tests (S 00574f70, S 00575850), the soldier choice (<c>AssignBestSoldiers</c>
/// S 005751e0), the target state and the menu's queries (S 005759f0).
/// </summary>
public sealed class AttackDispatch : MilitaryPart
{
    internal AttackDispatch(MilitarySystem military) : base(military) { }

    // the sibling parts it uses
    FightController FightController => Military.FightController;

    Garrisons Garrisons => Military.Garrisons;

    /// <summary>
    /// The persistent path cache (<c>DAT_0088a4d0</c>: saved and in the checksum, S 00575b70).
    /// </summary>
    internal PathLengthCache PersistentCache { get; } = new();

    /// <summary>
    /// The transient path cache of the menu's queries (S 00575b70).
    /// </summary>
    internal PathLengthCache TransientCache { get; } = new();
    AStar? pathSearch;

    /// <summary>
    /// <c>g_bSeaAttackDispatch</c> (S 0088a4cc): set while <see cref="StartAttack"/> dispatches the attackers; the harbour tests then
    /// count a ship whose mission is active as ready.
    /// </summary>
    bool seaAttackDispatch;

    /// <summary>
    /// The falloff of the reach (S 00574fe0): full up to 12 cells, 0 from 24.
    /// </summary>
    public const int FalloffFull = 12, FalloffEnd = 24, FalloffBase = 36;

    /// <summary>
    /// The sea branch of <see cref="IsTargetReachable"/>: the own harbour lies closer than 24 to the building
    /// (<c>CMP EAX,0x18; JL</c> at S 00575dab).
    /// </summary>
    public const int SeaReach = 24;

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
        return (persistent ? PersistentCache : TransientCache).Get(World.Tick, key, () => PathStepCount(from, to));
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
    /// <c>Military_GetAttackReachFactor</c> S 00575320: on one landmass the falloff of the distance; on two (or with a falloff of 0)
    /// the sea branch: the target's owner is an enemy, a landing harbour lies within the target's range
    /// (<see cref="IsHarbourWithinBuildingRange"/>) and the building's player has a harbour connected to it
    /// (<see cref="IMilitaryNavy.FindOwnHarbourConnectedToTargetHarbour"/>): the falloff of the distance from the building to that
    /// harbour; else 0.
    /// </summary>
    float Reach(Building b, Building target)
    {
        var map = Map;
        if (map.InMap(b.Cell) && map.InMap(target.Cell) && map.ContinentAt(b.Cell) == map.ContinentAt(target.Cell))
        {
            float f = Falloff(HexGrid.Distance(b.Cell, target.Cell));
            if (f != 0f) return f;
        }
        return SeaHarbour(b, target) is { X: >= 0 } h ? Falloff(HexGrid.Distance(b.Cell, h)) : 0f;
    }

    // the sea branch of the reach and the reachability: an enemy target, a landing harbour in its range, an own harbour connected
    MapPos SeaHarbour(Building b, Building target)
    {
        if (Navy is not { } navy || !IsEnemy(b.Owner, target.Owner) || !IsHarbourWithinBuildingRange(target, b.Owner, null)) return MapPos.None;
        return navy.FindOwnHarbourConnectedToTargetHarbour(b.Cell, target.Cell, b.Owner, target.Owner, seaAttackDispatch);
    }

    bool IsEnemy(int a, int b) => PlayerTable.IsSlot(a) && PlayerTable.IsSlot(b) && Players[a].IsEnemyOf(Players[b]);

    /// <summary>
    /// <c>Military_IsTargetReachable(target, building, persistent, allowSea)</c> S 00575cb0: the cached walk from the cell in front of
    /// the target to the cell in front of the building is shorter than twice their hex distance; else, with
    /// <paramref name="allowSea"/>, the sea branch of the reach finds an own harbour closer than 24 to the building.
    /// </summary>
    bool IsTargetReachable(Building target, Building b, bool persistent, bool allowSea)
    {
        int d = HexGrid.Distance(target.Cell, b.Cell);
        if (CachedPathLength(HexGrid.Step(target.Cell, 1), HexGrid.Step(b.Cell, 1), persistent) < 2 * d) return true;
        return allowSea && SeaHarbour(b, target) is { X: >= 0 } h && HexGrid.Distance(h, b.Cell) < SeaReach;
    }

    /// <summary>
    /// <c>Military_IsHarborWithinBuildingRange(target, player, reason)</c> S 00574f70: the landing harbour of the player at the
    /// target (<see cref="IMilitaryNavy.FindNearestWithPlayerShipRoute"/>, which also writes the reason) lies closer to it than its
    /// territory range + 1; on failure the reason becomes 4 unless it is 3.
    /// </summary>
    bool IsHarbourWithinBuildingRange(Building target, int player, StrongBox<int>? reason)
    {
        int status = reason?.Value ?? 0;
        var h = Navy?.FindNearestWithPlayerShipRoute(target.Cell, player, target.Owner, seaAttackDispatch, ref status) ?? MapPos.None;
        if (reason is not null) reason.Value = status;
        if (h.X >= 0 && HexGrid.Distance(h, target.Cell) < target.TerritoryRange + 1) return true;
        if (reason is not null && reason.Value != 3) reason.Value = 4;
        return false;
    }

    /// <summary>
    /// <c>Military_IsEnemyTerritoryInRange(target, player)</c> S 00575850: the player owns a cell of the ring at the target's
    /// territory range + 1 (from one step in direction 4 by that distance, then that many steps in each direction 0..5, tested after
    /// every step), or its landing harbour at the target lies closer than that.
    /// </summary>
    bool IsEnemyTerritoryInRange(Building target, int player)
    {
        var map = Map;
        int r = target.TerritoryRange + 1;
        var c = target.Cell;
        for (int i = 0; i < r; i++) c = HexGrid.Step(c, 4);
        for (int dir = 0; dir < 6; dir++)
            for (int step = 0; step < r; step++)
            {
                c = HexGrid.Step(c, dir);
                if (map.InMap(c) && map.TerritoryAt(c) == player) return true;
            }
        int status = 0;
        var h = Navy?.FindNearestWithPlayerShipRoute(target.Cell, player, target.Owner, seaAttackDispatch, ref status) ?? MapPos.None;
        return h.X >= 0 && HexGrid.Distance(h, target.Cell) < target.TerritoryRange + 1;
    }

    /// <summary>
    /// <c>Military_ShouldAttackBySea(building, target)</c> S 00576250: overland when the cached walk between the cells in front of
    /// both is shorter than twice their hex distance and the reach is not above the overland falloff; by sea otherwise.
    /// </summary>
    bool ShouldAttackBySea(Building b, Building target)
    {
        int d = HexGrid.Distance(b.Cell, target.Cell);
        if (CachedPathLength(HexGrid.Step(target.Cell, 1), HexGrid.Step(b.Cell, 1), true) < 2 * d
            && Reach(b, target) <= Falloff(d)) return false;
        return true;
    }

    /// <summary>
    /// <c>Military::CanProvideAttackers</c> S 0055fc60: not a depot, finished, every soldier of the building's kind.
    /// </summary>
    bool CanProvideAttackers(Building b) => !b.Definition.Depot && b.Finished && Garrisons.AllSoldiersOfKind(b, b.SoldierKind);

    /// <summary>
    /// <c>NMilitary::Attack::GetAvailableAttackers(target, building, persistent)</c> S 00575dc0 [known]:
    /// <c>trunc((float)n × reach)</c> at 24-bit precision (<c>__ftol2_sse</c>), n the soldiers <c>IsAvailableInBuilding</c>
    /// S 00659370 counted as a float; 0 when the building cannot provide (S 0055fc60), is bound to a fight (military+0x84 ≥ 0)
    /// and is not the target, the reach (S 00575320) is not above 0, the result is not above 0, or (not being the target) it
    /// cannot reach the target (<c>Military_IsTargetReachable(..., allowSea = 1)</c>).
    /// </summary>
    internal float AvailableAttackers(Building target, Building b, bool persistent)
    {
        if (!CanProvideAttackers(b) || b.Fight.IsValid && b != target) return 0;
        float reach = Reach(b, target);
        if (reach <= 0f) return 0;
        float n = Garrisons.GarrisonOf(b).Count(Garrisons.IsAvailableInBuilding);
        int result = (int)(n * reach);
        if (result > 0 && (b == target || IsTargetReachable(target, b, persistent, true))) return result;
        return 0;
    }

    /// <summary>
    /// The soldiers a building sends for a fraction (<c>DispatchAttackers</c> S 005763a2, <c>DispatchDefenders</c> S 005764b1,
    /// <c>Military_CountAttackersByKind</c> S 00576060) [known: S 00576060..0057607c]: <c>FILD available; FMUL float fraction;
    /// FADD double 0.5</c> (S 007d4a90)
    /// and <c>__ftol2_sse</c> S 006f2af0 (truncation). The x87 runs at 24-bit precision (<see cref="Logic.X87Single"/>), so the product
    /// and the sum are each rounded to a float: <c>(int)(float)((float)(available · fraction) + 0.5f)</c>. Computing in double
    /// differs, e.g. 6 soldiers at the fraction 0x3f6aaaaa (just below 11/12): the product rounds to 5.5, the original sends 6
    /// where the exact 5.4999998 + 0.5 would give 5.
    /// </summary>
    public static int ScaledAttackerCount(float available, float fraction)
    {
        float product = available * fraction;
        float sum = product + 0.5f;
        return (int)sum;
    }

    /// <summary>
    /// <c>NVillage::Military::GetAttackTargetState</c> S 0055fd90: 1 under construction, 5 owner in peace time, 4 already a
    /// target, 3 unoccupied (not a headquarters, with a soldier limit), 2 its own zone B is not near, else 0.
    /// </summary>
    public int AttackTargetState(Building b)
    {
        if (!b.Finished) return AttackTargetStates.UnderConstruction;
        if (IsPeaceTime(b.Owner)) return AttackTargetStates.PeaceTime;
        if (b.Fight.IsValid) return AttackTargetStates.AlreadyTarget;
        if (!VillageSystem.IsHeadquartersType(b.Definition) && b.Definition.Military.SoldierLimit != 0 && !b.TerritoryActive)
            return AttackTargetStates.Unoccupied;
        if (Garrisons.ProximityZoneB(b) != 2) return AttackTargetStates.NotNearEnemy;
        return AttackTargetStates.Attackable;
    }

    /// <summary>
    /// The results of <see cref="AttackTargetState"/> (S 0055fd90, military.md; the original names none).
    /// </summary>
    public static class AttackTargetStates
    {
        public const int Attackable = 0, UnderConstruction = 1, NotNearEnemy = 2, Unoccupied = 3, AlreadyTarget = 4, PeaceTime = 5;
    }

    /// <summary>
    /// <c>NMilitary::Attack::StartAttack(attacker, target, fraction)</c> S 00576500: the fight made and bound, the owner's defence
    /// fraction copied into the target, the attackers dispatched with <c>g_bSeaAttackDispatch</c> set (<c>DispatchAttackers</c>
    /// S 00576320: <see cref="ScaledAttackerCount"/> of the available soldiers and the fraction per territory building of the attacker in list order, by sea when
    /// <see cref="ShouldAttackBySea"/>, else overland), <c>!You are under attack!</c> to the defender.
    /// </summary>
    public Fight StartAttack(int attacker, Building target, float fraction)
    {
        var f = FightController.CreateFight(attacker);
        FightController.LinkFightToTarget(target, f);
        SetDefenceFraction(target, PlayerTable.IsSlot(target.Owner) ? Players[target.Owner].Military.DefenseFactor : 0.5f);
        seaAttackDispatch = true;
        try
        {
            DispatchAttackers(attacker, target, fraction, (b, n) => SendSoldiers(f, b, n), (b, n) => SendSoldiersBySea(f, b, target, n));
        }
        finally
        {
            seaAttackDispatch = false;
        }
        Village.PostMilitaryMessage(target.Owner, "!You are under attack!", target);
        return f;
    }

    /// <summary>
    /// The fraction of the defenders a target's owner sends when its fight starts (<see cref="FightController.UpdateFight"/>):
    /// a defending computer player's attack watch sets its defence score when the target is bound
    /// (<see cref="Core.Game.AI.Military.AiMilitarySystem.AddAttackWatch"/>), which <see cref="StartAttack"/> then overwrites with
    /// the owner's defence factor.
    /// </summary>
    public void SetDefenceFraction(Building target, float fraction) => target.Military.DefenceFraction = fraction;

    /// <summary>
    /// <c>NMilitary::Attack::DispatchAttackers(connector, fraction)</c> S 00576320 [known: disassembly S 00576320..005763f9]: over the
    /// village's territory buildings in list order, each of the attacker's gets <see cref="ScaledAttackerCount"/> of its
    /// <c>GetAvailableAttackers(target, building, persistent = 1)</c> S 00575dc0 and the fraction; a count above 0 goes to the
    /// connector's slot 1 (<paramref name="bySea"/>) when <see cref="ShouldAttackBySea"/>, else to slot 0
    /// (<paramref name="overland"/>). The connector is the real <c>AttackConnector</c> of <see cref="StartAttack"/> or the computer
    /// player's <c>NAI::StrengthCounter</c> (vftable S 007ea5dc, both slots <c>CountBuilding</c> S 0059ec60) of its strength
    /// estimate <c>AiAttack_EstimateStrengthRatio</c> S 0059f290; the sea test runs for both (it fills the persistent path cache).
    /// </summary>
    [ModApi]
    public void DispatchAttackers(int attacker, Building target, float fraction, Action<Building, int> overland, Action<Building, int> bySea)
    {
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b.Owner != attacker) continue;
            int n = ScaledAttackerCount(AvailableAttackers(target, b, true), fraction);
            if (n <= 0) continue;
            if (ShouldAttackBySea(b, target)) bySea(b, n);
            else overland(b, n);
        }
    }

    /// <summary>
    /// <c>AttackConnector::SendSoldiersBySea(building, count)</c> S 00575510: the navy picks the ship (and links an idle one to the
    /// route and the fight, <see cref="IMilitaryNavy.PrepareSeaAttackShip"/>); none → nobody is sent; else
    /// <c>SendSoldiersFromBuilding</c> with the ship, every soldier bound to the fight also linked to the ship's mission.
    /// </summary>
    void SendSoldiersBySea(Fight f, Building b, Building target, int count)
    {
        if (Navy is not { } navy) return;
        var ship = navy.PrepareSeaAttackShip(f, b, target);
        if (!ship.IsValid) return;
        SendSoldiers(f, b, count, ship);
    }

    /// <summary>
    /// <c>Attack::DispatchDefenders</c> S 00576400: the target's own garrison completely, every other territory building of the
    /// defender <see cref="ScaledAttackerCount"/> of its available soldiers and the fraction, overland.
    /// </summary>
    [ModApi]
    public void DispatchDefenders(Fight f, float fraction)
    {
        if (BuildingById(f.Target) is not { } target) return;
        DispatchDefenders(target, fraction, (b, n) => SendSoldiers(f, b, n));
    }

    /// <summary>
    /// <c>Attack::DispatchDefenders(connector, fraction)</c> S 00576400 [known: disassembly S 00576483..005764d2]: over the village's
    /// territory buildings in list order, the target itself sends <c>0x7fffffff</c> (its whole garrison), every other building of
    /// the target's owner <see cref="ScaledAttackerCount"/> of its <c>GetAvailableAttackers(target, building, persistent = 1)</c> and
    /// the fraction when above 0, always through the connector's slot 0 (overland). The connector is the fight's
    /// <c>AttackConnector</c> (<see cref="FightController.UpdateFight"/>) or the computer player's strength counter (S 0059f350).
    /// </summary>
    [ModApi]
    public void DispatchDefenders(Building target, float fraction, Action<Building, int> overland)
    {
        int defender = target.Owner;
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b == target) overland(b, int.MaxValue);
            else if (b.Owner == defender)
            {
                int n = ScaledAttackerCount(AvailableAttackers(target, b, true), fraction);
                if (n > 0) overland(b, n);
            }
        }
    }

    /// <summary>
    /// <c>Military_CountDefendersByKind(target, persistent, scale, counts)</c> S 005760a0 [known: disassembly S 005760a0..00576249]:
    /// over the village's territory buildings in list order: the target itself, a depot, adds its stock (<c>Depot+0x28</c>) of every
    /// soldier good of its owner's tribe per kind (levels descending), any other target <c>trunc(GetAvailableAttackers(target,
    /// target, persistent) + 0.5) + 1</c> to the count of its soldier kind (<c>Military+0x68</c>; the scale is not applied); every
    /// other building of the target's owner <see cref="ScaledAttackerCount"/> of its <c>GetAvailableAttackers(target, building,
    /// persistent)</c> and the scale. The computer player's attack and defence scores call it with persistent = 1 and the scale 1.0
    /// (S 0059e810, S 0059ea50). [deviation: crash] S 005760a0: the original indexes the counts by the kind unchecked; kinds 0 and 1 only
    /// here (as
    /// <see cref="CountAttackersByKind(int, EntityId, float, bool)"/>).
    /// </summary>
    public (int Sword, int Bow) CountDefendersByKind(Building target, bool persistent, float scale)
    {
        var counts = new int[2];
        int owner = target.Owner;
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b == target)
            {
                if (!b.Definition.Depot)
                {
                    int kind = b.SoldierKind;
                    int n = ScaledAttackerCount(AvailableAttackers(target, b, persistent), 1f) + 1;
                    if (kind is 0 or 1) counts[kind] += n;
                }
                else if (Garrisons.TribeOf(owner) is { } tribe)
                    for (int kind = 0; kind < 2; kind++)
                        foreach (int level in SoldierTable.LevelRange(Config, tribe, kind, false))
                            if (SoldierTable.GetSoldier(Config, tribe, kind, level)?.Entry is { } good) counts[kind] += b.OutputStock.GetCount(good);
            }
            else if (b.Owner == owner)
            {
                int kind = b.SoldierKind;
                int n = ScaledAttackerCount(AvailableAttackers(target, b, persistent), scale);
                if (kind is 0 or 1) counts[kind] += n;
            }
        }
        return (counts[0], counts[1]);
    }

    /// <summary>
    /// <c>AttackConnector::SendSoldiersFromBuilding</c> S 00575490: a depot turns its whole stock into soldiers
    /// (<see cref="SpawnAllStockedSoldiers"/>) and sends every sword, then every bow soldier, leaving its kind at 1; another
    /// building sends up to <paramref name="count"/> (<see cref="AssignBestSoldiers"/>).
    /// </summary>
    void SendSoldiers(Fight f, Building b, int count) => SendSoldiers(f, b, count, EntityId.None);

    void SendSoldiers(Fight f, Building b, int count, EntityId ship)
    {
        if (b.Definition.Depot)
        {
            SpawnAllStockedSoldiers(b);
            b.SoldierKind = 0;
            AssignBestSoldiers(f, b, int.MaxValue, ship);
            b.SoldierKind = 1;
            AssignBestSoldiers(f, b, int.MaxValue, ship);
            return;
        }
        AssignBestSoldiers(f, b, count, ship);
    }

    /// <summary>
    /// <c>AttackConnector::AssignBestSoldiers</c> S 005751e0: the levels of the building's kind from the highest down; at each the
    /// available soldier with the most life points (strictly more; 0 is never taken) is bound to the fight, until none is left at
    /// that level or the count is reached. With a ship each one is also linked to its mission (<c>NavyLink_LinkMilitarySoldier</c>
    /// S 0053c070, right after <c>LinkToFight</c>).
    /// </summary>
    void AssignBestSoldiers(Fight f, Building b, int count, EntityId ship)
    {
        if (Garrisons.TribeOf(b.Owner) is not { } tribe) return;
        int assigned = 0;
        foreach (int level in SoldierTable.LevelRange(Config, tribe, b.SoldierKind, false))
        {
            while (assigned < count)
            {
                Soldier? best = null;
                int bestValue = 0;
                foreach (var s in Garrisons.GarrisonOf(b))
                    if (Garrisons.IsAvailableInBuilding(s) && Garrisons.LevelOf(s) == level && bestValue < s.HitPoints)
                    {
                        bestValue = s.HitPoints;
                        best = s;
                    }
                if (best is null) break;
                FightController.LinkToFight(best, f);
                if (ship.IsValid) Navy?.LinkMilitarySoldier(best, ship);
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
        if (Garrisons.TribeOf(b.Owner) is not { } tribe) return;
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
                        Garrisons.LinkSoldier(b, s);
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
    /// <c>Attack::GetAttackAvailability</c> S 005759f0: 7 the attacker is in peace time; the target state 1 → 5, 2 → 1, 3 → 6,
    /// 4 → 3, 5 → 7; with enemy territory (or a landing harbour) in range (<see cref="IsEnemyTerritoryInRange"/>) 0 when
    /// <c>Military_CountAttackersByKind</c> (S 00575fd0, scale 1.0, no availability test) counts a soldier of either kind, else 8;
    /// otherwise the harbour test's reason (from 4): a harbour in range 1, reason 1 → 2, 3 → 4, 2 and 4 → 1, any other → 0. −1 for
    /// an unknown target. [known] S 005759f0 (the count branch returns <c>(-(n != 0) &amp; ~7) + 8</c>); the menu calls it with
    /// persistent = false (S 00623f50), and <c>Military_IsAttackAvailable</c> S 00575b50 is this == 0.
    /// </summary>
    public int Availability(int player, EntityId target) => BuildingById(target) is { } b ? Availability(player, b, false) : -1;

    /// <summary>
    /// <see cref="Availability(int, EntityId)"/> with the cache of <c>GetAvailableAttackers</c> chosen (S 005759f0 passes its
    /// <c>persistentCache</c> on to <c>Military_CountAttackersByKind</c> S 00575fd0): the computer player's attack
    /// (<c>Military_IsAttackAvailable(target, player, 1)</c> S 00575b50 from <c>AttackExecution::Update</c> S 005a0dd0) uses the
    /// persistent cache, the menu the transient one.
    /// </summary>
    public int Availability(int player, Building b, bool persistent)
    {
        if (IsPeaceTime(player)) return 7;
        switch (AttackTargetState(b))
        {
            case AttackTargetStates.UnderConstruction: return 5;
            case AttackTargetStates.NotNearEnemy: return 1;
            case AttackTargetStates.Unoccupied: return 6;
            case AttackTargetStates.AlreadyTarget: return 3;
            case AttackTargetStates.PeaceTime: return 7;
        }
        if (IsEnemyTerritoryInRange(b, player))
        {
            var (sword, bow) = CountAttackersByKind(b, player, 1f, persistent);
            return sword + bow != 0 ? 0 : 8;
        }
        var reason = new StrongBox<int>(4);
        if (IsHarbourWithinBuildingRange(b, player, reason)) return 1;
        return reason.Value switch { 1 => 2, 3 => 4, 2 or 4 => 1, _ => 0 };
    }

    /// <summary>
    /// <c>Military_GetMinAttackerFraction</c> S 00575f00 [known]: the minimum of <c>(float)(1 / (2n))</c> over the player's
    /// territory buildings with <c>n = ftol(available + 0.5) &gt; 0</c> available soldiers (n is an int, so n itself), from 1.0;
    /// a value replaces the minimum only when it is below it. The attack slider passes persistent = false (S 0062473f).
    /// </summary>
    public float MinAttackerFraction(int player, EntityId target) => BuildingById(target) is { } b ? MinAttackerFraction(player, b, false) : 1f;

    /// <summary>
    /// <see cref="MinAttackerFraction(int, EntityId)"/> with the cache chosen: the computer player's secondary attack passes
    /// persistent = 1 (S 005a0910, S 005a15ad).
    /// </summary>
    public float MinAttackerFraction(int player, Building b, bool persistent)
    {
        float min = 1f;
        foreach (var own in Village.TerritoryBuildings.ToArray())
        {
            if (own.Owner != player) continue;
            float n = AvailableAttackers(b, own, persistent);
            if (n > 0f && 1f / (2f * n) < min) min = 1f / (2f * n);
        }
        return min;
    }

    /// <summary>
    /// <c>Military_CountAttackersByKind(target, player, persistent = false, scale, counts, checkAvailability)</c> S 00575fd0: with
    /// <paramref name="checkAvailability"/> nothing (0, 0) unless <see cref="Availability(int, EntityId)"/> is 0; else, over the village's
    /// territory buildings in list order, each of the player's adds <see cref="ScaledAttackerCount"/> of its
    /// <c>GetAvailableAttackers</c> and the scale to the count of its soldier kind (<c>Military+0x68</c>; S 0057605c..0057607c,
    /// the same x87 sequence as <c>DispatchAttackers</c>, so the attack slider shows what the attack sends) [known] S 00575fd0: per
    /// building <c>FILD</c> the count of <c>GetAvailableAttackers</c> S 00575dc0, <c>FMUL float</c> scale, <c>FADD double</c> 0.5
    /// (S 007d4a90), <c>_ftol2</c> S 006f2af0, added to <c>outCounts[building→military→soldierKind]</c>. With
    /// <c>checkAvailability</c>, a non-zero <c>GetAttackAvailability</c> S 005759f0 returns at once with the counts untouched,
    /// and the caller <c>AttackSlider::UpdateLabels</c> S 006247a0 has zeroed them, so (0, 0) is what it shows. The original
    /// does not clear the counts itself and indexes them by the kind unchecked (S 0057607c <c>ADD [EBP + ESI*4]</c>,
    /// ESI = military+0x68); [deviation: crash] S 00575fd0: the remake counts kinds 0 and 1 only, which never differs for the
    /// soldier kinds the military table defines (<see cref="SoldierTable.Kinds"/>).
    /// <para>The menu passes persistent = 0 (S 00623f37, S 00623f50, S 0062473f); the computer player's overload below forwards
    /// persistent = 1 to <c>GetAvailableAttackers</c> (S 00575fd0 passes [ESP+0x20] through) and to the availability.</para>
    /// </summary>
    public (int Sword, int Bow) CountAttackersByKind(int player, EntityId target, float scale, bool checkAvailability) =>
        BuildingById(target) is { } b ? CountAttackersByKind(player, b, scale, checkAvailability, false) : (0, 0);

    /// <summary>
    /// <see cref="CountAttackersByKind(int, EntityId, float, bool)"/> with the cache chosen (S 00575fd0 passes its persistent flag to
    /// <c>GetAvailableAttackers</c> and to <see cref="Availability(int, Building, bool)"/>): the computer player's attackers score
    /// passes persistent = 1 (<c>AiAttack_ScoreAttackersVsFightHistory</c> S 0059e930).
    /// </summary>
    public (int Sword, int Bow) CountAttackersByKind(int player, Building b, float scale, bool checkAvailability, bool persistent)
    {
        if (checkAvailability && Availability(player, b, persistent) != 0) return (0, 0);
        return CountAttackersByKind(b, player, scale, persistent);
    }

    (int Sword, int Bow) CountAttackersByKind(Building target, int player, float scale, bool persistent)
    {
        var counts = new int[2];
        foreach (var own in Village.TerritoryBuildings.ToArray())
            if (own.Owner == player)
            {
                int kind = own.SoldierKind;
                int n = ScaledAttackerCount(AvailableAttackers(target, own, persistent), scale);
                if (kind is 0 or 1) counts[kind] += n;
            }
        return (counts[0], counts[1]);
    }
}
