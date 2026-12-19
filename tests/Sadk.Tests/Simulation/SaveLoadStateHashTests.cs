using Core.Game.MapScript;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A world loaded from a save is the saved world: every part of the state hash (<see cref="World.ComputeStateHashes"/>) of the
/// loaded world equals the uninterrupted one's at the save's tick and again after both ran on. The lockstep's check compares the
/// whole state between machines (docs/remake/multiplayer.md §6), so a value a load does not restore parts a resynced or rejoined
/// player from the host at that part's turn. Free games with their computer players and campaign maps with their scripts, saved at
/// several ticks; a difference names its part.
/// </summary>
public sealed class SaveLoadStateHashTests
{
    // a run of a map on the game's tick interval; a campaign map's cinematics are finished as soon as they start, as a player who
    // skips them
    sealed class Run(World world)
    {
        public World World = world;
        public SimHost Host = MatchKit.GameSpeedHost(world);

        public void Step(int ticks)
        {
            for (int i = 0; i < ticks; i++)
                foreach (var r in Host.Step(1).Records)
                    if (r.Events.ToArray().Any(e => e is ScriptUi { Function: "menu.startCinematic" }))
                        Assert.True(Host.Submit(new CinematicFinished(), force: true).Queued);
        }
    }

    static void AssertSame(World expected, World actual, string when)
    {
        var differ = expected.ComputeStateHashes().Zip(actual.ComputeStateHashes()).Where(z => z.First != z.Second).Select(z => z.First.Id).ToList();
        Assert.True(differ.Count == 0, $"{when}: the loaded world differs in {string.Join(", ", differ)}");
    }

    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", false)]
    [InlineData("MP_4P_icicles", false)]
    [InlineData("MP_6P_ship_ahoi", false)]
    [InlineData("sp04_hayfield", false)]
    [InlineData("C01", true)]
    [InlineData("C02", true)]
    [InlineData("C05", true)]
    public void ALoadedWorldIsTheSavedOneInEveryPart(string mapName, bool campaign)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(mapName);
        var run = new Run(campaign ? MatchKit.BuildScripted(map) : MatchKit.Build(map, MatchKit.Setup(map)));
        foreach (int tick in new[] { 300, 1200, 2400 })
        {
            run.Step(tick - run.World.Tick);
            var save = SaveGame.Parse(run.Host.Save(), MatchKit.Registry);
            var loadedWorld = campaign
                ? World.Load(MatchKit.Catalog(), MatchKit.Registry, save, MatchMaps.ForSave(MatchKit.Vfs, save).ScriptSource(MatchKit.Vfs, MatchKit.ScriptSupport))
                : World.Load(MatchKit.Catalog(), MatchKit.Registry, save);
            AssertSame(run.World, loadedWorld, $"{mapName} loaded at tick {tick}");
            var loaded = new Run(loadedWorld);
            run.Step(150);
            loaded.Step(150);
            AssertSame(run.World, loaded.World, $"{mapName} loaded at tick {tick}, 150 ticks on");
        }
    }
}
