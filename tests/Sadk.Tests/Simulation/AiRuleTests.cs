using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Economy;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer players' rules of the site and the street (<c>ai.siteScore</c>, <c>ai.streetKind</c>): a mod's layer decides
/// what the computer player of MP_2P_ladybird_isle (slot 1) builds where and which streets it lays, and the match goes on
/// in step through a save and a load.
/// </summary>
public sealed class AiRuleTests
{
    const string Map = "MP_2P_ladybird_isle";

    static World? Match(params Type[] types)
    {
        if (!MatchKit.Available) return null;
        var catalog = types.Length == 0 ? MatchKit.Catalog() : MatchKit.Catalog(SimulationSource.Of("test", types));
        var registry = MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, Map);
        var world = new World(catalog, MatchKit.Setup(map), new WorldInputs(registry, map.Map));
        Assert.NotNull(world.ComputerPlayer(1));
        return world;
    }

    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    static string[] TypesOf(World world, int player) =>
        world.System<VillageSystem>().Buildings.Where(b => b.Owner == player).Select(b => b.Definition.Entry!.Key).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// With no site good for a woodcutter the computer player builds none, where the base game's builds one early; it builds
    /// its other types all the same.
    /// </summary>
    [Fact]
    public void AModsSiteScoreKeepsAComputerPlayerFromATypesSites()
    {
        if (Match() is not { } plain || Match(typeof(NoWoodcutterSites)) is not { } world) return;
        Run(plain, 1500);
        Run(world, 1500);
        Assert.Contains(TypesOf(plain, 1), k => k.StartsWith("woodCutter", StringComparison.Ordinal));
        var types = TypesOf(world, 1);
        Assert.DoesNotContain(types, k => k.StartsWith("woodCutter", StringComparison.Ordinal));
        Assert.True(types.Length > 1, string.Join(", ", types));
    }

    /// <summary>
    /// With a mod's street kind the computer player lays its land streets as upgraded streets; a save and a load go on in step.
    /// </summary>
    [Fact]
    public void AModsStreetKindIsTheKindAComputerPlayerLays()
    {
        if (Match(typeof(UpgradedAiStreets)) is not { } world) return;
        Run(world, 1500);
        var streets = world.System<StreetNetSystem>().Streets(1).ToList();
        Assert.NotEmpty(streets);
        Assert.All(streets, s => Assert.NotEqual(StreetType.Land, s.StreetType));
        Assert.Contains(streets, s => s.StreetType == StreetType.Upgraded);

        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(world.Save(world.CurrentClock), world.Registry!));
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Run(world, 300);
        Run(loaded, 300);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// The base game's building roles are the original's tests: over every tribe of the installation each finder answers the
    /// type the original's predicate finds (S 0059f580, S 0059f940, S 0059f5f0, S 0059f670, S 0059f850, S 0059f9d0,
    /// S 0059fa60, S 0059fb80, S 0059f6f0), and the mine role is <c>size</c> 8 for every building type.
    /// </summary>
    [Fact]
    public void TheBuildingRolesAreTheOriginalsTests()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var data = new AiData(registry);
        int First(TribeDef t, Func<BuildingDef, bool> p) => AiData.BuildingsOf(t).FirstOrDefault(p) is { } b ? AiData.IdOf(b) : -1;
        bool Mined(BuildingDef b, Func<AiGoodRolesDef, bool> role) =>
            EconomyTribe.Roles(data, EconomyTribe.MiningGood(data, AiData.Product(b, 0).Good)) is { } r && role(r);
        int tribes = 0;
        foreach (var e in registry.EntriesById(BaseKinds.Tribe))
        {
            if (e.Definition is not TribeDef t) continue;
            tribes++;
            Assert.Equal(First(t, b => (b.Size & 0x10) != 0), EconomyTribe.FindBuildingWithRole(data, t, AiRoleNames.Shipyard));
            Assert.Equal(First(t, b => b.Depot && !(b.Military.Casern && b.Military.TerritoryBuilding)), EconomyTribe.FindBuildingWithRole(data, t, AiRoleNames.PlainDepot));
            Assert.Equal(First(t, b => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Hunting), EconomyTribe.FindBuildingWithRole(data, t, AiRoleNames.Hunter));
            Assert.Equal(AiData.BuildingsOf(t).FirstOrDefault(b => b.Production.WorkingMode == BuildingWorkingMode.Sacrifice) is { } s ? AiData.Product(s, 0).Good : -1,
                EconomyTribe.SacrificeGood(data, t));
            Assert.Equal(First(t, b => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Mining && Mined(b, r => r.Timber)),
                EconomyTribe.FindProducerOfResource(data, t, AiRoleNames.Gatherer, AiRoleNames.Timber));
            Assert.Equal(First(t, b => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Mining && Mined(b, r => r.Stone)),
                EconomyTribe.FindProducerOfResource(data, t, AiRoleNames.Gatherer, AiRoleNames.Stone));
            Assert.Equal(First(t, b => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Fishing && Mined(b, r => r.Fish)),
                EconomyTribe.FindProducerOfResource(data, t, AiRoleNames.Fisher, AiRoleNames.Fish));
            Assert.Equal(First(t, b => EconomyTribe.Roles(data, AiData.PlantedGood(b)) is { Timber: true }), EconomyTribe.FindPlanterOf(data, t, AiRoleNames.Timber));
            foreach (var b in AiData.BuildingsOf(t)) Assert.Equal(b.Size == 8, data.HasRole(b, AiRoleNames.Mine));
            Assert.NotEqual(-1, EconomyTribe.FindBuildingWithRole(data, t, AiRoleNames.PlainDepot));
        }
        Assert.True(tribes >= 3, $"{tribes} tribes");
        Assert.Equal(registry.EntriesById(BaseKinds.Good).First(g => AiGoodRolesDef.Of(g.Definition as GoodDef) is { Ship: true }).Id,
            EconomyTribe.FirstGoodWithRole(registry, AiRoleNames.Ship));
    }

    /// <summary>
    /// A good's roles go by name: the original's four by their flags, a mod's own by <see cref="AiGoodRolesDef.Names"/>.
    /// </summary>
    [Fact]
    public void AGoodsRolesGoByName()
    {
        var roles = new AiGoodRolesDef { Stone = true };
        roles.Names.Add("hill.banner");
        Assert.True(roles.Has(AiRoleNames.Stone));
        Assert.False(roles.Has(AiRoleNames.Timber));
        Assert.True(roles.Has("hill.banner"));
        Assert.False(roles.Has("hill.flag"));
    }

    /// <summary>
    /// With a mod's building roles that name no hunter the computer player has no hunter type and builds none; a save and a
    /// load go on in step.
    /// </summary>
    [Fact]
    public void AModsBuildingRoleIsTheRoleAComputerPlayerFindsByIt()
    {
        if (Match(typeof(NoAiHunters)) is not { } world) return;
        Run(world, 1500);
        var ai = world.ComputerPlayer(1)!;
        Assert.Equal(-1, ai.Construction.Hunter.HunterType);
        Assert.DoesNotContain(world.System<VillageSystem>().Buildings, b => b.Owner == 1 && b.Definition.Production.WorkingMode == BuildingWorkingMode.Hunting);
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(world.Save(world.CurrentClock), world.Registry!));
        Assert.Equal(-1, loaded.ComputerPlayer(1)!.Construction.Hunter.HunterType);
        Run(world, 300);
        Run(loaded, 300);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }
}
