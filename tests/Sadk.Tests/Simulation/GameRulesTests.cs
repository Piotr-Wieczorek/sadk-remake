using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The engine's game rules (<see cref="RuleSet"/>, docs/remake/mods.md §14): declared by an interface, implemented by mods,
/// replaced or wrapped in load order, switched by startup settings, resolved once per mod set, recorded by saves and command
/// logs, and in the checksum only when a mod layered a rule. Then core.game's two rules and a test mod's layers over them.
/// </summary>
public sealed class GameRulesTests
{
    static RuleSet Resolve(ModSettings? settings, params (string Owner, Type[] Types)[] sources)
    {
        var errors = new Diagnostics();
        var rules = RuleSet.Resolve(sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)), settings, errors);
        Assert.Empty(errors);
        return rules;
    }

    static List<string> Errors(ModSettings? settings, params (string Owner, Type[] Types)[] sources)
    {
        var errors = new Diagnostics();
        RuleSet.Resolve(sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)), settings, errors);
        return errors.Texts();
    }

    [Fact]
    public void AModWrapsOrReplacesTheRuleBelowInLoadOrder()
    {
        var rules = Resolve(null, ("base", new[] { typeof(AnswerIdentity) }), ("a", new[] { typeof(AnswerPlusOne) }), ("b", new[] { typeof(AnswerTwice) }));
        Assert.Equal(12, rules.Get<IAnswerRule>().Answer(5));                   // (5 + 1) × 2
        var r = rules.Find("test.answer")!;
        Assert.Equal(typeof(IAnswerRule), r.Contract);
        Assert.Equal(new[] { "base:SimTestTypes.AnswerIdentity", "a:SimTestTypes.AnswerPlusOne", "b:SimTestTypes.AnswerTwice" },
            r.Layers.Select(l => l.ToString()));
        Assert.True(rules.Layered);
        // the other load order, the other result
        Assert.Equal(11, Resolve(null, ("base", new[] { typeof(AnswerIdentity) }), ("b", new[] { typeof(AnswerTwice) }), ("a", new[] { typeof(AnswerPlusOne) }))
            .Get<IAnswerRule>().Answer(5));
        // a replacement ends the chain below it; a wrapper above it builds on it
        var replaced = Resolve(null, ("base", new[] { typeof(AnswerIdentity) }), ("a", new[] { typeof(AnswerPlusOne) }), ("c", new[] { typeof(AnswerFortyTwo) }),
            ("d", new[] { typeof(AnswerPlusOne) }));
        Assert.Equal(43, replaced.Get<IAnswerRule>().Answer(5));
        Assert.Equal("test.answer=c:SimTestTypes.AnswerFortyTwo>d:SimTestTypes.AnswerPlusOne", replaced.Fingerprint);
        // within one mod: the classes by full name (AnswerPlusOne before AnswerTwice)
        Assert.Equal(12, Resolve(null, ("base", new[] { typeof(AnswerIdentity) }), ("a", new[] { typeof(AnswerTwice), typeof(AnswerPlusOne) })).Get<IAnswerRule>().Answer(5));
        // one implementation: not layered
        var single = Resolve(null, ("base", new[] { typeof(AnswerIdentity) }));
        Assert.False(single.Layered);
        Assert.Equal("test.answer=base:SimTestTypes.AnswerIdentity", single.Fingerprint);
        Assert.False(single.TryGet<IProductAmountRule>(out _));
        Assert.Throws<KeyNotFoundException>(() => single.Get<IProductAmountRule>());
    }

    [Fact]
    public void ResolvingTheSameSetTwiceGivesTheSameRules()
    {
        (string, Type[])[] sources = { ("base", new[] { typeof(AnswerIdentity) }), ("a", new[] { typeof(AnswerTwice), typeof(AnswerPlusOne) }) };
        var a = Resolve(null, sources);
        var b = Resolve(null, sources);
        Assert.Equal(a.Fingerprint, b.Fingerprint);
        Assert.Equal(RuleSet.FingerprintOf(a.Record), b.Fingerprint);
        var wa = new ChecksumWriter();
        var wb = new ChecksumWriter();
        a.WriteChecksum(wa);
        b.WriteChecksum(wb);
        Assert.Equal(wa.Value, wb.Value);
        Assert.NotEqual(0, wa.Count);
        var w = new ChecksumWriter();
        Resolve(null, ("base", new[] { typeof(AnswerIdentity) })).WriteChecksum(w);
        Assert.Equal(0, w.Count);                                                  // a single layer adds nothing
    }

    [Fact]
    public void AStartupSettingSwitchesAnImplementation()
    {
        ModSettings Settings(string? twice)
        {
            var s = new ModSettings();
            s.Declare("m", new AnswerSwitchSettings());
            if (twice is not null) s.SetValues(new[] { ("m.twice", twice) });
            return s;
        }
        (string, Type[])[] sources = { ("base", new[] { typeof(AnswerIdentity) }), ("m", new[] { typeof(AnswerSwitchedTwice) }) };
        Assert.Equal(10, Resolve(Settings(null), sources).Get<IAnswerRule>().Answer(5));
        Assert.Equal(10, Resolve(Settings("true"), sources).Get<IAnswerRule>().Answer(5));
        var off = Resolve(Settings("false"), sources);
        Assert.Equal(5, off.Get<IAnswerRule>().Answer(5));
        Assert.False(off.Layered);
        // the switch must be a declared bool startup or match setting of the mod (or named in full)
        Assert.Contains(Errors(null, sources), e => e.Contains("m.twice is no declared bool startup or match setting"));
        Assert.Contains(Errors(Settings(null), ("base", new[] { typeof(AnswerIdentity) }), ("other", new[] { typeof(AnswerSwitchedTwice) })),
            e => e.Contains("other.twice"));
    }

    [Fact]
    public void AWrongImplementationIsAnErrorNamingItsMod()
    {
        Assert.Contains(Errors(null, ("a", new[] { typeof(AnswerPlusOne) })), e => e.Contains("[a]") && e.Contains("no mod before it implements"));
        Assert.Contains(Errors(null, ("a", new[] { typeof(AnswerWithoutContract) })), e => e.Contains("exactly one rule interface"));
        Assert.Contains(Errors(null, ("a", new[] { typeof(AnswerWrongConstructor) })), e => e.Contains("public constructor"));
        // through the catalog, as the mod loader builds it
        Assert.Contains(SimulationCatalog.Build(new[] { SimulationSource.Of("a", typeof(AnswerPlusOne)) }).Diagnostics.Errors.Texts(), e => e.Contains("test.answer"));
    }

    // ── core.game's rules and a mod's layers over them ──────────────────────────────────────────────────────────────

    [Fact]
    public void CoreGameImplementsBothRulesAndAModWrapsThem()
    {
        var core = MatchKit.Catalog().Rules;
        Assert.False(core.Layered);
        Assert.IsType<Core.Game.Rules.CoreGameProductAmount>(core.Get<IProductAmountRule>());
        Assert.IsType<Core.Game.Rules.CoreGameGroupMembership>(core.Get<IGroupMembershipRule>());
        // every rule of core.game has one layer, its own (the rules of other areas are listed beside these two); its match
        // settings' layers are off by default
        Assert.Contains("production.productAmount=core.game:Core.Game.Rules.CoreGameProductAmount", core.Fingerprint.Split(';'));
        Assert.Contains("transport.groupMembership=core.game:Core.Game.Rules.CoreGameGroupMembership", core.Fingerprint.Split(';'));
        Assert.Contains("net.waterStreet=core.game:Core.Game.Net.OriginalWaterStreet", core.Fingerprint.Split(';'));
        Assert.All(core.Rules, r => Assert.Equal("core.game", Assert.Single(r.Layers).Owner));
        var layered = MatchKit.RuleLayersCatalog().Rules;
        Assert.True(layered.Layered);
        var all = layered.Fingerprint.Split(';');
        Assert.Contains("production.productAmount=core.game:Core.Game.Rules.CoreGameProductAmount>rulelayers:RuleLayers.DoubleHarvest", all);
        Assert.Contains("net.waterStreet=core.game:Core.Game.Net.OriginalWaterStreet>rulelayers:RuleLayers.ShortWaterStreets[streetLength=6]", all);
        // each layer by its own switch
        var noHarvest = MatchKit.RuleLayersCatalog(("doubleHarvest", "false")).Rules.Fingerprint.Split(';');
        Assert.Contains("production.productAmount=core.game:Core.Game.Rules.CoreGameProductAmount", noHarvest);
        Assert.Contains("net.waterStreet=core.game:Core.Game.Net.OriginalWaterStreet>rulelayers:RuleLayers.ShortWaterStreets[streetLength=6]", noHarvest);
        Assert.Equal(core.Fingerprint, MatchKit.RuleLayersCatalog(MatchKit.RuleLayersOff).Rules.Fingerprint);
        // core.game's own layer under its match setting, below a mod's
        var values = SimKit.CoreGameSettings();
        values.Declare("rulelayers", new global::RuleLayers.RuleLayersSettings());
        values.SetValues(new[] { ("core.game.longWaterStreets", "true"), ("rulelayers.doubleHarvest", "false") });
        var stacked = SimKit.Build(new[] { SimKit.CoreGame, SimKit.RuleLayers }, values).Rules.Fingerprint.Split(';');
        Assert.Contains("net.waterStreet=core.game:Core.Game.Net.OriginalWaterStreet>core.game:Core.Game.Net.WaterStreetsByLength[waterStreetLength=12]"
            + ">rulelayers:RuleLayers.ShortWaterStreets[streetLength=6]", stacked);
    }

    /// <summary>
    /// The checksum of the world as built: core.game's rules add nothing, so <c>{core.game, rulelayers}</c> with every layer off
    /// hashes as <c>{core.game}</c>; with a layer on the checksum and the state hash differ from the start.
    /// </summary>
    [Fact]
    public void TheRuleSetEntersTheChecksumOnlyWhenLayered()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var core = MatchKit.Build(map, MatchKit.Setup(map));
        var off = MatchKit.Build(map, MatchKit.Setup(map), MatchKit.RuleLayersCatalog(MatchKit.RuleLayersOff));
        var layered = MatchKit.Build(map, MatchKit.Setup(map), MatchKit.RuleLayersCatalog());
        Assert.Equal(core.ComputeChecksum(), off.ComputeChecksum());
        Assert.Equal(core.ComputeStateHash(), off.ComputeStateHash());
        Assert.NotEqual(core.ComputeChecksum(), layered.ComputeChecksum());
        Assert.NotEqual(core.ComputeStateHash(), layered.ComputeStateHash());
        Assert.Same(layered.Rules, ((IWorldView)layered).Rules);
    }

    /// <summary>
    /// A save and a command log record the rules the match ran by; a save loaded with other rules says so in the build's
    /// warnings, and one loaded with the same rules saves again byte for byte.
    /// </summary>
    [Fact]
    public void ASaveAndACommandLogRecordTheRules()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = MatchKit.RuleLayersCatalog();
        var world = MatchKit.Build(map, MatchKit.Setup(map), catalog);
        var host = MatchKit.Host(world);
        host.Step(10);
        var bytes = host.Save();
        var save = SaveGame.Parse(bytes, MatchKit.Registry);
        Assert.Equal(catalog.Rules.Fingerprint, RuleSet.FingerprintOf(save.Identity!.Rules!));
        var same = World.Load(catalog, MatchKit.Registry, save);
        Assert.DoesNotContain(same.BuildWarnings, w => w.Contains("rules"));
        var again = MatchKit.Host(same);
        again.Flush();
        Assert.True(again.Save().AsSpan().SequenceEqual(bytes), "saved again, the same bytes");
        var other = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Contains(other.BuildWarnings, w => w.Contains("the save ran by the rules") && w.Contains("rulelayers:RuleLayers.DoubleHarvest"));
        using var stream = new MemoryStream();
        host.Log.Write(stream, world.Catalog.Commands);
        var header = CommandLog.ReadHeader(stream.ToArray());
        Assert.Equal(catalog.Rules.Fingerprint, RuleSet.FingerprintOf(header.Identity.Rules!));
        Assert.Equal(catalog.Rules.Fingerprint, RuleSet.FingerprintOf(CommandLog.Read(stream.ToArray(), catalog.Commands).Identity.Rules!));
    }
}
