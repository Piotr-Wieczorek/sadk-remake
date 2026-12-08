using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The flag queue (sadk-resurrected docs/sim/settlers-jobs.md §3.8.5, §3.8.6; streets-transport.md §3.13; navy.md §3.9) on
/// MP_6P_ship_ahoi: settlers routed over a sea street queue at the harbour flag, park when more than one waits, are called out,
/// board, cross and walk on from the far harbour; the parking spot's random draw.
/// </summary>
public sealed class FlagQueueTests
{
    const string Map = "MP_6P_ship_ahoi";

    // player 0's harbour (36, 71), the free harbour across its route (45, 55) and the route
    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051), Route = new(175082);

    sealed record Run(World World, NavySystem Navy, StreetNetSystem Net, SettlerSystem Settlers)
    {
        public List<SimEvent> Step(int n = 1)
        {
            var events = new List<SimEvent>();
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                events.AddRange(World.TakeEvents());
            }
            return events;
        }
    }

    static Run? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map(Map));
        world.TakeEvents();
        return new Run(world, world.System<NavySystem>(), world.System<StreetNetSystem>(), world.System<SettlerSystem>());
    }

    // both ends player 0's, a ship on the route docked at the home harbour (ferry state 1) and the sea street built
    static (Harbour Home, Harbour Far, Ship Ship) Ferry(Run run)
    {
        run.Step();
        var home = run.Navy.HarbourById(HomeHarbour)!;
        var far = run.Navy.HarbourById(FarHarbour)!;
        run.World.System<MapSystem>().AddTerritorySource(far.Cell, 4, 0, true);
        run.Step();
        Assert.Equal(0, far.Owner);
        var ship = run.Navy.CreateShip(0, home.Exits[0].Cell);
        for (int i = 0; i < 3000 && ship.State != ShipStates.WaitForPassengers; i++) run.Step();
        Assert.Equal(ShipStates.WaitForPassengers, ship.State);
        Assert.Equal(home.Id, ship.Movement.TargetHarbour);
        Assert.True(run.Navy.RouteById(Route)!.Street.IsValid);
        return (home, far, ship);
    }

    static Npc NewNpc(Run run, MapPos cell)
    {
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Npc });
        return (Npc)run.Settlers.CreateSettler(0, cell, good, false)!;
    }

    [Fact]
    public void PassengersQueueBoardAndCross()
    {
        if (Open() is not { } run) return;
        var (home, far, ship) = Ferry(run);
        var homeFlag = run.Net.FlagById(home.Flag)!;
        var farFlag = run.Net.FlagById(far.Flag)!;
        // two passengers on the home harbour flag, routed to the far harbour's flag across the sea street
        var a = NewNpc(run, home.Cell);
        var b = NewNpc(run, home.Cell);
        run.Step(2);
        Assert.True(a.Movement.StartStreetMoveTo(MapGrid.Of(far.Cell)));
        Assert.True(b.Movement.StartStreetMoveTo(MapGrid.Of(far.Cell)));
        // AdvanceStreetRoute S 00657b80, rule 2: on a harbour flag whose next flag is a harbour flag over a sea street → queued
        Assert.Equal(new[] { a.Id, b.Id }, homeFlag.WaitingSettlers);
        Assert.All(new[] { a, b }, s =>
        {
            Assert.True(s.Movement.IsQueued);
            Assert.Equal(2, s.Movement.FlagWaitState);
            Assert.Equal(1, s.Movement.StreetMode);
            Assert.Equal(MapGrid.Of(far.Cell), s.Movement.NextFlag);
        });
        Assert.Equal(2, homeFlag.Parking.Count);
        // more than one waiter and more than 10 ticks: WaitForShip, the walk to the parking spot (state 3)
        int parked = -1;
        for (int t = 0; t < 400 && !(a.Movement.IsAboard && b.Movement.IsAboard); t++)
        {
            run.Step();
            if (parked < 0 && a.Movement.FlagWaitState == 3) parked = t;
        }
        Assert.True(parked >= 0, "nobody parked");
        // the ship boarded both: the cargo links them, the flag's list and parking are empty, the hold is not empty
        Assert.True(a.Movement.IsAboard && b.Movement.IsAboard);
        Assert.Empty(homeFlag.WaitingSettlers);
        Assert.Empty(homeFlag.Parking);
        Assert.Equal(new[] { a.Id, b.Id }.OrderBy(i => i), ship.Settlers.OrderBy(i => i));
        // the ship sails and unloads at the far harbour: DisembarkAt S 00657d90 puts them on the harbour cell
        for (int t = 0; t < 3000 && (a.Movement.IsAboard || b.Movement.IsAboard); t++) run.Step();
        Assert.False(a.Movement.IsAboard || b.Movement.IsAboard);
        Assert.Equal(far.Id, ship.Movement.TargetHarbour);
        Assert.Equal(far.Cell, a.Cell);
        Assert.Equal(far.Cell, b.Cell);
        Assert.Empty(ship.Settlers);
        Assert.Equal(0, a.Movement.FlagWaitState);
        Assert.False(a.Movement.IsQueued);
        Assert.Empty(farFlag.WaitingSettlers);
    }

    /// <summary>
    /// The ship's marked cargo, route and service operations as a mod calls them (mod-surface.md N6, navalcombatfix's ferry):
    /// a settler linked and boarded by hand stays aboard, is put ashore on the harbour cell; the ship taken off its route and put
    /// back; its service ended.
    /// </summary>
    [Fact]
    public void AModBoardsASettlerAndMovesTheShipOnAndOffItsRoute()
    {
        if (Open() is not { } run) return;
        var (home, _, ship) = Ferry(run);
        var npc = NewNpc(run, home.Cell);
        run.Step(2);
        Assert.True(ship.IsEmpty());
        Assert.False(ship.IsFull());
        ship.LinkPassenger(npc);
        ship.Board(npc, unlinkFromFlag: false);
        Assert.True(npc.Movement.IsAboard);
        Assert.Equal(new[] { npc.Id }, ship.Settlers);
        Assert.False(ship.IsEmpty());
        run.Step(5);
        Assert.True(npc.Movement.IsAboard);
        ship.UnlinkPassenger(npc);
        ship.Disembark(npc);
        Assert.False(npc.Movement.IsAboard);
        Assert.Equal(home.Cell, npc.Cell);
        Assert.True(ship.IsEmpty());

        var route = run.Navy.RouteById(Route)!;
        ship.UnlinkRoute(route);
        Assert.False(ship.Movement.Route.IsValid);
        Assert.DoesNotContain(ship.Id, route.Ships);
        ship.LinkRoute(route);
        Assert.Equal(route.Id, ship.Movement.Route);
        Assert.Contains(ship.Id, route.Ships);
        ship.LeaveService();
        Assert.Equal(ShipStates.SearchShipRoute, ship.State);
        Assert.Equal(route.Id, ship.Movement.Route);
    }

    [Fact]
    public void AParkingSpotIsTheDrawnCandidate()
    {
        if (Open() is not { } run) return;
        run.Step();
        var home = run.Navy.HarbourById(HomeHarbour)!;
        var flag = run.Net.FlagById(home.Flag)!;
        var map = run.World.System<MapSystem>();
        var queue = run.Net.Queue;
        // FreeSpotSearch::Init S 00671730: n = (rand % 4) * 3 + (tick & 7), one draw
        uint state = run.World.Random.State;
        uint rnd = (uint)((ulong)state * 16807 % 0x7FFFFFFF);
        int n = (int)rnd % 4 * 3 + (run.World.Tick & 7);
        long draws = run.World.Random.Draws;
        var (spot, cell) = queue.FindFreeSpot(flag);
        Assert.Equal(draws + 1, run.World.Random.Draws);
        var candidates = Candidates(map, flag);
        Assert.True(candidates.Count > n);
        Assert.Equal(candidates[n], (spot, cell));
        // a taken spot is skipped by the next search
        flag.Parking.Add(MapGrid.Of(spot));
        var next = Candidates(map, flag);
        Assert.DoesNotContain(next, c => c.Spot == spot);
    }

    // an independent enumeration of FlagParking::FindFreeSpot's candidates: breadth first from the flag (neighbour ring SW, then
    // directions 0..5), walkable cells within 10; per cell free of objects and streets the fine positions of the spiral rings 0..2
    static List<(FinePoint Spot, GridCell Cell)> Candidates(MapSystem map, Flag flag)
    {
        var grid = map.Grid;
        var centre = MapGrid.Of(flag.Cell);
        var result = new List<(FinePoint, GridCell)>();
        var seen = new HashSet<GridCell> { centre };
        var queue = new Queue<GridCell>();
        queue.Enqueue(centre);
        Visit(centre);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            var p = grid.Step(c, 4);
            for (int dir = 0; dir < 6; dir++)
            {
                p = grid.Step(p, dir);
                if (!map.InMap(MapGrid.Of(p)) || seen.Contains(p)) continue;
                if (!grid.IsWalkable(p) || grid.Distance(p, centre) > 10) continue;
                seen.Add(p);
                Visit(p);
                queue.Enqueue(p);
            }
        }
        return result;

        void Visit(GridCell cell)
        {
            var mc = MapGrid.Of(cell);
            if (map.ObjectAt(mc, CellLayer.Flag).IsValid) return;
            uint blocking = GridBits.Blocked | GridBits.Street | GridBits.Water | GridBits.Cliff | GridBits.Deposit | GridBits.Building
                | GridBits.LogicObject | GridBits.ShipGround;
            if ((map.GridStateAt(mc) & blocking) != 0) return;
            var positions = new List<FinePoint> { grid.CenterOf(cell) };
            var f = grid.CenterOf(cell);
            for (int ring = 1; ring <= 2; ring++)
            {
                f = grid.Step(f, 4);
                for (int dir = 0; dir < 6; dir++)
                    for (int s = 0; s < ring; s++)
                    {
                        f = grid.Step(f, dir);
                        positions.Add(f);
                    }
            }
            foreach (var q in positions)
                if (q.X >= 0 && q.Y >= 0 && q.X < grid.FineWidth && q.Y < grid.FineHeight && !flag.Parking.Contains(MapGrid.Of(q)))
                    result.Add((q, cell));
        }
    }
}
