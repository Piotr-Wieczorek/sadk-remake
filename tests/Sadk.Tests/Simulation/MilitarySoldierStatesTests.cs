using Core.Game.Military;
using Core.Game.Settlers;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The piece <c>military.soldierJobs</c> (<see cref="ISoldierStateMachine"/>, docs/remake/mod-api.md api-30): core.game's alone
/// runs the original's switch of <c>Soldier::Update</c> S 006594a0 directly (no state table); a mod's layer gets the match's
/// table with every base state and its own, its state is entered from a base state's handler, kept by a save, and left again.
/// </summary>
public sealed class MilitarySoldierStatesTests(ITestOutputHelper output)
{
    [Fact]
    public void CoreGameRunsTheSwitchDirectlyAndAModsLayerGetsTheTable()
    {
        var core = SimKit.Catalog(SimKit.CoreGame);
        var (only, implementation) = Assert.Single(core.Named.Registry(MilitaryNames.SoldierJobsRegistry)!.Entries);
        Assert.Equal((MilitaryNames.SoldierJobs, typeof(SoldierStateMachine)), (only, implementation.Type));
        Assert.Null(core.Named.Record);
        var military = new World(core, new MatchSetup { Players = new[] { 0, 1 } }).System<MilitarySystem>();
        Assert.IsType<SoldierStateMachine>(military.SoldierStates);
        Assert.Null(military.SoldierJobs.StateTable);

        var modded = SimKit.Catalog(SimKit.CoreGame, MilitaryFightTacticsTests.Mod(typeof(ResterSoldiers), typeof(SoldierStatesProbe)));
        Assert.Empty(modded.Diagnostics.Errors);
        var withMod = new World(modded, new MatchSetup { Players = new[] { 0, 1 } }).System<MilitarySystem>();
        Assert.IsType<ResterSoldiers>(withMod.SoldierStates);
        var table = withMod.SoldierJobs.StateTable!;
        Assert.Equal(new[] { 1, 4, 7, 0xc, 0xd, 0xe, 0xf, 0x11, 0x21, 0x26 }.Concat(Enumerable.Range(0x28, 0x10).Where(s => s != 0x35)).Append(ResterSoldiers.Resting.Id),
            table.States);
    }

    [Fact]
    public void AModsCodePairsTwoSoldiersAndDissolvesThePairThroughTheGarrisons()
    {
        // the garrisons' opened links: MilitaryLink_LinkSoldierPair S 0053d270, MilitaryLink_UnlinkSoldierPair S 0053d290,
        // Soldier::UnlinkOrderAndPairing S 006588d0; the stored soldiers of a building's stock
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var garrisons = world.System<MilitarySystem>().Garrisons;
        var castle = world.System<Core.Game.Village.VillageSystem>().Buildings.First(b => b.Owner == 0);
        var good = world.Registry!.Get(Sadk.Engine.Content.BaseKinds.Good, "good_soldierHalberd0");
        var settlers = world.System<SettlerSystem>();
        var a = Assert.IsAssignableFrom<Soldier>(settlers.CreateSettler(0, castle.Entrance, good, false));
        var b = Assert.IsAssignableFrom<Soldier>(settlers.CreateSettler(0, castle.Entrance, good, false));
        Garrisons.LinkPair(a, b);
        Assert.Equal((b.Id, a.Id), (a.PairedSoldier, b.PairedSoldier));
        garrisons.UnlinkPair(a, b);
        Assert.Equal((EntityId.None, EntityId.None), (a.PairedSoldier, b.PairedSoldier));
        Garrisons.LinkPair(a, b);
        garrisons.UnlinkOrderAndPairing(a);
        Assert.False(a.PairedSoldier.IsValid || b.PairedSoldier.IsValid);
        int before = Garrisons.StoredSoldiers(castle);
        castle.OutputStock.AddEntry(good, 2);
        Assert.Equal(before + 2, Garrisons.StoredSoldiers(castle));
    }

    [Heavy]
    [Fact]
    public void AModsStateIsEnteredKeptBySavesAndLeft()
    {
        if (MilitaryFightTacticsTests.Garrisoned(typeof(ResterSoldiers), typeof(SoldierStatesProbe)) is not { } scene) return;
        var (world, _, own) = scene;
        var military = world.System<MilitarySystem>();
        var probe = world.System<SoldierStatesProbe>();
        Assert.True(probe.InBuildingTicks > 0);
        void Step(World w)
        {
            w.BeginTick();
            w.UpdateSystems();
            w.TakeEvents();
        }
        // the soldiers in their buildings (a guard house may be sending one out to an exchange)
        var garrison = own.SelectMany(b => military.Garrisons.GarrisonOf(b)).Where(s => s.State == MilitarySystem.States.InBuilding).ToList();
        Assert.NotEmpty(garrison);
        probe.Rest = true;
        for (int i = 0; i < 20; i++) Step(world);
        // the garrison's upkeep may still send one out (an exchange starts outside the state machine)
        var resting = garrison.Where(s => s.State == ResterSoldiers.Resting.Id).ToList();
        output.WriteLine($"resting {resting.Count} of {garrison.Count}: {string.Join(", ", garrison.Select(s => $"{s.Id} {s.State:x}"))}");
        Assert.True(resting.Count >= garrison.Count - 1 && resting.Count > 0);
        Assert.True(probe.RestingTicks > 0);

        // a save keeps the mod's state; the loaded match runs on in step
        var save = world.Save(world.CurrentClock);
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(save, world.Registry!));
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(save, loaded.Save(loaded.CurrentClock));
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        var again = loaded.System<MilitarySystem>();
        Assert.All(resting, s => Assert.Equal(ResterSoldiers.Resting.Id, again.SoldierById(s.Id)!.State));
        loaded.System<SoldierStatesProbe>().Rest = true;
        for (int i = 0; i < 50; i++)
        {
            Step(world);
            Step(loaded);
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }

        // without the rest, back in the building
        probe.Rest = false;
        for (int i = 0; i < 5; i++) Step(world);
        Assert.All(resting, s => Assert.Equal(MilitarySystem.States.InBuilding, s.State));
        Assert.DoesNotContain(own.SelectMany(b => military.Garrisons.GarrisonOf(b)), s => s.State == ResterSoldiers.Resting.Id);
        output.WriteLine($"{garrison.Count} soldiers; resting ticks {probe.RestingTicks}, in-building ticks {probe.InBuildingTicks}");
    }
}
