using Sadk.Engine.Simulation;
using Sadk.Session;
using Xunit;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A match's own seed (<see cref="MatchSetup.MatchSeed"/>): what makes one offline match's random weather differ from the next,
/// kept by the setup's form 7, saves and command logs, and never read by the simulation.
/// </summary>
public class MatchSeedTests
{
    [Fact]
    public void ASeedOfItsOwnIsSetupForm7AndReadsBack()
    {
        var plain = new MatchSetup { Map = new MapRef("maps/x.sadkmap", "") };
        Assert.Equal(5, plain.Form);
        var seeded = plain with { MatchSeed = 0xBEEF1234 };
        Assert.Equal(7, seeded.Form);
        Assert.Equal(7, (seeded with { RunsMapScript = true }).Form);

        var w = new SimBinaryWriter();
        seeded.Write(w);
        var back = MatchSetup.Read(new SimBinaryReader(w.Written.ToArray()), seeded.Form);
        Assert.Equal(seeded, back);
        Assert.Equal(0xBEEF1234u, back.MatchSeed);
        Assert.NotEqual(plain, seeded);

        // without one the bytes are form 5's, as before the seed: read as form 6 and 5 alike, with none
        var p = new SimBinaryWriter();
        plain.Write(p);
        Assert.Equal(0u, MatchSetup.Read(new SimBinaryReader(p.Written.ToArray()), 5).MatchSeed);
        Assert.Equal(w.Written.Length, p.Written.Length + 1 + 4);
    }

    [Fact]
    public void ASaveAndACommandLogKeepTheSeedAndTheSimulationNeverReadsIt()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map);
        var seeded = new World(MatchKit.Catalog(), setup with { MatchSeed = 0x5EED }, new WorldInputs(MatchKit.Registry, map.Map));
        var plain = new World(MatchKit.Catalog(), setup, new WorldInputs(MatchKit.Registry, map.Map));
        var a = MatchKit.GameSpeedHost(seeded);
        var b = MatchKit.GameSpeedHost(plain);
        a.Step(50);
        b.Step(50);
        Assert.Equal(plain.ComputeStateHash(), seeded.ComputeStateHash());

        Assert.Equal(0x5EEDu, SaveGame.Parse(a.Save(), MatchKit.Registry).Setup!.MatchSeed);
        var log = new MemoryStream();
        a.Log.Write(log, seeded.Catalog.Commands);
        Assert.Equal(0x5EEDu, CommandLog.ReadHeader(log.ToArray()).Setup.MatchSeed);
        Assert.Equal(0u, SaveGame.Parse(b.Save(), MatchKit.Registry).Setup!.MatchSeed);
    }
}
