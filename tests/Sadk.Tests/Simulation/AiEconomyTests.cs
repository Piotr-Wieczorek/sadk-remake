using Core.Game.AI;
using Core.Game.AI.Construction;
using Core.Game.AI.Economy;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer player's economy group (ai-player.md §3.2 CellDepotCreation and CellClearing, §3.9, §3.16, §7) on the shipped
/// MP_2P_steinfjord, whose slot 1 is a computer (Scots).
/// </summary>
public class AiEconomyTests
{
    const string MapName = "MP_2P_steinfjord";

    static World NewWorld() => MatchKit.Build(MatchKit.Map(MapName));

    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    // the executable's limits (a profile that changes none)
    static readonly AiLimitsSection Limits = new();

    static AiPlayer Computer(World world) => world.System<ComputerPlayerSystem>().AiPlayers[1];

    static Building Castle(World world, int player) => world.System<VillageSystem>().Buildings.First(b => b.Owner == player && b.Definition.Depot);

    /// <summary>
    /// <c>ProductionControl::IsStockBelowLimit</c> S 0058b9e0: <c>40 + territory · 60 / 9216</c> in integer arithmetic.
    /// </summary>
    [Fact]
    public void ProductionLimitIsTheOriginalFormula()
    {
        Assert.Equal(40, ProductionControl.Limit(Limits, 0));
        Assert.Equal(40, ProductionControl.Limit(Limits, 153));
        Assert.Equal(41, ProductionControl.Limit(Limits, 154));
        Assert.Equal(41, ProductionControl.Limit(Limits, 271));
        Assert.Equal(100, ProductionControl.Limit(Limits, 9216));
        Assert.Equal(10, ForesterConstruction.Threshold(Limits, 40));
        Assert.Equal(40, ForesterConstruction.Threshold(Limits, 39));
    }

    /// <summary>
    /// The order owners in registration order with their ids from the IOrderOwner vtables' slot 3 (S 007ea750 4, S 007ea7d8 7,
    /// S 007ea810 8, S 007ea1ec 2, S 007ea58c 1, S 007ea510 6), and the tribe lookups behind the cell owners.
    /// </summary>
    [Fact]
    public void OrderOwnersRegisterInTheOriginalOrder()
    {
        if (!MatchKit.Available) return;
        var world = NewWorld();
        var ai = Computer(world);
        Assert.True(ai.Active);
        Assert.Equal(new[] { 4, 7, 8, 2, 1, 6 }, ai.Construction.Owners.Take(6).Select(o => o.Id));
        var data = ai.Data;
        var depot = data.Building(ai.Cells.DepotCreation.DepotType)!;
        Assert.True(depot.Depot && !(depot.Military.Casern && depot.Military.TerritoryBuilding));
        foreach (var (type, role) in new[] { (ai.Cells.Clearing.ProducerA, "timber"), (ai.Cells.Clearing.ProducerB, "stone") })
        {
            var bp = data.Building(type)!;
            Assert.Equal(BuildingWorkingMode.Mining, bp.Production.WorkingMode);
            var roles = EconomyTribe.Roles(data, EconomyTribe.MiningGood(data, AiData.Product0(bp)))!;
            Assert.True(role == "timber" ? roles.Timber : roles.Stone);
        }
        Assert.NotEqual(-1, ai.Construction.Forester.ForesterType);
        Assert.NotEqual(-1, ai.Construction.Ships.ShipGood);
    }

    /// <summary>
    /// <c>ProductionControl::UpdateProducersOfGood</c> S 0058bbb0: a finished producer of a controllable good runs while the
    /// stock is below the limit and is switched off once it reaches it, and on again below it.
    /// </summary>
    [Fact]
    public void ProductionControlSwitchesProducersAtTheLimit()
    {
        if (!MatchKit.Available) return;
        var world = NewWorld();
        var ai = Computer(world);
        var village = world.System<VillageSystem>();
        var tribe = ai.Tribe!;
        var query = world.System<MapSystem>().Query;
        var castle = Castle(world, 1);
        Building? producer = null;
        int good = -1;
        foreach (int g in ai.Data.GoodsOf(tribe))
        {
            if (ai.Data.Good(g) is not { } gd || !ai.ProductionControl.IsControllable(gd)) continue;
            if (AiData.FindProducer(tribe, g) is not { Size: not 8 } type) continue;
            var entry = ai.Data.BuildingEntry(AiData.IdOf(type))!;
            foreach (var cell in Enumerable.Range(3, 8).SelectMany(r => HexGrid.Ring(castle.Cell, r)))
                if (query.CanPlaceBuildingTypeAt(type, cell, 1))
                {
                    producer = village.PlaceBuilding(ai.GamePlayer, entry, cell);
                    break;
                }
            if (producer is null) continue;
            good = g;
            break;
        }
        Assert.NotNull(producer);
        producer!.Construction.RemainingA = 0f;
        producer.Construction.RemainingB = 0f;
        Assert.True(producer.Finished);
        Assert.Contains(ai.Productions.Values, p => p.GoodId == good && p.Building?.Village == producer);
        Run(world, 30);
        int limit = ProductionControl.Limit(ai.Limits, ai.Territory);
        int stock = ai.Stock(good) + ai.MobileStock(good);
        Assert.True(stock < limit);
        ai.ProductionControl.UpdateProducersOfGood(good);
        Assert.True(producer.Production.Enabled);
        var goodEntry = ai.Data.GoodEntry(good)!;
        castle.OutputStock.AddEntry(goodEntry, limit - stock);
        Run(world, 30);
        Assert.True(ai.Stock(good) + ai.MobileStock(good) >= ProductionControl.Limit(ai.Limits, ai.Territory));
        ai.ProductionControl.UpdateProducersOfGood(good);
        Assert.False(producer.Production.Enabled);
        Assert.False(ai.ProductionControl.IsProductionWanted(ai.Data.Good(good)!));
        castle.OutputStock.RemoveEntry(goodEntry, castle.OutputStock.GetCount(goodEntry));
        Run(world, 30);
        Assert.True(ai.Stock(good) + ai.MobileStock(good) < ProductionControl.Limit(ai.Limits, ai.Territory));
        ai.ProductionControl.UpdateProducersOfGood(good);
        Assert.True(producer.Production.Enabled);
    }

    /// <summary>
    /// <c>LockSmith::Update</c> S 0058d130 and the free tool of §3.16: at a cached tool stock of 0 the tool need is made once
    /// and one tool lands in the output stock of the first completed depot-list building, at every update while the cache
    /// still reads 0.
    /// </summary>
    [Fact]
    public void LockSmithGivesAFreeToolAtStockZero()
    {
        if (!MatchKit.Available) return;
        var world = NewWorld();
        var ai = Computer(world);
        var castle = Castle(world, 1);
        var tool = ai.Data.GoodEntry(ai.ToolGood)!;
        castle.OutputStock.RemoveEntry(tool, castle.OutputStock.GetCount(tool));
        Run(world, 30);
        Assert.Equal(0, ai.Stock(ai.ToolGood));
        Assert.NotEqual(1, ai.NeedCreation.Stage);
        Assert.False(ai.LockSmith.NeedId.IsValid);
        int needs = ai.CountNeedsOfType(ai.ToolGood);
        ai.LockSmith.Update();
        Assert.True(ai.LockSmith.NeedId.IsValid);
        Assert.Equal(needs + 1, ai.CountNeedsOfType(ai.ToolGood));
        Assert.Equal(1, castle.OutputStock.GetCount(tool));
        ai.LockSmith.Update();
        Assert.Equal(needs + 1, ai.CountNeedsOfType(ai.ToolGood));
        Assert.Equal(2, castle.OutputStock.GetCount(tool));
    }

    /// <summary>
    /// <c>CellDepotCreation::Update</c> S 0059e4c0 at its first 1423-tick step (player 1: <c>t = tick + 5</c>): the cell with the
    /// earliest armed no-depot trigger gets the plain depot by cell with priority 15, and its trigger clock restarts.
    /// CellClearing S 0059d500 advances its cursor once per 53-tick step while the tool stock is at least 10, and any request
    /// it makes is one of its two producers with priority 10.
    /// </summary>
    [Fact]
    public void CellOwnersRequestOnTheShippedMap()
    {
        if (!MatchKit.Available) return;
        var world = NewWorld();
        var ai = Computer(world);
        int stepTick = 1423 - 5 - 1; // the AI tick counts from 1
        Run(world, stepTick);
        float now = ai.Now;
        var expected = ai.Cells.All.Where(c => c.NoDepotTrigger.Active && !c.DemolishTrigger.Active)
            .Aggregate((AiCell?)null, (best, c) => c.NoDepotTrigger.StartTime < (best?.NoDepotTrigger.StartTime ?? now) ? c : best);
        Assert.NotNull(expected);
        Assert.False(ai.Cells.DepotCreation.Order.IsValid);
        Run(world, 1);
        var order = ai.Cells.DepotCreation.Order;
        Assert.True(order.IsValid);
        Assert.Equal(0, order.Mode);
        Assert.Equal(15, order.Priority);
        Assert.Equal(ai.Cells.DepotCreation.DepotType, order.BuildingType);
        Assert.Equal(expected!.Pos, order.CellPos);
        Assert.Equal(ai.Now, expected.NoDepotTrigger.StartTime);
        Assert.Empty(expected.Depots);

        var clearing = ai.Cells.Clearing;
        if (clearing.Order.IsValid)
        {
            Assert.Contains(clearing.Order.BuildingType, new[] { clearing.ProducerA, clearing.ProducerB });
            Assert.Equal(10, clearing.Order.Priority);
        }
        else if (ai.Stock(ai.ToolGood) >= 10)
        {
            var before = clearing.Cursor.Pos;
            clearing.Update();
            Assert.NotEqual(before, clearing.Cursor.Pos);
        }
    }

    /// <summary>
    /// The profile's data reaches the modules (<see cref="AiProfileDef.Orders"/>, <see cref="AiProfileDef.Limits"/>): a depot
    /// order carries the profile's priority, and a cell takes needs up to the profile's limit.
    /// </summary>
    [Fact]
    public void AProfilesOrdersAndLimitsReachTheModules()
    {
        if (!MatchKit.Available || MatchKit.RegistryWith(r =>
            {
                foreach (var e in r.Entries(BaseKinds.AiProfile))
                {
                    e.As<AiProfileDef>().Orders.DepotPriority = 77;
                    e.As<AiProfileDef>().Limits.CellNeeds = 0;
                }
            }) is not { } registry) return;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, MapName);
        var world = new World(MatchKit.Catalog(), MatchKit.Setup(map), new WorldInputs(registry, map.Map));
        var ai = Computer(world);
        Assert.Equal((77, 0), (ai.Orders.DepotPriority, ai.Limits.CellNeeds));
        Run(world, 1423 - 5);
        Assert.True(ai.Cells.DepotCreation.Order.IsValid);
        Assert.Equal(77, ai.Cells.DepotCreation.Order.Priority);
        var cell = ai.Cells.All[0];
        var plain = new AiNeed { GoodId = -1 };
        Assert.Equal(cell.Needs.Count == 0, cell.CanAcceptNeed(plain, ai.Limits.CellNeeds));
        Assert.True(cell.CanAcceptNeed(plain, 1000));
    }

    /// <summary>
    /// Two worlds of the same setup reach the same state hash and checksum with the economy running (ai-player.md §8).
    /// </summary>
    [Fact]
    public void EconomyIsDeterministic()
    {
        if (!MatchKit.Available) return;
        var a = NewWorld();
        var b = NewWorld();
        Run(a, 3000);
        Run(b, 3000);
        Assert.Equal(a.ComputeStateHash(), b.ComputeStateHash());
        Assert.True(Computer(a).Buildings.Count > 1);
    }
}
