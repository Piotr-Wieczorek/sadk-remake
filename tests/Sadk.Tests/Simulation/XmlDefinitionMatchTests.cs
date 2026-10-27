using System.Text;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// An XML definition over the base game's data (mods.md §14.1): a copy of the Oxen Breeding with its own product, a small
/// plot (the start territory of the map has no large site) and the near-water rule, added to the Bavarians' buildings by an update; in a match the place command takes it only near a shore.
/// </summary>
public sealed class XmlDefinitionMatchTests
{
    const string Xml = """
        <Defs>
          <Building key="salzfeld.saltworks" parent="oxenBreeding" Name="Salzfeld" Size="7">
            <Production ProducedSettler=""><Product Good="saltBav" Amount="1"/></Production>
            <Placement><Rules><Rule use="placement.nearWater" distance="4"/></Rules></Placement>
          </Building>
          <Update kind="tribe" key="bavarians">
            <Buildings><Add>salzfeld.saltworks</Add></Buildings>
          </Update>
        </Defs>
        """;

    static void Define(Sadk.Engine.Registry.Registry r)
    {
        foreach (var stage in new[] { DataSubStage.Definitions, DataSubStage.Updates })
            Assert.Empty(XmlDefinitions.Apply(r, "salzfeld", stage, new[] { ("defs/salzfeld.xml", Encoding.UTF8.GetBytes(Xml)) }));
    }

    [Fact]
    public void ACopyOfABaseBuildingIsPlacedOnlyNearTheShore()
    {
        if (MatchKit.RegistryWith(Define) is not { } registry) return;
        var entry = registry.Get(BaseKinds.Building, "salzfeld.saltworks");
        var salt = entry.As<BuildingDef>();
        var ox = registry.Get<BuildingDef>(BaseKinds.Building, "oxenBreeding");
        Assert.Equal((7, ox.GfxName, ox.Production.WorkingMode, "saltBav", (string?)null),
            (salt.Size, salt.GfxName, salt.Production.WorkingMode, salt.Production.Product.Good!.Entry!.Key, salt.Production.ProducedSettler?.Key));
        Assert.Contains(entry, registry.Get<TribeDef>(BaseKinds.Tribe, "bavarians").Buildings.Select(b => b.Entry));
        // the base entries' records are the base game's
        Assert.Equal(MatchKit.Registry.Get(BaseKinds.Building, "oxenBreeding").Checksum, registry.Get(BaseKinds.Building, "oxenBreeding").Checksum);

        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var setup = MatchKit.Setup(map, (_, s) => s with { Tribe = registry.Get(BaseKinds.Tribe, "bavarians").Id });
        var world = new World(MatchKit.Catalog(), setup, new WorldInputs(registry, map.Map));
        var mapSystem = world.System<MapSystem>();
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        var sites = HexGrid.Spiral(castle.Cell, 10).Where(c => mapSystem.Query.CanPlaceBuildingAt(salt.Size, c, 0)).ToList();
        bool NearShore(MapPos c) => mapSystem.NearestShoreCell(HexGrid.Step(c, 1), 4) != MapPos.None;
        var near = sites.Where(NearShore).ToList();
        var far = sites.Where(c => !NearShore(c)).ToList();
        Assert.True(far.Count > 0 && near.Count > 0, $"{sites.Count} sites, {near.Count} near the shore");
        Assert.All(far, c => Assert.False(mapSystem.Query.CanPlaceBuildingTypeAt(salt, c, 0)));
        Assert.All(near, c => Assert.True(mapSystem.Query.CanPlaceBuildingTypeAt(salt, c, 0)));
        Assert.False(world.Execute(new PlaceBuilding(entry.Id, far[0].X, far[0].Y), 0).Accepted);
        Assert.True(world.Execute(new PlaceBuilding(entry.Id, near[0].X, near[0].Y), 0).Accepted);
    }
}
