using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The settlers' save section (settlers-jobs.md §7): a running match with a woodcutter's hut under construction and at work,
/// saved and loaded again, gives the settler system the same state hash and the same section bytes when saved again, whatever
/// the other sections do, and announces every settler once with <see cref="AddReason.Loaded"/> in list order.
/// </summary>
public sealed class SettlerSaveTests
{
    const string Woodcutter = """
        0 core.game.placebuilding {"Type": 1519546275, "X": 46, "Y": 60}
        1 core.game.startstreet {"X": 46, "Y": 59, "Water": false}
        1 core.game.extendstreet {"X": 46, "Y": 55}
        """;

    const string Attack = """
        0 core.game.placebuilding {"Type": 317093379, "X": 52, "Y": 56}
        1 core.game.startstreet {"X": 52, "Y": 55, "Water": false}
        1 core.game.extendstreet {"X": 46, "Y": 55}
        1400 core.game.attack {"Building": 69627, "Fraction": 1.0}
        """;

    [Heavy]
    [Fact]
    public void TheSettlerSectionRoundTrips() => RoundTrip(Woodcutter, 300, 700, 1100, 1700, 2600);

    /// <summary>
    /// Soldiers in the guard house and on their way to the attacked castle (before a fight exists, whose objects are the
    /// military's).
    /// </summary>
    [Heavy]
    [Fact]
    public void TheSoldiersRoundTrip() => RoundTrip(Attack, 1300, 1405, 1420);

    static void RoundTrip(string script, params int[] ticks)
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var commands = Parse(script, catalog);
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var host = MatchKit.Host(world);
        int next = 0;
        foreach (int stop in ticks)
        {
            while (world.Tick < stop)
            {
                while (next < commands.Count && commands[next].Tick <= world.Tick) host.Submit(commands[next++].Command, force: true);
                host.Step(1);
            }
            var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(host.Save(), MatchKit.Registry));
            var settlers = world.System<SettlerSystem>();
            Assert.True(settlers.Count > 0, "no settler to compare");
            var before = world.ComputeStateHashes().ToDictionary(p => p.Id, p => p.Hash);
            var after = loaded.ComputeStateHashes().ToDictionary(p => p.Id, p => p.Hash);
            Assert.True(before["core.game.settlers"] == after["core.game.settlers"], $"tick {stop}: the settlers' state hash differs after the load");
            Assert.Equal(SectionBytes(world), SectionBytes(loaded));
            var added = loaded.TakeEvents().OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Settler).ToList();
            Assert.All(added, e => Assert.Equal(AddReason.Loaded, e.Reason));
            Assert.Equal(settlers.All.Select(s => s.Id), added.Select(e => e.Id));
        }
    }

    static byte[] SectionBytes(World world)
    {
        var w = new SaveWriter();
        ((ISaveSection)world.System<SettlerSystem>()).Save(w);
        return w.ToArray();
    }

    static List<(int Tick, IGameCommand Command)> Parse(string script, SimulationCatalog catalog)
    {
        var json = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var result = new List<(int, IGameCommand)>();
        foreach (var raw in script.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            Assert.True(catalog.Commands.TryGet(parts[1], out var type), parts[1]);
            result.Add((int.Parse(parts[0]), (IGameCommand)System.Text.Json.JsonSerializer.Deserialize(parts.Length > 2 ? parts[2] : "{}", type.Type, json)!));
        }
        return result;
    }
}
