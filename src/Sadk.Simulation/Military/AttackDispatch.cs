using Sadk.Engine;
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
    /// The fight whose soldiers are being dispatched (<see cref="SeaLinkContext.Dispatching"/>): the attack's while
    /// <see cref="StartAttack"/> dispatches its attackers, the fight's while its defenders are dispatched.
    /// </summary>
    Fight? dispatching;

    /// <summary>
    /// <c>g_bSeaAttackDispatch</c> (S 0088a4cc): set while <see cref="StartAttack"/> dispatches the attackers; the harbour tests then
    /// count a ship whose mission is active as ready (<see cref="SeaLinkContext.MissionShipsReady"/>).
    /// </summary>
    bool missionShipsReady;

    /// <summary>
    /// The context the sea link (<see cref="MilitarySystem.SeaLink"/>) is asked in now, for a count with the path cache
    /// <paramref name="persistent"/>: the fight being dispatched, if any, and whether a ship on an active mission counts as ready.
    /// </summary>
    [ModApi]
    public SeaLinkContext SeaContext(bool persistent) => new(Military, Military.NavySystem, dispatching, persistent, missionShipsReady);

    /// <summary>
    /// The falloff of the reach (S 00574fe0): full up to 12 cells, 0 from 24.
    /// </summary>
    public const int FalloffFull = 12, FalloffEnd = 24, FalloffBase = 36;

    /// <summary>
    /// The sea branch of <see cref="IsTargetReachable"/> (<see cref="ISeaLink.IsReachableBySea"/>): the own harbour lies closer
    /// than 24 to the building (<c>CMP EAX,0x18; JL</c> at S 00575dab).
    /// </summary>
    public const int SeaReach = 24;

    /// <summary>
    /// <c>falloff(a, b)</c> S 00574fe0: <c>d &gt;= 24</c> → 0, else <c>min(36 − d, 24) / 24</c> (f32); core.game's
    /// <c>military.attackReach</c> (<see cref="OriginalAttackReach"/>), which the counts ask (<see cref="MilitarySystem.AttackReach"/>).
    /// </summary>
    public static float Falloff(int distance) => distance >= FalloffEnd ? 0f : Math.Min(FalloffBase - distance, FalloffEnd) / (float)FalloffEnd;

    /// <summary>
    /// <c>MilitaryAttack_GetCachedPathLength(from, to, persistent)</c> S 00575b70: the steps of a free walk between the cells, from
    /// the persistent cache (saved and in the checksum) or the transient one; a walk not cached at this tick is searched, which draws
    /// from the world's random numbers (<c>AStar.BuildPath</c>) and fills the cache. So the simulation's order of these calls is
    /// part of the match: ask it only where the original does, in its order.
    /// </summary>
    [ModApi]
    public int CachedPathLength(MapPos from, MapPos to, bool persistent)
    {
        int w = Map.Width;
        uint key = unchecked((uint)(from.Y * w - 1 + from.X) * 0x10000u + (uint)(to.Y * w - 1 + to.X));
        return (persistent ? PersistentCache : TransientCache).Get(World.Tick, key, () => PathStepCount(from, to));
    }

    int PathStepCount(MapPos from, MapPos to)
    {
        if (!Map.InMap(from) || !Map.InMap(to)) return int.MaxValue;
        if (from == to) return 0;
        pathSearch ??= new AStar(Map.Grid, Map.SearchNodes);
        if (pathSearch.FindPath(MapGrid.Of(from), MapGrid.Of(to), new FreeWalkStepCost(Map.Grid, Map.Grid), 0) != AStarState.Found) return int.MaxValue;
        var path = new List<GridCell>();
        pathSearch.BuildPath(path, false, World.Random);
        return Math.Max(path.Count - 1, 1);
    }

    /// <summary>
    /// <c>Military_GetAttackReachFactor</c> S 00575320: on one landmass <c>military.attackReach</c> for the distance
    /// (<see cref="OverlandReach"/>) when it is not 0; else (two landmasses, or 0) the sea link's reach
    /// (<see cref="ISeaLink.Reach"/>: an enemy target, a landing in its range and an own harbour connected to it).
    /// </summary>
    [ModApi]
    public float Reach(in SeaLinkContext c, Building b, Building target)
    {
        var map = Map;
        if (map.InMap(b.Cell) && map.InMap(target.Cell) && map.ContinentAt(b.Cell) == map.ContinentAt(target.Cell))
        {
            float f = OverlandReach(b, target);
            if (f != 0f) return f;
        }
        return Military.SeaLink.Reach(c, b, target);
    }

    /// <summary>
    /// The overland reach of the building to the target: <c>military.attackReach</c> (<see cref="MilitarySystem.AttackReach"/>) for
    /// their hex distance (<c>falloff(a, b)</c> S 00574fe0 in S 00575320 and S 00576250).
    /// </summary>
    [ModApi]
    public float OverlandReach(Building b, Building target) =>
        Military.AttackReach.Falloff(new AttackReachQuery(b.Owner, b.Id, target.Id, HexGrid.Distance(b.Cell, target.Cell), false));

    /// <summary>
    /// <c>Military_IsTargetReachable(target, building, persistent, allowSea)</c> S 00575cb0: the cached walk from the cell in front of
    /// the target to the cell in front of the building is shorter than twice their hex distance; else, with
    /// <paramref name="allowSea"/>, the sea link's test (<see cref="ISeaLink.IsReachableBySea"/>).
    /// </summary>
    bool IsTargetReachable(in SeaLinkContext c, Building target, Building b, bool allowSea)
    {
        int d = HexGrid.Distance(target.Cell, b.Cell);
        if (CachedPathLength(HexGrid.Step(target.Cell, 1), HexGrid.Step(b.Cell, 1), c.Persistent) < 2 * d) return true;
        return allowSea && Military.SeaLink.IsReachableBySea(c, target, b);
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
        var c = SeaContext(persistent);
        float reach = Reach(c, b, target);
        if (reach <= 0f) return 0;
        float n = Garrisons.GarrisonOf(b).Count(Garrisons.IsAvailableInBuilding);
        int result = (int)(n * reach);
        if (result > 0 && (b == target || IsTargetReachable(c, target, b, true))) return result;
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
    /// fraction copied into the target, the attackers dispatched with <c>g_bSeaAttackDispatch</c> set and the fight as the one being
    /// dispatched (<see cref="SeaLinkContext"/>; <c>DispatchAttackers</c> S 00576320: <see cref="ScaledAttackerCount"/> of the
    /// available soldiers and the fraction per territory building of the attacker in list order, by sea when
    /// <see cref="ISeaLink.GoesBySea"/>, else overland), <c>!You are under attack!</c> to the defender.
    /// </summary>
    public Fight StartAttack(int attacker, Building target, float fraction)
    {
        var f = FightController.CreateFight(attacker);
        FightController.LinkFightToTarget(target, f);
        SetDefenceFraction(target, PlayerTable.IsSlot(target.Owner) ? Players[target.Owner].Military.DefenseFactor : 0.5f);
        var (wasDispatching, wasReady) = (dispatching, missionShipsReady);
        (dispatching, missionShipsReady) = (f, true);
        try
        {
            DispatchAttackers(attacker, target, fraction, (b, n) => SendSoldiers(f, b, n), (b, n) => SendSoldiersBySea(f, b, target, n));
        }
        finally
        {
            (dispatching, missionShipsReady) = (wasDispatching, wasReady);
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
    /// connector's slot 1 (<paramref name="bySea"/>) when the sea link says so (<see cref="ISeaLink.GoesBySea"/>,
    /// <c>Military_ShouldAttackBySea</c> S 00576250), else to slot 0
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
            if (Military.SeaLink.GoesBySea(SeaContext(true), b, target)) bySea(b, n);
            else overland(b, n);
        }
    }

    /// <summary>
    /// <c>AttackConnector::SendSoldiersBySea(building, count)</c> S 00575510: the sea link picks the ship (and links an idle one to
    /// the route and the fight, <see cref="ISeaLink.PrepareShip"/>, handed the link <see cref="ISeaLink.FindSeaLink"/> finds for the
    /// building); none → nobody is sent; else <c>SendSoldiersFromBuilding</c> with the ship, every soldier bound to the fight also
    /// linked to the ship's mission.
    /// </summary>
    void SendSoldiersBySea(Fight f, Building b, Building target, int count)
    {
        var sea = Military.SeaLink;
        var c = SeaContext(true);
        if (sea.PrepareShip(c, b, target, sea.FindSeaLink(c, b, target)) is not { } ship) return;
        SendSoldiers(f, b, count, ship.Id);
    }

    /// <summary>
    /// <c>Attack::DispatchDefenders</c> S 00576400: the target's own garrison completely, every other territory building of the
    /// defender <see cref="ScaledAttackerCount"/> of its available soldiers and the fraction, overland (or by sea where the sea link
    /// says so, <see cref="ISeaLink.DefendsBySea"/>; never in the original). The fight is the one being dispatched
    /// (<see cref="SeaLinkContext.Dispatching"/>) while a ship on a mission does not count as ready (S 0088a4cc is 0).
    /// </summary>
    [ModApi]
    public void DispatchDefenders(Fight f, float fraction)
    {
        if (BuildingById(f.Target) is not { } target) return;
        var (wasDispatching, wasReady) = (dispatching, missionShipsReady);
        (dispatching, missionShipsReady) = (f, false);
        try
        {
            DispatchDefenders(target, fraction, (b, n) => SendSoldiers(f, b, n), (b, n) => SendSoldiersBySea(f, b, target, n));
        }
        finally
        {
            (dispatching, missionShipsReady) = (wasDispatching, wasReady);
        }
    }

    /// <summary>
    /// <see cref="DispatchDefenders(Building, float, Action{Building, int}, Action{Building, int})"/> with both slots
    /// <paramref name="overland"/>.
    /// </summary>
    [ModApi]
    public void DispatchDefenders(Building target, float fraction, Action<Building, int> overland) =>
        DispatchDefenders(target, fraction, overland, overland);

    /// <summary>
    /// <c>Attack::DispatchDefenders(connector, fraction)</c> S 00576400 [known: disassembly S 00576483..005764d2]: over the village's
    /// territory buildings in list order, the target itself sends <c>0x7fffffff</c> (its whole garrison), every other building of
    /// the target's owner <see cref="ScaledAttackerCount"/> of its <c>GetAvailableAttackers(target, building, persistent = 1)</c> and
    /// the fraction when above 0, through the connector's slot 0 (<paramref name="overland"/>): the original sends every defender
    /// overland. The remake asks the sea link for each building (<see cref="ISeaLink.DefendsBySea"/>, false in the original's) and
    /// sends it through slot 1 (<paramref name="bySea"/>) when it says so. The connector is the fight's <c>AttackConnector</c>
    /// (<see cref="FightController.UpdateFight"/>) or the computer player's strength counter (S 0059f350, both slots
    /// <c>CountBuilding</c>).
    /// </summary>
    [ModApi]
    public void DispatchDefenders(Building target, float fraction, Action<Building, int> overland, Action<Building, int> bySea)
    {
        int defender = target.Owner;
        var sea = Military.SeaLink;
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b == target) overland(b, int.MaxValue);
            else if (b.Owner == defender)
            {
                int n = ScaledAttackerCount(AvailableAttackers(target, b, true), fraction);
                if (n <= 0) continue;
                if (sea.DefendsBySea(SeaContext(true), b, target)) bySea(b, n);
                else overland(b, n);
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
    /// (S 0059e810, S 0059ea50). The base game's two kinds, as the attack menu shows them (<see cref="CountDefendersByKind(Building,
    /// bool, float, Span{int})"/> counts every kind).
    /// </summary>
    public (int Sword, int Bow) CountDefendersByKind(Building target, bool persistent, float scale)
    {
        int kinds = Military.KindCount;
        Span<int> counts = kinds <= StackKinds ? stackalloc int[kinds] : new int[kinds];
        CountDefendersByKind(target, persistent, scale, counts);
        return (counts[SoldierKind.Sword], counts[SoldierKind.Bow]);
    }

    /// <summary>
    /// <see cref="CountDefendersByKind(Building, bool, float)"/> into <paramref name="counts"/>, by the kinds' numbers
    /// (<see cref="MilitarySystem.Kinds"/>), emptied first; returns their sum. [deviation: crash] S 005760a0: the original indexes the
    /// counts by the kind unchecked; a kind beyond <paramref name="counts"/> is not counted here.
    /// </summary>
    [ModApi(Since = "0.4")]
    public int CountDefendersByKind(Building target, bool persistent, float scale, Span<int> counts)
    {
        counts.Clear();
        int owner = target.Owner;
        foreach (var b in Village.TerritoryBuildings.ToArray())
        {
            if (b == target)
            {
                if (!b.Definition.Depot)
                {
                    int kind = b.SoldierKind;
                    int n = ScaledAttackerCount(AvailableAttackers(target, b, persistent), 1f) + 1;
                    if ((uint)kind < (uint)counts.Length) counts[kind] += n;
                }
                else if (Garrisons.TribeOf(owner) is { } tribe)
                    for (int kind = 0; kind < counts.Length && kind < SoldierTable.KindCount(Config); kind++)
                        foreach (int level in SoldierTable.LevelRange(Config, tribe, kind, false))
                            if (SoldierTable.GetSoldier(Config, tribe, kind, level)?.Entry is { } good) counts[kind] += b.OutputStock.GetCount(good);
            }
            else if (b.Owner == owner)
            {
                int kind = b.SoldierKind;
                int n = ScaledAttackerCount(AvailableAttackers(target, b, persistent), scale);
                if ((uint)kind < (uint)counts.Length) counts[kind] += n;
            }
        }
        int sum = 0;
        foreach (int n in counts) sum += n;
        return sum;
    }

    // the per-kind counts of the queries live on the stack up to this many kinds
    const int StackKinds = 32;

    /// <summary>
    /// <c>AttackConnector::SendSoldiersFromBuilding</c> S 00575490: a depot turns its whole stock into soldiers
    /// (<see cref="SpawnAllStockedSoldiers"/>) and sends every sword, then every bow soldier, leaving its kind at 1 (every soldier
    /// of each kind in the order of their numbers, leaving it at the last); another building sends up to <paramref name="count"/>
    /// (<see cref="AssignBestSoldiers"/>).
    /// </summary>
    void SendSoldiers(Fight f, Building b, int count) => SendSoldiers(f, b, count, EntityId.None);

    void SendSoldiers(Fight f, Building b, int count, EntityId ship)
    {
        if (b.Definition.Depot)
        {
            SpawnAllStockedSoldiers(b);
            for (int kind = 0; kind < Military.KindCount; kind++)
            {
                b.SoldierKind = kind;
                AssignBestSoldiers(f, b, int.MaxValue, ship);
            }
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
    /// its highest level down; every kind in the order of their numbers, <see cref="ISoldierKind.DepotSpawnsPerRound"/> of each) are
    /// made from the stock at the door, garrison members in state 0xc with their remembered life points
    /// (<c>StockSoldierCursor::SpawnNext</c>), until every kind is exhausted.
    /// </summary>
    void SpawnAllStockedSoldiers(Building b)
    {
        if (Garrisons.TribeOf(b.Owner) is not { } tribe) return;
        var table = Military.KindTable;
        var kinds = new Queue<int>[table.Length];
        for (int k = 0; k < kinds.Length; k++) kinds[k] = new Queue<int>(SoldierTable.LevelRange(Config, tribe, k, false));
        bool[] done = new bool[table.Length];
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
        // a kind that makes none per round is left out (it would never be exhausted)
        for (int k = 0; k < table.Length; k++) done[k] = table[k].DepotSpawnsPerRound == 0;
        while (Array.IndexOf(done, false) >= 0)
            for (int k = 0; k < table.Length; k++)
                for (int i = 0; i < table[k].DepotSpawnsPerRound; i++)
                    if (!done[k] && !SpawnNext(k)) done[k] = true;
    }

    // ── the menu's queries (pure: the transient cache) ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Attack::GetAttackAvailability</c> S 005759f0: 7 the attacker is in peace time; the target state 1 → 5, 2 → 1, 3 → 6,
    /// 4 → 3, 5 → 7; with enemy territory (or a landing harbour) in range (<see cref="ISeaLink.IsInReach"/>) 0 when
    /// <c>Military_CountAttackersByKind</c> (S 00575fd0, scale 1.0, no availability test) counts a soldier of either kind, else 8;
    /// otherwise a landing in range (<see cref="ISeaLink.FindLanding"/>) 1, else the reason the sea link gives
    /// (<see cref="ISeaLink.LandingFailure"/>) 1 → 2, 3 → 4, 2 and 4 → 1. −1 for an unknown target. The original's reason is the
    /// status of the last harbour S 005b6090 evaluated, 3 or 4 after S 00574f70 (its table's "any other → 0" is not reached); the
    /// remake's is the most telling one of the harbours in range (decision 15), and only this method reads it: every reader in the
    /// simulation (<c>Military_IsAttackAvailable</c>, the availability test of the counts, the computer player) asks whether the
    /// availability is 0. [known] S 005759f0 (the count branch returns <c>(-(n != 0) &amp; ~7) + 8</c>); the menu calls it with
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
        var sea = Military.SeaLink;
        var c = SeaContext(persistent);
        if (sea.IsInReach(c, b, player))
        {
            int kinds = Military.KindCount;
            Span<int> counts = kinds <= StackKinds ? stackalloc int[kinds] : new int[kinds];
            return CountAttackersByKind(b, player, 1f, persistent, counts) != 0 ? 0 : 8;
        }
        if (sea.FindLanding(c, b, player) is not null) return 1;
        // S 005759f0's table; the reason is the sea link's (decision 15: the original's is the last harbour evaluated), and a code
        // outside the table (none of the original's: its reason is 3 or 4 here) gives 1, never 0 [the remake's own]
        return sea.LandingFailure(c, b, player) switch { 1 => 2, 3 => 4, _ => 1 };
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
    /// and the caller <c>AttackSlider::UpdateLabels</c> S 006247a0 has zeroed them, so (0, 0) is what it shows. The base game's
    /// two kinds, as the attack slider shows them (<see cref="CountAttackersByKind(int, Building, float, bool, bool, Span{int})"/>
    /// counts every kind).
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
        int kinds = Military.KindCount;
        Span<int> counts = kinds <= StackKinds ? stackalloc int[kinds] : new int[kinds];
        CountAttackersByKind(player, b, scale, checkAvailability, persistent, counts);
        return (counts[SoldierKind.Sword], counts[SoldierKind.Bow]);
    }

    /// <summary>
    /// <see cref="CountAttackersByKind(int, Building, float, bool, bool)"/> into <paramref name="counts"/>, by the kinds' numbers
    /// (<see cref="MilitarySystem.Kinds"/>), emptied first; returns their sum. The original does not clear the counts itself and
    /// indexes them by the kind unchecked (S 0057607c <c>ADD [EBP + ESI*4]</c>, ESI = military+0x68); [deviation: crash]
    /// S 00575fd0: a kind beyond <paramref name="counts"/> is not counted here.
    /// </summary>
    [ModApi(Since = "0.4")]
    public int CountAttackersByKind(int player, Building b, float scale, bool checkAvailability, bool persistent, Span<int> counts)
    {
        counts.Clear();
        if (checkAvailability && Availability(player, b, persistent) != 0) return 0;
        return CountAttackersByKind(b, player, scale, persistent, counts);
    }

    int CountAttackersByKind(Building target, int player, float scale, bool persistent, Span<int> counts)
    {
        counts.Clear();
        int sum = 0;
        foreach (var own in Village.TerritoryBuildings.ToArray())
            if (own.Owner == player)
            {
                int kind = own.SoldierKind;
                int n = ScaledAttackerCount(AvailableAttackers(target, own, persistent), scale);
                if ((uint)kind < (uint)counts.Length)
                {
                    counts[kind] += n;
                    sum += n;
                }
            }
        return sum;
    }
}
