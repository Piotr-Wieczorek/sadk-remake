using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The buildings' state the original does not save (<see cref="VillageRemakeStateSystem"/>) on MP_2P_steinfjord: it rides in
/// the remake's extension, so the logic part (the original's <c>VillageBuilding</c> records) does not change with it, and a
/// loaded world has the saved values.
/// </summary>
public sealed class BuildingRemakeSaveTests
{
    [Fact]
    public void TheRegenerationTickAndTheSacrificeTargetRoundTripOutsideTheOriginalsRecord()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var flame = MilitarySacrificeSaveTests.PlaceFlame(world, 0);
        var sacrifices = world.System<SacrificeSystem>();
        for (int i = 0; i < 30; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);

        var plain = world.Save(world.CurrentClock);
        var plainSection = Section(world);
        // the regeneration tick has no command (a damaged building's hit points step sets it); its setter is the simulation's
        typeof(Building).GetProperty(nameof(Building.LastRegenTick))!.SetValue(castle, world.Tick - 7);
        sacrifices.SetTarget(flame, 1);
        var targeted = world.Save(world.CurrentClock);
        int logic = SaveGame.Parse(plain, MatchKit.Registry).RemakeOffset;
        Assert.Equal(logic, SaveGame.Parse(targeted, MatchKit.Registry).RemakeOffset);
        Assert.True(plain.AsSpan(0, logic).SequenceEqual(targeted.AsSpan(0, logic)), "the logic part holds the remake's state");
        Assert.NotEqual(plainSection, Section(world));

        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(targeted, MatchKit.Registry));
        var loadedVillage = loaded.System<VillageSystem>();
        Assert.Equal(village.Buildings.Count, loadedVillage.Buildings.Count);
        foreach (var b in village.Buildings)
        {
            var l = loadedVillage.ById(b.Id)!;
            Assert.Equal(b.LastRegenTick, l.LastRegenTick);
            Assert.Equal(b.Sacrifice.FreeTicket, l.Sacrifice.FreeTicket);
            Assert.Equal(b.Sacrifice.TargetPlayer, l.Sacrifice.TargetPlayer);
        }
        Assert.Equal(world.Tick - 7, loadedVillage.ById(castle.Id)!.LastRegenTick);
        Assert.Equal(1, loadedVillage.ById(flame.Id)!.Sacrifice.TargetPlayer);
        Assert.Equal(Section(world), Section(loaded));
    }

    static byte[] Section(World world)
    {
        var w = new SaveWriter();
        ((ISaveSection)world.SystemById(VillageRemakeStateSystem.SystemId)!).Save(w);
        return w.ToArray();
    }
}
