using Core.Game;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A mod's order category in a match (<see cref="SimTestTypes.UrgentOrders"/>, docs/remake/mods.md §14.6): a builder ordered
/// under it for a construction site is served from the castle after the site's own order of the base game's category 0, in
/// the same pass or a later one. Skipped without a conversion.
/// </summary>
public sealed class OrderCategoryMatchTests
{
    [Fact]
    public void AModsOrderIsServedAfterTheBaseGamesOrders()
    {
        if (GuildModTests.Match(MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.UrgentOrders))), god: false) is not { } world) return;
        var village = world.System<VillageSystem>();
        var urgent = village.CategoryNamed(SimTestTypes.UrgentOrders.Name)!;
        // the castle's builders and what makes one held back, so the site's order waits (GuildModTests.FirstBuilt)
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var builder = world.System<PlayerTable>()[0].TribeDef!.Constructor!.Entry!;
        var held = new[] { builder }.Concat(((GoodDef)builder.Definition!).Costs.Select(c => c.Good!.Entry!))
            .Select(g => (Good: g, Units: castle.OutputOf(g))).Where(h => h.Units > 0).ToList();
        foreach (var (good, units) in held) Assert.True(castle.TakeOutput(good, units));
        var site = GuildModTests.Place(world, "woodCutterBav", connect: true);
        for (int t = 0; t < 20; t++) GuildModTests.Step(world);
        var own = Assert.Single(village.Orders, o => o.Building == site);
        Assert.Equal(0, own.Category);
        var mine = village.CreateBuildingOrder(site, own.Good, urgent);
        foreach (var (good, units) in held) castle.AddOutput(good, units);
        long ownServed = -1, mineServed = -1;
        for (int t = 0; t < 300 && mineServed < 0; t++)
            foreach (var e in GuildModTests.Step(world).OfType<SettlerOrderServed>())
                if (e.Order == own.Id) ownServed = world.Tick;
                else if (e.Order == mine.Id) mineServed = world.Tick;
        Assert.True(ownServed >= 0 && mineServed >= ownServed, $"base order served at {ownServed}, the mod's at {mineServed}");
    }
}
