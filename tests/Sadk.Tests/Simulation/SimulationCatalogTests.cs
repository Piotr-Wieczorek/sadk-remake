using Core.Game;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Commands and systems collected by their attributes (docs/remake/sim-boundary.md §7; the binding architecture §7: systems
/// registered by position, ambiguous orders refused).
/// </summary>
public sealed class SimulationCatalogTests
{
    [Fact]
    public void CoreGameHasTheOriginalsTickStepsInOrder()
    {
        var c = SimKit.Catalog(SimKit.CoreGame);
        Assert.Equal(new[]
        {
            "core.game.map", "core.game.streetplanners", "core.game.players", "core.game.godmode", "core.game.mapbatch.begin", "core.game.village",
            "core.game.village.remakestate", "core.game.streetnet", "core.game.mapbatch.end", "core.game.settlers", "core.game.transport", "core.game.resources",
            "core.game.doodads", "core.game.ambients", "core.game.points", "core.game.military", "core.game.navy", "core.game.statistics", "core.game.ai", "core.game.ai.remakestate", "core.game.sacrifices", "core.game.spawns",
            "core.game.chests", "core.game.directions", "core.game.victory", "core.game.mapscript",
        }, c.Systems.Select(s => s.Id));
        Assert.Equal(new[]
                     {
                         "core.game.abortexpedition", "core.game.abortsacrifice", "core.game.abortsacrificeresearch",
                         "core.game.assignship", "core.game.attack",
                         "core.game.cancelstreet", "core.game.cancelupgrade", "core.game.cheat", "core.game.cheat.explore", "core.game.cheat.jackpot",
                         "core.game.cinematicfinished", "core.game.componentaction", "core.game.continueconstruction",
                         "core.game.createflag", "core.game.debug.godmode", "core.game.debug.spawnsettlers", "core.game.defensefactor",
                         "core.game.destroybuilding", "core.game.distributionreset", "core.game.distributionweight",
                         "core.game.extendstreet", "core.game.farfactor", "core.game.foundcolony", "core.game.mediumfactor",
                         "core.game.militaryreset",
                         "core.game.nearfactor", "core.game.ordersacrifice", "core.game.orderscholar",
                         "core.game.pauseconstruction", "core.game.placebuilding", "core.game.playerleft",
                         "core.game.removeflag", "core.game.removestreet", "core.game.retreat", "core.game.scriptcallback", "core.game.speed",
                         "core.game.startsacrifice", "core.game.startsacrificeresearch", "core.game.startstreet",
                         "core.game.startupgrade", "core.game.togglecaserntraining", "core.game.togglecasernupgrade",
                         "core.game.togglegoodflag", "core.game.toggleignoredistance", "core.game.toggleproduction",
                         "core.game.togglesoldierkind", "core.game.transportpriorities", "core.game.transportprioritiesreset",
                         "engine.netticklength",
                     },
                     c.Commands.Types.Select(t => t.Id));
    }


    static SimulationSource A => SimulationSource.Of("a", typeof(First), typeof(Second), typeof(Third));

    [Fact]
    public void AModInsertsASystemBetweenTwoNamedOnes()
    {
        var c = SimulationCatalog.Build(new[] { A, SimulationSource.Of("b", typeof(Between)) });
        Assert.Empty(c.Diagnostics.Errors);
        Assert.Equal(new[] { "a.first", "b.between", "a.second", "a.third" }, c.Systems.Select(s => s.Id));
    }

    [Fact]
    public void OneAnchorSlotsAModsSystemRightBesideABaseSystem()
    {
        // a as the built-in base game: b's systems right after a.first and right before a.third, c's (loaded later) behind
        // b's after a.first; a system without an anchor at the end
        var c = SimulationCatalog.Build(new[] { A with { BuiltIn = true }, SimulationSource.Of("b", typeof(Open), typeof(BeforeThird), typeof(Anywhere)),
            SimulationSource.Of("c", typeof(AlsoOpen)) });
        Assert.Empty(c.Diagnostics.Errors);
        Assert.Equal(new[] { "a.first", "b.open", "c.alsoopen", "a.second", "b.beforethird", "a.third", "b.anywhere" },
            c.Systems.Where(s => s.Owner != SimulationCatalog.EngineOwner).Select(s => s.Id));
    }

    [Fact]
    public void AnAnchorOfAModLoadedLaterIsRefused()
    {
        var c = SimulationCatalog.Build(new[] { A with { BuiltIn = true }, SimulationSource.Of("b", typeof(Early)), SimulationSource.Of("c", typeof(Late)) });
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.Contains("b.early") && e.Contains("loaded after it"));
    }

    [Fact]
    public void ACircleAMissingAnchorAndAForeignNamespaceAreRefused()
    {
        Assert.Contains(SimulationCatalog.Build(new[] { A, SimulationSource.Of("b", typeof(Circle)) }).Diagnostics.Errors.Texts(), e => e.Contains("before and after each other"));
        Assert.Contains(SimulationCatalog.Build(new[] { A, SimulationSource.Of("b", typeof(Nowhere)) }).Diagnostics.Errors.Texts(), e => e.Contains("a.missing"));
        Assert.Contains(SimulationCatalog.Build(new[] { SimulationSource.Of("b", typeof(Foreign)) }).Diagnostics.Errors.Texts(), e => e.Contains("outside its own namespace"));
    }


    [Fact]
    public void CommandIdsAndOriginalIdsAreUniqueAndFieldsMustBeWritable()
    {
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("b", typeof(Once), typeof(Twice), typeof(MySpeed), typeof(Loose), typeof(NoCommand)) });
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.Contains("b.twice a second time"));
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.Contains("0x20023") && e.Contains("core.game.speed"));
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.Contains("b.object") && e.Contains("Anything"));
        Assert.Contains(c.Diagnostics.Errors.Texts(), e => e.Contains("must implement IGameCommand"));
    }

    [Fact]
    public void AWorldMakesOneSystemOfEachInOrderAndOffersViews()
    {
        var world = new World(SimKit.Catalog(SimKit.CoreGame), new MatchSetup { Players = new[] { 0, 3 } });
        Assert.Equal(26, world.Systems.Count);
        Assert.Equal("core.game.players", world.Systems[2].Id);
        var players = world.View<IPlayersView>()!;
        Assert.True(players.IsActive(3));
        Assert.False(players.IsActive(1));
        Assert.Equal(0.5f, players.MilitaryOf(0).DefenseFactor);
        Assert.Null(world.View<IDisposable>());
        Assert.Throws<InvalidDataException>(() => new World(SimKit.Catalog(SimKit.CoreGame), new MatchSetup { Players = new[] { 8 } }));
    }
}
