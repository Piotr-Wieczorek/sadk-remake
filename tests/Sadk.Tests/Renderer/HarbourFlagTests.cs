using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Rendering.Objects;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The harbour flag of the map objects (<see cref="SimulationObjects"/>): a flag is drawn as the harbour flag exactly while the
/// world says it serves a harbour (<see cref="IFlagView.Harbour"/>), from the tick records alone (<see cref="HarbourLinked"/>):
/// in the record that places it, after its harbour's flag went, and in a loaded save's build record. MP_6P_ship_ahoi, whose
/// harbours in a player's territory get their flags on tick 0.
/// </summary>
public sealed class HarbourFlagTests
{
    // a record's events as the feeds hand them over: the harbour links noted first, then every event in order
    static void Take(World world, SimulationObjects objects)
    {
        var events = world.TakeEvents().ToArray();
        objects.Note(events);
        foreach (var e in events) objects.Apply(e);
    }

    static void Step(World world, SimulationObjects objects)
    {
        world.BeginTick();
        world.UpdateSystems();
        world.AnnounceRenderInputs();
        Take(world, objects);
    }

    // every flag of the world is drawn, as the harbour flag exactly when it serves a harbour; returns (flags, harbour flags)
    static (int Flags, int Harbour) Compare(World world, SimulationObjects objects)
    {
        var drawn = objects.Current.Where(r => r.List is MapObjectList.Flag or MapObjectList.HarborFlag).ToDictionary(r => r.Id.Entity, r => r.List);
        int flags = 0, harbour = 0;
        foreach (var f in world.System<StreetNetSystem>().Flags)
        {
            IFlagView view = f;
            Assert.True(drawn.TryGetValue(f.Id.Value, out var list), $"tick {world.Tick}: flag {f.Id} at {f.Cell} is not drawn");
            Assert.True((list == MapObjectList.HarborFlag) == view.Harbour.IsValid,
                $"tick {world.Tick}: flag {f.Id} at {f.Cell} is drawn as {list}, its harbour is {view.Harbour}");
            flags++;
            if (view.Harbour.IsValid) harbour++;
        }
        Assert.Equal(flags, drawn.Count);
        return (flags, harbour);
    }

    [Fact]
    public void AFlagIsTheHarbourFlagWhileItServesAHarbourAndAfterALoad()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var objects = new SimulationObjects();
        Take(world, objects);
        Compare(world, objects);
        for (int t = 0; t < 40; t++)
        {
            Step(world, objects);
            Compare(world, objects);
        }
        var (flags, harbour) = Compare(world, objects);
        Assert.True(harbour > 0 && harbour < flags, $"{harbour} harbour flags of {flags}");

        // a harbour's flag goes (its link ends with it) and a new flag is placed on the cell: the harbour flag again
        var net = world.System<StreetNetSystem>();
        var navy = world.System<NavySystem>();
        var linked = navy.Harbours.First(h => h.Flag.IsValid);
        var old = net.FlagById(linked.Flag)!;
        var (cell, owner) = (old.Cell, old.Owner);
        net.RemoveFlag(old.Id);
        Take(world, objects);
        Assert.False(linked.Flag.IsValid);
        Assert.Equal(harbour - 1, Compare(world, objects).Harbour);
        net.LogicPlaceFlag(owner, cell);
        Take(world, objects);
        Assert.True(linked.Flag.IsValid);
        Assert.Equal(harbour, Compare(world, objects).Harbour);

        // the save's world: the same flags from the build's record, with no event of the running match
        var bytes = world.Save(world.StartClock);
        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        var after = new SimulationObjects();
        Take(loaded, after);
        Assert.Equal((flags, harbour), Compare(loaded, after));
    }
}
