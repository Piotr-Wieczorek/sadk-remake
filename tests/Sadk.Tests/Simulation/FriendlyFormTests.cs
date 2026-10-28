using Core.Game;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The friendly forms (the SDK guide, "Friendly forms"): typed registry lookups, the building's own operations, the site
/// tests on a building type and the subscriptions of a <see cref="GameSystem"/> that hand the handler the building; each
/// gives what the operation it names gives.
/// </summary>
public sealed class FriendlyFormTests
{
    [Fact]
    public void ATypedLookupFindsTheKindFromTheDefinitionType()
    {
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        var building = new BuildingDef();
        var good = new GoodDef();
        registry.Define(BaseKinds.Building, "same", building, "test");
        registry.Define(BaseKinds.Good, "same", good, "test");
        Assert.Same(building, registry.Get<BuildingDef>("same"));
        Assert.Same(good, registry.Get<GoodDef>("same"));
        Assert.Same(building, registry.Building("same"));
        Assert.Same(good, registry.Good("same"));
        Assert.False(registry.TryGet<BuildingDef>("other", out _));
        Assert.Contains("BuildingDef 'other'", Assert.Throws<KeyNotFoundException>(() => registry.Get<BuildingDef>("other")).Message);
    }

    [Fact]
    public void TheBuildingFormsGiveWhatTheirOperationsGive()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded) with { GodPlayers = new[] { 0 } },
            MatchKit.Catalog(SimulationSource.Of("test", typeof(FriendlyRecorder))));
        world.TakeEvents();
        var guard = world.Registry!.Building("guardHouse");
        Assert.Same(world.Registry!.Get(BaseKinds.Building, "guardHouse").Definition, guard);
        var q = world.System<MapSystem>().Query;
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var cells = HexGrid.Spiral(castle.Cell, 12).ToList();
        foreach (var c in cells)
        {
            Assert.Equal(q.CanPlaceBuildingTypeAt(guard, c, 0), guard.CanPlaceAt(world, c, 0));
            Assert.Equal(PlacementRules.Allow(world, guard, c, 0), guard.RulesAllowAt(world, c, 0));
        }
        var cell = cells.First(c => guard.CanPlaceAt(world, c, 0));
        Assert.True(world.Execute(new PlaceBuilding(guard.Entry!.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var placed = world.BuildingAt(cell)!;
        Assert.Same(placed, world.Building(placed.Id));
        Assert.True(placed.Is("guardHouse"));
        Assert.True(placed.Is(guard));
        Assert.False(placed.Is(castle.Definition));
        var recorder = world.System<FriendlyRecorder>();
        Assert.Contains(("placed", placed.Id, "guardHouse"), recorder.Seen);

        var other = guard.Military.Upgrade!.Entry!;                           // the guard house's upgrade
        placed.ChangeType(other.As<BuildingDef>());
        Assert.True(placed.Is(other.Key));
        world.BeginTick();
        world.UpdateSystems();                                               // delivers the events of the change
        Assert.Same(placed, world.Building(placed.Id));
        Assert.Contains(("typeChanged", placed.Id, other.Key), recorder.Seen);
        Assert.DoesNotContain(recorder.Seen, s => s is ("removed", _, _) && s.Id == placed.Id);
    }
}
