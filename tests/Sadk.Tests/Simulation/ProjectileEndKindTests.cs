using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The projectile ends as a kind (<see cref="IProjectileEnd"/>, docs/remake/mods.md §14.6): the base game's three are the
/// original's target kinds 0..2 of <c>MilitaryProjectile::Update</c> S 00572fa0; a kind no end has lands as a position; a mod's
/// end lands its projectiles its own way, and a projectile in the air with it is saved and loaded with its kind.
/// </summary>
public sealed class ProjectileEndKindTests
{
    static List<SimEvent> Run(World world, int ticks)
    {
        var events = new List<SimEvent>();
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            events.AddRange(world.TakeEvents());
        }
        return events;
    }

    [Fact]
    public void TheBaseEndsAreTheOriginalsThreeKinds()
    {
        var world = new World(SimKit.Catalog(SimKit.CoreGame), new MatchSetup { Players = new[] { 0, 1 } });
        var military = world.System<MilitarySystem>();
        Assert.Equal(new[] { 0, 1, 2 }, military.ProjectileEnds.Select(e => e.Id));
        Assert.Equal(new[] { typeof(CoreGameSettlerEnd), typeof(CoreGameBuildingEnd), typeof(CoreGamePositionEnd) },
            military.ProjectileEnds.Select(e => e.GetType()));
        // the original's else: a kind no end has is a position
        Assert.IsType<CoreGamePositionEnd>(military.ProjectileEndOf(7));
        Assert.IsType<CoreGamePositionEnd>(military.ProjectileEndOf(-1));
        Assert.Equal(1, military.ProjectileEndId(ProjectileEndNames.Building));
        Assert.Null(military.ProjectileEndId("test.none"));
    }

    [Fact]
    public void AModsEndLandsItsProjectilesAndSurvivesASave()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.MarkingEnd)));
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var military = world.System<MilitarySystem>();
        Assert.Equal(new[] { 0, 1, 2, 5 }, military.ProjectileEnds.Select(e => e.Id));
        var castle = world.System<VillageSystem>().DepotBuildings.First(b => b.Owner == 0);
        var cell = HexGrid.Step(HexGrid.Step(castle.Cell, 0), 0);
        var p = military.ProjectileList.ShootAt(castle, cell, 42, ProjectileType.Arrow, SimTestTypes.MarkingEnd.Name);
        Assert.Equal((5, cell, 1), (p.Target.Kind, p.Target.Cell, p.Source.Kind));
        Assert.Throws<ArgumentException>(() => military.ProjectileList.ShootAt(castle, cell, 1, ProjectileType.Arrow, "test.none"));
        Assert.True(p.FlightTicks > 1, $"flight {p.FlightTicks}");

        Run(world, 1);
        var save = world.Save(world.CurrentClock);
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry));
        Assert.Equal(save, loaded.Save(loaded.CurrentClock));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());

        var events = Run(world, p.FlightTicks);
        Run(loaded, p.FlightTicks);
        var landed = Assert.Single(SimTestTypes.MarkingEnd.Of(world));
        Assert.Equal((cell, 42), (landed.Cell, landed.Damage));
        Assert.Equal(landed, Assert.Single(SimTestTypes.MarkingEnd.Of(loaded)));
        Assert.Contains(events, e => e is ProjectileEnded { Hit: true } ended && ended.Id == p.Id);
        Assert.Null(military.ProjectileList.ProjectileById(p.Id));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
    }

    /// <summary>
    /// A mod's end aimed at a soldier and at a building: the target knows the projectile while it flies (the soldier's and the
    /// building's incoming projectiles), through a save and a load; the end lands it on its target and the target forgets it.
    /// A building removed before the landing leaves the projectile its anchor and its end; a base end's name is refused.
    /// </summary>
    [Fact]
    public void AModsEndFliesAtASettlerOrABuildingAndLandsWhereItsTargetStood()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.MarkingEnd)));
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var military = world.System<MilitarySystem>();
        var village = world.System<VillageSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var enemy = village.DepotBuildings.First(b => b.Owner == 1);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(e => e.Definition is GoodDef { SettlerType: SettlerType.Soldier });
        var soldier = (Core.Game.Settlers.Soldier)world.System<Core.Game.Settlers.SettlerSystem>().CreateSettler(1, HexGrid.Step(enemy.Cell, 1), good, false)!;
        var tower = SacrificeTests.PlaceFlame(world, 1);

        var atSoldier = castle.ShootAt(soldier, 7, ProjectileType.Arrow, SimTestTypes.MarkingEnd.Name);
        Assert.Equal((5, soldier.Id, soldier.Cell, 1), (atSoldier.Target.Kind, atSoldier.Target.Settler, atSoldier.Target.Cell, atSoldier.Target.Player));
        Assert.Contains(atSoldier, soldier.IncomingProjectiles);
        var atTower = castle.ShootAt(tower, 9, ProjectileType.Arrow, SimTestTypes.MarkingEnd.Name);
        Assert.Equal((5, tower.Id, tower.Cell), (atTower.Target.Kind, atTower.Target.Building, atTower.Target.Cell));
        Assert.Contains(atTower.Id, tower.IncomingProjectiles);
        Assert.Throws<ArgumentException>(() => castle.ShootAt(soldier, 1, ProjectileType.Arrow, ProjectileEndNames.Settler));

        Run(world, 1);
        var save = world.Save(world.CurrentClock);
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry));
        Assert.Equal(save, loaded.Save(loaded.CurrentClock));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());

        // the tower goes before its projectile lands: the projectile keeps its end and the tower's anchor
        foreach (var w in new[] { world, loaded })
        {
            var v = w.System<VillageSystem>();
            v.RemoveBuilding(v.ById(tower.Id)!, false);
            var flying = w.System<MilitarySystem>().ProjectileList.ProjectileById(atTower.Id)!;
            Assert.Equal((5, EntityId.None, tower.Cell), (flying.Target.Kind, flying.Target.Building, flying.Target.Cell));
        }
        Run(world, Math.Max(atSoldier.FlightTicks, atTower.FlightTicks));
        Run(loaded, Math.Max(atSoldier.FlightTicks, atTower.FlightTicks));
        var landed = SimTestTypes.MarkingEnd.Of(world);
        Assert.Contains(landed, l => l.Target == soldier.Id && l.Damage == 7);
        Assert.Contains(landed, l => l.Target == EntityId.None && l.Cell == tower.Cell && l.Damage == 9);
        Assert.Equal(landed, SimTestTypes.MarkingEnd.Of(loaded));
        Assert.DoesNotContain(atSoldier, soldier.IncomingProjectiles);
        Assert.Null(military.ProjectileList.ProjectileById(atSoldier.Id));
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
    }
}
