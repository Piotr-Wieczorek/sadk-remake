using Core.Game;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The military's and the sacrifices' sections of a save (save-format.md §3.3 items 6 and 12; military.md §7,
/// quests-sacrifices-stats.md §7) on MP_2P_steinfjord: saved during a fight and during a running sacrifice and research, loaded
/// and saved again, each section gives the same bytes; the loaded fights, groups and projectiles answer their lookups by id, and
/// the sacrifices' state (with the modifier tables the load rebuilds) equals the saving world's.
/// </summary>
public sealed class MilitarySacrificeSaveTests(ITestOutputHelper output)
{
    static byte[] Section(World world, string id)
    {
        var w = new SaveWriter();
        ((ISaveSection)world.SystemById(id)!).Save(w);
        return w.ToArray();
    }

    static uint StateOf(World world, string id) => world.ComputeStateHashes().Single(s => s.Id == id).Hash;

    World Reload(byte[] bytes, SimulationCatalog catalog)
    {
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        foreach (var w in loaded.BuildWarnings.Take(10)) output.WriteLine($"warning: {w}");
        return loaded;
    }

    [Heavy]
    [Fact]
    public void AFightSavedAndLoadedSavesToTheSameBytes()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var host = MatchKit.Host(world);
        var military = world.System<MilitarySystem>();
        int fightTick = -1;
        while (world.Tick < 2600)
        {
            // the attack session of the remake's measurements (SaveLoadTests.Attack): a guard house, its street, the attack
            if (world.Tick == 0) host.Submit(new PlaceBuilding(317093379, 52, 56), force: true);
            if (world.Tick == 1)
            {
                host.Submit(new StartStreet(52, 55, false), force: true);
                host.Submit(new ExtendStreet(46, 55), force: true);
            }
            if (world.Tick == 1400) host.Submit(new StartAttack(69627, 1f), force: true);
            host.Step(1);
            if (world.Tick > 1500 && military.Fights.Count > 0 && military.Groups.Count > 0)
            {
                fightTick = world.Tick;
                break;
            }
        }
        Assert.True(fightTick > 0, "no fight with groups");
        var loaded = Reload(host.Save(), catalog);
        var m = loaded.System<MilitarySystem>();
        output.WriteLine($"tick {fightTick}: {m.Fights.Count} fights, {m.Groups.Count} groups, {m.Projectiles.Count} projectiles");
        Assert.Equal(Section(world, "core.game.military"), Section(loaded, "core.game.military"));
        Assert.Equal(military.Fights.Count, m.Fights.Count);
        foreach (var f in m.Fights) Assert.Same(f, m.FightController.FightById(f.Id));
        foreach (var g in m.Groups)
        {
            Assert.Same(g, m.FightController.GroupById(g.Id));
            Assert.Contains(g, g.Fight.Groups[g.Side]);
        }
        foreach (var p in m.Projectiles) Assert.Same(p, m.ProjectileList.ProjectileById(p.Id));
    }

    [Fact]
    public void ARunningSacrificeAndResearchSaveAndLoad()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var sacrifices = world.System<SacrificeSystem>();
        var flame = PlaceFlame(world, 0);
        var second = PlaceFlame(world, 0);
        var run = world.Registry!.Entries(BaseKinds.Sacrifice).First(e => e.Definition is SacrificeDef { ResearchDuration: <= 0, Duration: > 400 } d
            && d.Effects.Any(x => (int)x.Type < SacrificeModifierSet.BaseCount));
        var research = world.Registry!.Entries(BaseKinds.Sacrifice).First(e => e.Definition is SacrificeDef { ResearchDuration: > 400 });
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, run.OriginalId!.Value), 0).Accepted);
        flame.Requests.ClearAll();
        foreach (var cost in ((SacrificeDef)run.Definition).Costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        Assert.True(world.Execute(new StartSacrificeResearch(second.Id.Value, research.OriginalId!.Value), 0).Accepted);
        for (int i = 0; i < 60; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        Assert.Single(sacrifices.PlayerData(0).Sacrifices);
        Assert.True(sacrifices.PlayerData(0).Research.Running);
        var loaded = Reload(world.Save(world.CurrentClock), catalog);
        output.WriteLine($"tick {world.Tick}: {run.Key} running, {research.Key} researched");
        Assert.Equal(Section(world, "core.game.sacrifices"), Section(loaded, "core.game.sacrifices"));
        Assert.Equal(StateOf(world, "core.game.sacrifices"), StateOf(loaded, "core.game.sacrifices"));
        Assert.Equal(StateOf(world, "core.game.military"), StateOf(loaded, "core.game.military"));
    }

    internal static Building PlaceFlame(World world, int player)
    {
        var type = world.Registry!.Get(BaseKinds.Building, "sacrificeOlympicFlame");
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == player);
        var map = world.System<MapSystem>();
        bool Free(MapPos c) => HexGrid.Distance(c, castle.Cell) >= 4 && map.InMap(c) && map.TerritoryAt(c) == player
            && HexGrid.Spiral(c, 2).All(n => map.InMap(n) && map.TerritoryAt(n) == player
                && !map.HasBits(n, GridBits.Blocked | GridBits.Building | GridBits.Water)
                && !map.ObjectAt(n, CellLayer.Flag).IsValid && !map.ObjectAt(n, CellLayer.Street).IsValid)
            && !map.ObjectAt(HexGrid.Step(c, 1), CellLayer.Flag).IsValid;
        var spiral = HexGrid.Spiral(castle.Cell, 16).ToList();
        var cell = spiral.FirstOrDefault(c => map.Query.CanPlaceBuildingTypeAt((BuildingDef)type.Definition, c, player), MapPos.None);
        if (cell.IsNone) cell = spiral.FirstOrDefault(Free, MapPos.None);
        return village.PlaceBuilding(world.System<PlayerTable>()[player], type, cell);
    }
}
