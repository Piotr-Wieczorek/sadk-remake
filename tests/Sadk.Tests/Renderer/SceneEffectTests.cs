using System.Xml.Linq;
using Core.Game.Rendering.Particles;
using Core.Game.Village.Kernels;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Sadk.Tests.Simulation.Kernels;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The scene's effects without a scene tree (sadk-resurrected docs/sim/particles.md §3.13): the effect movies of
/// <c>effectMovies.xml</c> as the original reads them, their keyframe timing (<c>EffectMovieElement::Update</c> S 006c6c80),
/// the back-dating of a sacrifice building's movie (S 006ace00), and the building buffs of <c>Building::Update</c> S 006abcf0.
/// </summary>
public sealed class SceneEffectTests
{
    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    // ── the movies ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheShippedMoviesAreReadAsTheOriginalNamesThem()
    {
        var doc = Converted(EffectMovies.File);
        if (doc is null) return;
        var movies = EffectMovies.Parse(doc);
        // 7 movies with 13 keyframes (rendering.md §6)
        Assert.Equal(new[] { "carrierSpeedGfx", "darkClouds", "darkCloudsShip", "explore", "heal", "sacrificeResearchGfx", "sacrificeWaitForGoodsGfx" },
            movies.All.Select(m => m.Name));
        Assert.Equal(13, movies.All.Sum(m => m.Keyframes.Count));
        // the sacrifice movie every definition names (sf_setGfxName "carrierSpeedGfx"): fire at once, smoke after 1 s,
        // sparkles after 2 s, all at the Sacrifice bone and endless; the two sounds have durations
        var sacrifice = movies.Get("carrierSpeedGfx")!;
        Assert.Equal(new (float, float, string?, string?)[]
        {
            (0, 0, "Sacrifice", "SacrificeFire"), (0, 1.2f, "Sacrifice", null), (1, 0, "Sacrifice", "SacrificeBlackSmoke"),
            (1, 3.01f, "Sacrifice", null), (2, 0, "Sacrifice", "SacrificeFireSparkles"),
        }, sacrifice.Keyframes.Select(k => (k.Start, k.Duration, k.Link, k.Particles)));
        Assert.Equal("sacrificefire loop", sacrifice.Keyframes[2].Sound);
        // the buff movies (sf_setBuffGfxName): heal on the soldier's spine, explore at the building's root, the ship's clouds
        // with no link
        Assert.Equal(("Healed", "Bip01 Spine", 10f), Fx(movies, "heal"));
        Assert.Equal(("Explore", "root", 10f), Fx(movies, "explore"));
        Assert.Equal(("DestroyShip", (string?)null, 10f), Fx(movies, "darkCloudsShip"));
        Assert.Equal(("SacrificeOrder", "Sacrifice", 0f), Fx(movies, SceneEffects.WaitForGoodsMovie));
        Assert.Equal("SacrificeResearchFire", movies.Get(SceneEffects.ResearchMovie)!.Keyframes.Single(k => k.Particles is not null).Particles);
        // the lookup is exact (FindEffectMovieByName S 006858b0 compares bytes and length)
        Assert.Null(movies.Get("Heal"));
        Assert.Null(movies.Get("unknown"));
    }

    static (string?, string?, float) Fx(EffectMovies m, string name) =>
        m.Get(name)!.Keyframes.Single() is var k ? (k.Particles, k.Link, k.Duration) : default;

    [Fact]
    public void AMovieIsReadWithMissingValuesAsZeroAndKeepsTheFirstOfAName()
    {
        var movies = EffectMovies.Parse(XDocument.Parse("""
            <EffectMovies>
              <EffectMovie name="a"><FX start="0.5" particles="Fire" link="Sacrifice"/><FX sound="x"/></EffectMovie>
              <EffectMovie name="a"><FX particles="Smoke"/></EffectMovie>
              <EffectMovie name="empty"/>
            </EffectMovies>
            """));
        Assert.Equal(3, movies.All.Count);
        Assert.Equal(new EffectMovieFx(0.5f, 0, "Sacrifice", "Fire", null), movies.Get("a")!.Keyframes[0]);
        Assert.Equal(new EffectMovieFx(0, 0, null, null, "x"), movies.Get("a")!.Keyframes[1]);
        Assert.Null(movies.Get("empty"));                                  // no keyframes: AddEffect adds nothing
    }

    [Fact]
    public void AKeyframeStartsAtItsTimeAndEndsAfterItsDuration()
    {
        var timed = new EffectMovieFx(1, 3.01f, "Sacrifice", "X", null);
        var endless = new EffectMovieFx(2, 0, "Sacrifice", "Y", null);
        Assert.Equal(MovieFxStep.None, EffectMovieTiming.Step(timed, MovieFxState.Waiting, 0.99f));
        Assert.Equal(MovieFxStep.Start, EffectMovieTiming.Step(timed, MovieFxState.Waiting, 1f));       // start <= elapsed
        Assert.Equal(MovieFxStep.None, EffectMovieTiming.Step(timed, MovieFxState.Running, 4f));
        Assert.Equal(MovieFxStep.Stop, EffectMovieTiming.Step(timed, MovieFxState.Running, 4.01f));     // start + duration <= elapsed
        Assert.Equal(MovieFxStep.Remove, EffectMovieTiming.Step(timed, MovieFxState.Stopped, 9f));
        Assert.Equal(MovieFxStep.None, EffectMovieTiming.Step(endless, MovieFxState.Running, 1e6f));    // no duration: never ends
        // a movie started back-dated skips a keyframe already past its end, without starting it
        Assert.Equal(MovieFxStep.Stop, EffectMovieTiming.Step(timed, MovieFxState.Waiting, 5f));
        Assert.Equal(MovieFxStep.Start, EffectMovieTiming.Step(endless, MovieFxState.Waiting, 5f));
    }

    [Fact]
    public void ASacrificeMovieIsBackDatedByTheTicksAlreadyRun()
    {
        // StartSacrificeEffect: (remaining, duration) → duration − remaining ticks before now
        Assert.Equal(100.0, EffectMovieTiming.StartTime(100, 6000, 6000, 0.1), 6);
        Assert.Equal(100.0 - 25 * 0.1, EffectMovieTiming.StartTime(100, 5975, 6000, 0.1), 5);
        // StartResearchEffect: (researchDuration − startTick, researchDuration) → back-dated by the start tick itself
        Assert.Equal(1000.0 - 4321 * 0.1, EffectMovieTiming.StartTime(1000, 9000 - 4321, 9000, 0.1), 3);
        // the wait-for-goods movie starts now
        Assert.Equal(7.0, EffectMovieTiming.StartTime(7, 0, 0, 0.1));
    }

    // ── the building buffs ────────────────────────────────────────────────────────────────────────────────────────

    static readonly Lazy<SimulationCatalog> CoreGame = new(() => Sadk.Tests.Simulation.SimKit.Catalog(Sadk.Tests.Simulation.SimKit.CoreGame));

    // a base game's buff (BuildingBuffNames)
    static IBuildingBuff Buff(string name) =>
        CoreGame.Value.Named.TryGet<IBuildingBuff>(BuildingBuffNames.Registry, name, out var buff) ? buff : throw new KeyNotFoundException(name);

    static BuffInputs Table(float[]? effective = null, int[]? flags = null, bool military = false, IProductAmountRule? rule = null)
    {
        var e = effective ?? Enumerable.Repeat(1f, 15).ToArray();
        var f = flags ?? new int[15];
        return new BuffInputs(Core.Game.Sacrifices.SacrificeModifierSet.Resolve(CoreGame.Value.Named), t => e[t], t => f[t], military, 0, rule);
    }

    // a mod's rule that never doubles a product
    sealed class NoDoubling : IProductAmountRule
    {
        public int Amount(in ProductAmountQuery query) => query.Amount;
    }

    [Fact]
    public void AMineSparklesWhileItsMinersNeedNoFood()
    {
        var c = new KernelContent();
        Assert.Equal(false, Buff(BuildingBuffNames.MinersFed).Runs(c.CoalMine, Sadk.Tests.Simulation.SimKit.WorkOf(c.CoalMine), Table()));
        var flags = new int[15];
        flags[7] = 1;                                                       // MinersNeedFood: flags[7] != 1
        Assert.Equal(true, Buff(BuildingBuffNames.MinersFed).Runs(c.CoalMine, Sadk.Tests.Simulation.SimKit.WorkOf(c.CoalMine), Table(flags: flags)));
        flags[7] = 2;
        Assert.Equal(false, Buff(BuildingBuffNames.MinersFed).Runs(c.CoalMine, Sadk.Tests.Simulation.SimKit.WorkOf(c.CoalMine), Table(flags: flags)));
        Assert.Null(Buff(BuildingBuffNames.MinersFed).Runs(c.Bakery, Sadk.Tests.Simulation.SimKit.WorkOf(c.Bakery), Table(flags: flags)));   // not size 8
        Assert.Equal("ShipSpeedUp", Buff(BuildingBuffNames.MinersFed).Effect);
    }

    [Fact]
    public void AProducerShowsItsScaledProductionTimeAndItsLongerRest()
    {
        var c = new KernelContent();
        var e = Enumerable.Repeat(1f, 15).ToArray();
        Assert.Equal(false, Buff(BuildingBuffNames.ProductionTime).Runs(c.Bakery, Sadk.Tests.Simulation.SimKit.WorkOf(c.Bakery), Table(e)));
        e[4] = 0.75f;                                                       // ProductionSpeed 75 as an own effect
        Assert.Equal(true, Buff(BuildingBuffNames.ProductionTime).Runs(c.Bakery, Sadk.Tests.Simulation.SimKit.WorkOf(c.Bakery), Table(e)));
        Assert.Equal(false, Buff(BuildingBuffNames.ProductionTime).Runs(c.Farm, Sadk.Tests.Simulation.SimKit.WorkOf(c.Farm), Table(e)));      // mode 2 is not scaled
        Assert.Null(Buff(BuildingBuffNames.ProductionTime).Runs(c.SheepBreeding, Sadk.Tests.Simulation.SimKit.WorkOf(c.SheepBreeding), Table(e)));     // no product in slot 0
        // WorkerPause 300 on an enemy: divisor 1/3, effective 3, rest × 3
        var resting = new Sadk.Engine.Content.BuildingDef();
        resting.Production.Product = c.Bakery.Production.Product;
        resting.Production.RestTime = 50;
        Assert.Equal(false, Buff(BuildingBuffNames.WorkerPause).Runs(resting, Sadk.Tests.Simulation.SimKit.WorkOf(resting), Table(e)));
        e[13] = 1f / (1f / (300 / 100f));
        Assert.Equal(true, Buff(BuildingBuffNames.WorkerPause).Runs(resting, Sadk.Tests.Simulation.SimKit.WorkOf(resting), Table(e)));
        Assert.Equal("WorkerPause", Buff(BuildingBuffNames.WorkerPause).Effect);
    }

    [Fact]
    public void AFarmShowsTheCornDoubling()
    {
        var c = new KernelContent();
        var flags = new int[15];
        Assert.Equal(false, Buff(BuildingBuffNames.Product).Runs(c.Farm, Sadk.Tests.Simulation.SimKit.WorkOf(c.Farm), Table(flags: flags)));
        flags[12] = 1;
        Assert.Equal(true, Buff(BuildingBuffNames.Product).Runs(c.Farm, Sadk.Tests.Simulation.SimKit.WorkOf(c.Farm), Table(flags: flags)));
        Assert.Null(Buff(BuildingBuffNames.Product).Runs(c.Bakery, Sadk.Tests.Simulation.SimKit.WorkOf(c.Bakery), Table(flags: flags)));       // working mode 6
    }

    /// <summary>
    /// The farm buff of an Egyptian farm (<c>egyptCorn</c>, working mode 2) follows the match's rules: core.game's
    /// <c>production.productAmount</c> doubles every farm's product under the blessing, so the buff runs (the original's literal
    /// corn test S 00661c6f never doubled it); a rule that doubles nothing shows no buff.
    /// </summary>
    [Fact]
    public void AnEgyptianFarmShowsTheDoublingByTheMatchsRules()
    {
        var c = new KernelContent();
        var farm = new Sadk.Engine.Content.BuildingDef();
        farm.Production.Product = new Sadk.Engine.Content.GoodAmount(KernelContent.R(c.EgyptCorn), 1);
        farm.Production.WorkingMode = Sadk.Engine.Content.BuildingWorkingMode.Farming;
        var flags = new int[15];
        flags[12] = 1;
        Assert.Equal(true, Buff(BuildingBuffNames.Product).Runs(farm, Sadk.Tests.Simulation.SimKit.WorkOf(farm), Table(flags: flags)));
        Assert.Equal(true, Buff(BuildingBuffNames.Product).Runs(c.Farm, Sadk.Tests.Simulation.SimKit.WorkOf(c.Farm), Table(flags: flags)));
        Assert.Equal(false, Buff(BuildingBuffNames.Product).Runs(farm, Sadk.Tests.Simulation.SimKit.WorkOf(farm), Table()));
        Assert.Equal(false, Buff(BuildingBuffNames.Product).Runs(farm, Sadk.Tests.Simulation.SimKit.WorkOf(farm), Table(flags: flags, rule: new NoDoubling())));
    }

    [Fact]
    public void AMilitaryBuildingShowsItsArmorAndItsTerritory()
    {
        var c = new KernelContent();
        var tower = c.Tower;
        var e = Enumerable.Repeat(1f, 15).ToArray();
        Assert.Null(Buff(BuildingBuffNames.Armor).Runs(tower, Sadk.Tests.Simulation.SimKit.WorkOf(tower), Table(e)));                       // not an active military building
        Assert.Equal(false, Buff(BuildingBuffNames.Armor).Runs(tower, Sadk.Tests.Simulation.SimKit.WorkOf(tower), Table(e, military: true)));
        e[11] = 4f;                                                         // BuildingArmor 400: trunc(100 / 4) = 25 < 100
        Assert.Equal(true, Buff(BuildingBuffNames.Armor).Runs(tower, Sadk.Tests.Simulation.SimKit.WorkOf(tower), Table(e, military: true)));
        e[11] = 1.005f;                                                     // trunc(99.5) = 99 < 100
        Assert.Equal(true, Buff(BuildingBuffNames.Armor).Runs(tower, Sadk.Tests.Simulation.SimKit.WorkOf(tower), Table(e, military: true)));
        e[11] = 0.5f;
        Assert.Equal(false, Buff(BuildingBuffNames.Armor).Runs(tower, Sadk.Tests.Simulation.SimKit.WorkOf(tower), Table(e, military: true)));
        Assert.Equal("BuildingArmor", Buff(BuildingBuffNames.Armor).Effect);

        Sadk.Engine.Content.BuildingDef Territorial(int range)
        {
            var d = new Sadk.Engine.Content.BuildingDef();
            d.Military.TerritoryBuilding = true;
            d.Military.TerritoryRange = range;
            return d;
        }
        var flags = new int[15];
        Assert.Null(Buff(BuildingBuffNames.Territory).Runs(tower, Sadk.Tests.Simulation.SimKit.WorkOf(tower), Table(flags: flags)));         // not a territory building
        Assert.Equal(false, Buff(BuildingBuffNames.Territory).Runs(Territorial(10), new Core.Game.Work.ProducingWork(), Table(flags: flags)));
        flags[14] = 5;                                                      // ExpandTerritory 5
        Assert.Equal(true, Buff(BuildingBuffNames.Territory).Runs(Territorial(10), new Core.Game.Work.ProducingWork(), Table(flags: flags)));
        // the bonus only counts for a range above 0
        Assert.Equal(false, Buff(BuildingBuffNames.Territory).Runs(Territorial(0), new Core.Game.Work.ProducingWork(), Table(flags: flags)));
    }
    // ── projectiles ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheProjectileTypesTakeTheirRecordsInTheOriginalsSlotOrder()
    {
        var doc = Converted(ProjectileLooks.File);
        if (doc is null) return;
        var looks = ProjectileLooks.Parse(doc);
        // AddProjectile S 006a3d90: 0 → record 1, 1 → record 0, 2 → record 3, 3 → record 2
        Assert.Equal(new[] { "Arrow", "CatapultStone", "Bolt", "SlingStone" }, Enumerable.Range(0, 4).Select(t => looks.Of(t)!.Name));
        // the stone's impact sound by its sn_setName name (LoadProjectilesXml S 006a4440: FindSoundIdByName)
        Assert.Equal(new ProjectileLook("CatapultStone", "BoulderFly", "BoulderHit", "catapult impact"), looks.Of(1));
        Assert.Equal(new ProjectileLook("Arrow", null, null), looks.Of(0));
        Assert.Null(looks.Of(4));
    }

    [Fact]
    public void AProjectileFliesItsArcToTheTargetInTheRemainingTicks()
    {
        var start = new Godot.Vector3(10, 5, -3);
        var target = new Godot.Vector3(40, 2, -43);
        var stone = ProjectileFlight.Launch(start, target, 20, 1);
        Assert.Equal(ProjectileFlight.CatapultGravity, stone.Gravity);
        Assert.Equal(2.44269013f, System.BitConverter.Int32BitsToSingle(0x401c5509));
        AssertNear(start, stone.At(0));
        AssertNear(target, stone.At(2f));                                  // 20 ticks of 0.1 s
        Assert.True(stone.At(1f).Y > (start.Y + target.Y) / 2);            // above the chord half way
        var arrow = ProjectileFlight.Launch(start, target, 10, 0);
        Assert.Equal(1.4715f, arrow.Gravity);
        AssertNear(target, arrow.At(1f));
    }

    [Fact]
    public void AProjectileAimsAtTheNearSideOfItsTargetsBox()
    {
        var box = new Godot.Aabb(new Godot.Vector3(-5, 0, -5), new Godot.Vector3(10, 8, 10));
        // from far along +x on the ground: the box's bottom centre pulled 0.3 of the width towards the launch point
        var p = ProjectileFlight.ImpactPoint(box, new Godot.Vector3(100, 0, 0));
        AssertNear(new Godot.Vector3(3, 0, 0), p);
    }

    static void AssertNear(Godot.Vector3 expected, Godot.Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 3);
        Assert.Equal(expected.Y, actual.Y, 3);
        Assert.Equal(expected.Z, actual.Z, 3);
    }
}
