using Core.Game;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The entrance flag at the end of <c>NVillage::System::RemoveBuilding</c> S 00559db0 (village-buildings.md §3.5), on
/// MP_2P_steinfjord with the shipped data, through the destroy command (0x20003, <c>HandleDestroyBuilding</c> S 00781150):
/// the flag one step in direction 1 from the anchor goes (<c>NNet::System::RemoveFlag</c> S 00665c10) only when
/// <c>Flag::CanBeRemoved</c> S 0066a350 holds, <c>FlagPackageStacks::AreAllEmpty</c> holds and its link vector
/// (<c>Flag+0x64</c>) is empty. The goods the removal spills first (<c>Village_SpillBuildingGoodsOnRemoval</c> S 005594e0:
/// the refund of the built part, the unused site stock, the plain wares) land on that flag, so a building that spills keeps
/// its flag, connected or not; a fresh construction site spills nothing and loses an unlinked flag.
/// </summary>
public sealed class BuildingRemovalFlagTests(ITestOutputHelper output)
{
    static readonly MapPos Cell = new(51, 60);

    // player 0's woodcutter type of MP_2P_steinfjord: the tribe's first building of working mode 1 whose product's mining
    // good has deposits (no type named in code)
    static RegistryEntry Gatherer(World world) =>
        world.System<PlayerTable>()[0].TribeDef!.Buildings.Select(r => r.Entry!)
            .First(e => e.Definition is BuildingDef { Production.WorkingMode: BuildingWorkingMode.Mining } d
                        && d.Production.Product.Good?.Entry?.Definition is GoodDef { MiningGood.Entry.Definition: GoodDef { EnableDeposits: true } });

    static (World World, Building Building, MapPos FlagCell) Place(bool god)
    {
        var map = MatchKit.Map("MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map);
        var world = MatchKit.Build(map, god ? setup with { GodPlayers = new[] { 0 } } : setup);
        var type = Gatherer(world);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, Cell.X, Cell.Y), 0).Accepted);
        var b = world.System<VillageSystem>().Buildings.Single(x => x.Owner == 0 && x.Cell == Cell);
        return (world, b, HexGrid.Step(Cell, 1));
    }

    static void Tick(World world, int n)
    {
        for (int i = 0; i < n; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    [Fact]
    public void AnUnconnectedConstructionSiteTakesItsFlagWithIt()
    {
        if (!MatchKit.Available) return;
        var (world, b, flagCell) = Place(god: false);
        Tick(world, 600);
        Assert.True(b.Construction.IsUnderConstruction);
        Assert.Equal((1f, 1f), (b.Construction.RemainingA, b.Construction.RemainingB));
        var streets = world.System<StreetNetSystem>();
        Assert.NotNull(streets.FindFlagAt(0, flagCell));
        Assert.True(world.Execute(new DestroyBuilding(b.Id.Value), 0).Accepted);
        // nothing built and nothing delivered: no package, so the empty, unlinked flag goes
        Assert.DoesNotContain(world.TakeEvents().OfType<EntityAdded>(), e => e.Kind == EntityKind.Package);
        Assert.Null(world.System<VillageSystem>().ById(b.Id));
        Assert.Null(streets.FindFlagAt(0, flagCell));
    }

    [Fact]
    public void AConnectedConstructionSiteLeavesItsFlagOnTheStreet()
    {
        if (!MatchKit.Available) return;
        var (world, b, flagCell) = Place(god: false);
        var castleFlag = HexGrid.Step(world.System<VillageSystem>().Buildings.First(x => x.Owner == 0 && x != b).Cell, 1);
        Assert.True(world.Execute(new StartStreet(flagCell.X, flagCell.Y, false), 0).Accepted);
        Assert.True(world.Execute(new ExtendStreet(castleFlag.X, castleFlag.Y), 0).Accepted);
        var streets = world.System<StreetNetSystem>();
        Assert.NotEmpty(streets.FindFlagAt(0, flagCell)!.Links);
        Assert.True(world.Execute(new DestroyBuilding(b.Id.Value), 0).Accepted);
        Assert.NotNull(streets.FindFlagAt(0, flagCell));
    }

    [Fact]
    public void AFinishedUnconnectedBuildingSpillsItsRefundOntoItsFlagWhichStays()
    {
        if (!MatchKit.Available) return;
        // a god's building is finished in the tick it is placed (core.game's god mode), so its refund is the whole cost
        var (world, b, flagCell) = Place(god: true);
        Assert.False(b.Construction.IsUnderConstruction);
        var streets = world.System<StreetNetSystem>();
        Assert.Empty(streets.FindFlagAt(0, flagCell)!.Links);
        world.TakeEvents();
        Assert.True(world.Execute(new DestroyBuilding(b.Id.Value), 0).Accepted);
        var packages = world.TakeEvents().OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Package).ToArray();
        output.WriteLine($"spilled: {string.Join(", ", packages.Select(p => p.Type?.Key))}");
        Assert.NotEmpty(packages);
        var flag = streets.FindFlagAt(0, flagCell);
        Assert.NotNull(flag);
        Assert.False(flag!.Stacks.IsEmpty);
    }
}
