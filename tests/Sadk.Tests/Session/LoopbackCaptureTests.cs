using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;
using Xunit;

namespace Sadk.Tests.Session;

/// <summary>
/// A recorded match over the loopback, a host and two clients with commands from each, whose checksums go to the file
/// <c>SADK_LOOPBACK_CAPTURE</c> names (without it the test does nothing): captured before and after a change of the session
/// layer, the two files are equal when honest traffic runs as before (the regression capture of <c>docs/development.md</c> for
/// the lockstep's own path).
/// </summary>
public sealed class LoopbackCaptureTests
{
    static readonly SimulationCatalog Catalog = SimKit.Catalog(SimKit.CoreGame, SimKit.Test);

    [Fact]
    public void AMatchOverTheLoopbackWritesItsChecksums()
    {
        if (Environment.GetEnvironmentVariable("SADK_LOOPBACK_CAPTURE") is not { Length: > 0 } file) return;
        var slots = new MatchSlot[MatchSetup.SlotCount];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = i < 3 ? new MatchSlot(i == 0 ? SlotKind.LocalHuman : SlotKind.RemoteHuman, Colour: i, Team: i, Name: $"p{i}") : new MatchSlot();
        var setup = new MatchSetup { Players = new[] { 0, 1, 2 }, Slots = slots, GameSeed = 1234 };
        NetSessionOptions Options(string name) => new() { Name = name, PingSeconds = null, ReconnectSeconds = 0, Resyncs = 0 };
        var hub = new LoopbackHub();
        var sessions = new List<NetSession> { NetSession.Host(hub.Host(), Catalog.Commands, Options("host"), setup, Array.Empty<(string, string)>()) };
        for (int i = 1; i < 3; i++) sessions.Add(NetSession.Join(hub.Join(), Catalog.Commands, Options($"c{i}")));
        void PumpUntil(Func<bool> done)
        {
            for (int r = 0; r < 300 && !done(); r++)
                foreach (var s in sessions) s.Pump();
            Assert.True(done());
        }
        PumpUntil(() => sessions.All(s => s.LocalSlot >= 0) && sessions[0].Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human) == 3);
        Assert.True(sessions[0].StartLoading());
        PumpUntil(() => sessions.All(s => s.LoadingRequested));
        var worlds = sessions.Select(s => new World(Catalog, s.LocalSetup, new WorldInputs { MatchSettings = s.MatchSettings })).ToList();
        var hosts = sessions.Select((s, i) => new SimHost(worlds[i], s, SimKit.Options() with { LocalPlayer = s.LocalPlayer })).ToList();
        PumpUntil(() => sessions.All(s => s.State == NetSessionState.GameRunning));
        for (int round = 0; round < 200_000 && worlds.Any(w => w.Tick < 600); round++)
            for (int i = 0; i < 3; i++)
            {
                if (worlds[i].Tick >= 600) continue;
                if (worlds[i].Tick % 37 == 5 + i) hosts[i].Submit(new Note(worlds[i].Tick * 10 + i));
                hosts[i].Step(1);
            }
        Assert.All(worlds, w => Assert.Equal(600, w.Tick));
        var lines = hosts[0].Log.Checksums.Select(c => $"{c.NetTick} {c.Tick} {c.Value:x8}")
            .Concat(hosts[0].Log.Commands.Where(c => c.Phase == CommandPhase.NetTickBoundary).Select(c => $"{c.Tick} {c.Sender} {c.Command}"));
        File.WriteAllLines(file, lines);
        Assert.Equal(hosts[0].Log.Checksums, hosts[1].Log.Checksums);
        Assert.Equal(hosts[0].Log.Checksums, hosts[2].Log.Checksums);
    }
}
