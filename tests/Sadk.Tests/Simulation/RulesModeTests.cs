using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The match's rules (<see cref="MatchSetup.Rules"/>, docs/remake/mods.md §9.4): part of the setup's form, kept by a save and a
/// command log, asked through <see cref="World.Refined"/>, and in the checksum and the state hash only when refined, so a
/// faithful match hashes as before the field existed and a refined one differs from it from the start.
/// </summary>
public sealed class RulesModeTests
{
    [Fact]
    public void TheSetupCarriesTheRulesInItsForm()
    {
        var setup = new MatchSetup { Players = new[] { 0, 1 }, Rules = RulesMode.Refined };
        var w = new SimBinaryWriter();
        setup.Write(w);
        var read = MatchSetup.Read(new SimBinaryReader(w.Written.ToArray()));
        Assert.Equal(setup, read);
        Assert.Equal(RulesMode.Refined, read.Rules);
        Assert.NotEqual(setup with { Rules = RulesMode.Faithful }, read);
        // the form of version 4 is version 5's without the rules byte: the original's rules
        var v4 = MatchSetup.Read(new SimBinaryReader(w.Written.ToArray()[..^1]), 4);
        Assert.Equal(setup with { Rules = RulesMode.Faithful }, v4);
        Assert.Equal(RulesMode.Faithful, new MatchSetup().Rules);
        // an unknown value is refused
        var bad = w.Written.ToArray();
        bad[^1] = 7;
        Assert.Throws<InvalidDataException>(() => MatchSetup.Read(new SimBinaryReader(bad)));
    }

    [Fact]
    public void TheRulesEnterTheChecksumOnlyWhenRefined()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var faithful = MatchKit.Build(map, MatchKit.Setup(map));
        var again = MatchKit.Build(map, MatchKit.Setup(map) with { Rules = RulesMode.Faithful });
        var refined = MatchKit.Build(map, MatchKit.Setup(map) with { Rules = RulesMode.Refined });
        Assert.False(faithful.Refined);
        Assert.False(((IWorldView)faithful).Refined);
        Assert.True(refined.Refined);
        Assert.True(((IWorldView)refined).Refined);
        Assert.Equal(faithful.ComputeChecksum(), again.ComputeChecksum());
        Assert.NotEqual(faithful.ComputeChecksum(), refined.ComputeChecksum());
        Assert.NotEqual(faithful.ComputeStateHash(), refined.ComputeStateHash());
    }

    [Fact]
    public void ASaveAndACommandLogKeepTheRules()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.Setup(map) with { Rules = RulesMode.Refined });
        var host = MatchKit.Host(world);
        host.Step(10);
        var bytes = host.Save();
        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.True(loaded.Refined);
        Assert.Equal(RulesMode.Refined, loaded.StartSetup.Rules);
        var loadedHost = MatchKit.Host(loaded);
        loadedHost.Flush();
        Assert.True(loadedHost.Save().AsSpan().SequenceEqual(bytes), "saved again, the same bytes");
        using var stream = new MemoryStream();
        host.Log.Write(stream, world.Catalog.Commands);
        Assert.Equal(RulesMode.Refined, CommandLog.ReadHeader(stream.ToArray()).Setup.Rules);
    }
}
