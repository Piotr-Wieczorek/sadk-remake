using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A rule's layers enter the world's checksum when a mod layers a rule or when a layer of the match reads a match setting,
/// even a rule's only layer (<see cref="RuleSet.WriteChecksum"/>): the settings such a layer reads are left out of the match
/// settings' own part (they enter through the layers), so without its entry the match's value would be in neither. The base
/// game has no such layer and writes nothing, so its checksum stays the original's.
/// </summary>
public sealed class RuleMatchChecksumTests
{
    static SimulationCatalog TollCatalog()
    {
        var values = new ModSettings();
        values.Declare("t", new RuleTollSettings());
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("t", typeof(ITollRule), typeof(TollPerMatch)) },
            values, new[] { ("core.game", EngineInfo.Version.ToString()), ("t", "1.0.0") });
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    static World Mapless(SimulationCatalog catalog, int coins) =>
        new(catalog, new MatchSetup { Players = new[] { 0 } }, new WorldInputs { MatchSettings = new[] { ("t.coins", coins.ToString()) } });

    static byte[] Bytes(MatchIdentity identity)
    {
        var w = new SimBinaryWriter();
        identity.Write(w);
        return w.ToArray();
    }

    static long RulesPart(World world)
    {
        var w = new ChecksumWriter();
        world.Rules.WriteChecksum(w);
        return w.Count;
    }

    [Fact]
    public void ASingleLayersMatchParameterEntersTheChecksumAndTheIdentity()
    {
        var catalog = TollCatalog();
        var three = Mapless(catalog, 3);
        var five = Mapless(catalog, 5);
        Assert.Equal(15, three.Rules.Get<ITollRule>().Toll(5));
        Assert.Equal(25, five.Rules.Get<ITollRule>().Toll(5));
        Assert.False(three.Rules.Layered);                                                  // one layer, no mod over another
        Assert.Contains("test.toll=t:SimTestTypes.TollPerMatch[coins=3]", three.Rules.Fingerprint.Split(';'));
        Assert.Contains("test.toll=t:SimTestTypes.TollPerMatch[coins=5]", five.Rules.Fingerprint.Split(';'));

        Assert.NotEqual(Bytes(three.Identity), Bytes(five.Identity));
        Assert.NotEqual(three.ComputeChecksum(), five.ComputeChecksum());
        Assert.True(RulesPart(three) > 0);
        Assert.Equal(three.ComputeChecksum(), Mapless(catalog, 3).ComputeChecksum());

        // the base game: its only layer that reads match settings (core.game.longWaterStreets) is off by default, no rule is
        // layered, the rules add nothing
        var original = new World(SimKit.Catalog(SimKit.CoreGame), new MatchSetup { Players = new[] { 0 } });
        Assert.Equal(new[] { "core.game.longWaterStreets", "core.game.waterStreetLength" }, original.Rules.MatchBound.Order(StringComparer.Ordinal));
        Assert.Equal(0, RulesPart(original));
    }
}
