using Core.Game.AI;
using Core.Game.AI.Construction;
using Core.Game.AI.Economy;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Statistics;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using ContentRegistry = Sadk.Engine.Registry.Registry;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Rules of the computer players settled against the original's code: the construction path's step cost (S 005893a0), the
/// sacrifice good of the tribe (S 0059f670), the average productivity's missing entry (S 005373b0) and the grids sized for a
/// new game (S 00582120), on MP_2P_steinfjord (slot 1 is a computer) where the data is needed.
/// </summary>
public sealed class AiVerifyTests
{
    static World NewWorld() => MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));

    /// <summary>
    /// S 005893a0 tests the water bit before the deposit bit: a shallow water cell that also carries the deposit bit costs 1, a
    /// deep one −1, a land cell with the deposit bit −1.
    /// </summary>
    [Fact]
    public void TheConstructionStepCostTestsWaterBeforeTheDeposit()
    {
        if (!MatchKit.Available) return;
        var world = NewWorld();
        var map = world.System<MapSystem>();
        var player = world.System<ComputerPlayerSystem>().AiPlayers[1];
        int depth = world.System<StreetNetSystem>().MaxWaterStreetDepth;
        MapPos? shallow = null, deep = null, land = null;
        for (int y = 1; y < map.Height - 1; y++)
            for (int x = 1; x < map.Width - 1; x++)
            {
                var c = new MapPos(x, y);
                if (map.HasBits(c, GridBits.Deposit)) continue;
                if (map.HasBits(c, GridBits.Water))
                {
                    if (StreetRules.IsShallowWaterCell(map, c, depth)) shallow ??= c;
                    else deep ??= c;
                }
                else land ??= c;
            }
        Assert.NotNull(shallow);
        Assert.NotNull(deep);
        Assert.NotNull(land);
        var cost = ConstructionStepCost.For(player);
        int Cost(MapPos to)
        {
            map.SetBits(to, GridBits.Deposit);
            var from = HexGrid.Step(to, 3);
            return cost.GetStepCost(new AStarQuery(MapGrid.Of(from), MapGrid.Of(to)), MapGrid.Of(from), MapGrid.Of(to), 0);
        }
        Assert.Equal(1, Cost(shallow!.Value));
        Assert.Equal(-1, Cost(deep!.Value));
        Assert.Equal(-1, Cost(land!.Value));
    }

    /// <summary>
    /// S 0059f670 returns the slot-0 good id of the first working-mode-9 building with no amount test (<c>GetGoods</c>
    /// S 00552f30): a product of amount 0 still names the good.
    /// </summary>
    [Fact]
    public void TheSacrificeGoodIgnoresTheProductAmount()
    {
        var registry = new ContentRegistry();
        BaseKinds.Register(registry, "engine");
        var good = registry.Define(BaseKinds.Good, "offering", new GoodDef { Name = "offering" }, "test", 0x1234);
        var temple = new BuildingDef { Name = "temple" };
        temple.Production.WorkingMode = BuildingWorkingMode.Sacrifice;
        temple.Production.Product = new GoodAmount(Ref<GoodDef>.To(good), 0);
        var templeEntry = registry.Define(BaseKinds.Building, "temple", temple, "test", 0x2001);
        var tribe = new TribeDef { Name = "tribe" };
        tribe.Buildings.Add(Ref<BuildingDef>.To(templeEntry));
        registry.Define(BaseKinds.Tribe, "tribe", tribe, "test", 0x3001);
        registry.Freeze();
        Assert.Equal(0x1234, EconomyTribe.SacrificeGood(new AiData(registry), tribe));
    }

    /// <summary>
    /// <c>NLogic::Statistics::GetProductivity</c> S 005373b0 answers a missing entry with −1.0f (S 007d5438), so
    /// <c>NeedsConstruction::GetAverageProductivity</c> S 00592fa0 of a good whose productions have no entry yet is −1.
    /// </summary>
    [Fact]
    public void AProductionWithoutAStatisticCountsMinusOne()
    {
        if (!MatchKit.Available) return;
        var world = NewWorld();
        var player = world.System<ComputerPlayerSystem>().AiPlayers[1];
        var stats = world.System<StatisticsSystem>();
        var village = world.System<VillageSystem>();
        var query = world.System<MapSystem>().Query;
        var castle = village.Buildings.First(b => b.Owner == 1 && b.Definition.Depot);
        var tribe = player.Tribe!;
        int placedGood = -1;
        foreach (int g in player.Data.GoodsOf(tribe))
        {
            if (player.Productions.Values.Any(p => p.GoodId == g)) continue;
            if (player.Data.Good(g) is not { } gd || !player.ProductionControl.IsControllable(gd)) continue;
            if (AiData.FindProducer(tribe, g) is not { Size: not 8 } type) continue;
            var entry = player.Data.BuildingEntry(AiData.IdOf(type))!;
            foreach (var cell in Enumerable.Range(3, 8).SelectMany(r => HexGrid.Ring(castle.Cell, r)))
                if (query.CanPlaceBuildingTypeAt(type, cell, 1) && village.PlaceBuilding(player.GamePlayer, entry, cell) is { } producer)
                {
                    producer.Construction.RemainingA = 0f;
                    producer.Construction.RemainingB = 0f;
                    placedGood = g;
                    break;
                }
            if (placedGood != -1) break;
        }
        Assert.NotEqual(-1, placedGood);
        var productions = player.Productions.Values.Where(p => p.GoodId == placedGood).ToList();
        Assert.NotEmpty(productions);
        // the placement starts the entry at 0.5 (S 0055d980); a building whose entry the decay erased has none
        var ids = productions.Select(p => unchecked((ulong)p.Building!.Id.Value)).ToHashSet();
        Assert.All(ids, id => Assert.True(stats.Productivity.TryGet(id, out _)));
        Assert.Equal(ProductivityTable.StartValue, player.NeedsConstruction.AverageProductivity(placedGood));
        stats.Productivity.Decay(id => ids.Contains(id) ? null : false);
        Assert.Equal(-1.0f, player.NeedsConstruction.AverageProductivity(placedGood));
    }

    /// <summary>
    /// <c>NAI::System::ResizeForMapSize</c> S 00582120 for a new game: <c>LowResPosition(w + 7, h + 7)</c> as the grid size, the
    /// cell data zeros, the resource map filled.
    /// </summary>
    [Fact]
    public void ANewGameSizesTheGrids()
    {
        if (!MatchKit.Available) return;
        var world = NewWorld();
        var ai = world.System<ComputerPlayerSystem>();
        var map = world.System<MapSystem>();
        Assert.Equal(((map.Width + 7) / 8, (map.Height + 7) / 8), (ai.GridWidth, ai.GridHeight));
        Assert.Equal(ai.GridWidth * ai.GridHeight, ai.CellData.Count);
        Assert.All(ai.CellData, v => Assert.Equal(0, v));
        Assert.True(ai.ResourceMap.Initialized);
    }
}
