using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A test rule: the answer to a number.
/// </summary>
[GameRule("test.answer")]
public interface IAnswerRule
{
    int Answer(int x);
}

/// <summary>
/// The base implementation: the number itself.
/// </summary>
[Rule]
public sealed class Identity : IAnswerRule
{
    public int Answer(int x) => x;
}

/// <summary>
/// A wrapper: one more than below.
/// </summary>
[Rule]
public sealed class PlusOne(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) + 1;
}

/// <summary>
/// A wrapper: twice what is below.
/// </summary>
[Rule]
public sealed class Twice(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) * 2;
}

/// <summary>
/// A replacement: always 42.
/// </summary>
[Rule]
public sealed class FortyTwo : IAnswerRule
{
    public int Answer(int x) => 42;
}

/// <summary>
/// A wrapper switched by its mod's startup setting <c>twice</c>.
/// </summary>
[Rule(Setting = "twice")]
public sealed class SwitchedTwice(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) * 2;
}

/// <summary>
/// Not a rule: implements no rule interface.
/// </summary>
[Rule]
public sealed class NoContract
{
}

/// <summary>
/// Not a rule: a constructor of another shape.
/// </summary>
[Rule]
public sealed class WrongConstructor(int x) : IAnswerRule
{
    public int Answer(int y) => x + y;
}

/// <summary>
/// The settings stage of a test mod: <c>twice</c> (bool, startup, on) and <c>later</c> (bool, user).
/// </summary>
public sealed class SwitchSettings : ISettingsStage
{
    public void Declare(ModSettings settings)
    {
        settings.Bool("twice", true, SettingScope.Startup);
        settings.Bool("later", true, SettingScope.User);
    }
}

/// <summary>
/// The engine's game rules (<see cref="RuleSet"/>, docs/remake/mods.md §14): declared by an interface, implemented by mods,
/// replaced or wrapped in load order, switched by startup settings, resolved once per mod set, recorded by saves and command
/// logs, and in the checksum only when a mod layered a rule. Then core.game's two rules against the refined mod's.
/// </summary>
public sealed class GameRulesTests
{
    static RuleSet Resolve(ModSettings? settings, params (string Owner, Type[] Types)[] sources)
    {
        var errors = new List<string>();
        var rules = RuleSet.Resolve(sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)), settings, errors);
        Assert.Empty(errors);
        return rules;
    }

    static List<string> Errors(ModSettings? settings, params (string Owner, Type[] Types)[] sources)
    {
        var errors = new List<string>();
        RuleSet.Resolve(sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)), settings, errors);
        return errors;
    }

    [Fact]
    public void AModWrapsOrReplacesTheRuleBelowInLoadOrder()
    {
        var rules = Resolve(null, ("base", new[] { typeof(Identity) }), ("a", new[] { typeof(PlusOne) }), ("b", new[] { typeof(Twice) }));
        Assert.Equal(12, rules.Get<IAnswerRule>().Answer(5));                   // (5 + 1) × 2
        var r = rules.Find("test.answer")!;
        Assert.Equal(typeof(IAnswerRule), r.Contract);
        Assert.Equal(new[] { "base:Sadk.Tests.Simulation.Identity", "a:Sadk.Tests.Simulation.PlusOne", "b:Sadk.Tests.Simulation.Twice" },
            r.Layers.Select(l => l.ToString()));
        Assert.True(rules.Layered);
        // the other load order, the other result
        Assert.Equal(11, Resolve(null, ("base", new[] { typeof(Identity) }), ("b", new[] { typeof(Twice) }), ("a", new[] { typeof(PlusOne) }))
            .Get<IAnswerRule>().Answer(5));
        // a replacement ends the chain below it; a wrapper above it builds on it
        var replaced = Resolve(null, ("base", new[] { typeof(Identity) }), ("a", new[] { typeof(PlusOne) }), ("c", new[] { typeof(FortyTwo) }),
            ("d", new[] { typeof(PlusOne) }));
        Assert.Equal(43, replaced.Get<IAnswerRule>().Answer(5));
        Assert.Equal("test.answer=c:Sadk.Tests.Simulation.FortyTwo>d:Sadk.Tests.Simulation.PlusOne", replaced.Fingerprint);
        // within one mod: the classes by full name (PlusOne before Twice)
        Assert.Equal(12, Resolve(null, ("base", new[] { typeof(Identity) }), ("a", new[] { typeof(Twice), typeof(PlusOne) })).Get<IAnswerRule>().Answer(5));
        // one implementation: not layered
        var single = Resolve(null, ("base", new[] { typeof(Identity) }));
        Assert.False(single.Layered);
        Assert.Equal("test.answer=base:Sadk.Tests.Simulation.Identity", single.Fingerprint);
        Assert.False(single.TryGet<IProductAmountRule>(out _));
        Assert.Throws<KeyNotFoundException>(() => single.Get<IProductAmountRule>());
    }

    [Fact]
    public void ResolvingTheSameSetTwiceGivesTheSameRules()
    {
        (string, Type[])[] sources = { ("base", new[] { typeof(Identity) }), ("a", new[] { typeof(Twice), typeof(PlusOne) }) };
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
        Resolve(null, ("base", new[] { typeof(Identity) })).WriteChecksum(w);
        Assert.Equal(0, w.Count);                                                  // a single layer adds nothing
    }

    [Fact]
    public void AStartupSettingSwitchesAnImplementation()
    {
        ModSettings Settings(string? twice)
        {
            var s = new ModSettings();
            s.Declare("m", new SwitchSettings());
            if (twice is not null) s.SetValues(new[] { ("m.twice", twice) });
            return s;
        }
        (string, Type[])[] sources = { ("base", new[] { typeof(Identity) }), ("m", new[] { typeof(SwitchedTwice) }) };
        Assert.Equal(10, Resolve(Settings(null), sources).Get<IAnswerRule>().Answer(5));
        Assert.Equal(10, Resolve(Settings("true"), sources).Get<IAnswerRule>().Answer(5));
        var off = Resolve(Settings("false"), sources);
        Assert.Equal(5, off.Get<IAnswerRule>().Answer(5));
        Assert.False(off.Layered);
        // the switch must be a declared bool startup setting of the mod (or named in full)
        Assert.Contains(Errors(null, sources), e => e.Contains("m.twice is no declared bool startup setting"));
        Assert.Contains(Errors(Settings(null), ("base", new[] { typeof(Identity) }), ("other", new[] { typeof(SwitchedTwice) })),
            e => e.Contains("other.twice"));
    }

    [Fact]
    public void AWrongImplementationIsAnErrorNamingItsMod()
    {
        Assert.Contains(Errors(null, ("a", new[] { typeof(PlusOne) })), e => e.Contains("[a]") && e.Contains("no mod before it implements"));
        Assert.Contains(Errors(null, ("a", new[] { typeof(NoContract) })), e => e.Contains("exactly one rule interface"));
        Assert.Contains(Errors(null, ("a", new[] { typeof(WrongConstructor) })), e => e.Contains("public constructor"));
        // through the catalog, as the mod loader builds it
        Assert.Contains(SimulationCatalog.Build(new[] { SimulationSource.Of("a", typeof(PlusOne)) }).Errors, e => e.Contains("test.answer"));
    }

    // ── core.game's rules and the refined mod's ────────────────────────────────────────────────────────────────────

    [Fact]
    public void CoreGameImplementsBothRulesAsTheOriginalAndRefinedWrapsThem()
    {
        var core = MatchKit.Catalog().Rules;
        Assert.False(core.Layered);
        Assert.IsType<Core.Game.Rules.OriginalProductAmount>(core.Get<IProductAmountRule>());
        Assert.IsType<Core.Game.Rules.OriginalGroupMembership>(core.Get<IGroupMembershipRule>());
        Assert.Equal("production.productAmount=core.game:Core.Game.Rules.OriginalProductAmount;" +
                     "transport.groupMembership=core.game:Core.Game.Rules.OriginalGroupMembership", core.Fingerprint);
        var refined = MatchKit.RefinedCatalog().Rules;
        Assert.True(refined.Layered);
        Assert.Equal("production.productAmount=core.game:Core.Game.Rules.OriginalProductAmount>refined:Refined.FieldBlessingOfEveryFarm;" +
                     "transport.groupMembership=core.game:Core.Game.Rules.OriginalGroupMembership>refined:Refined.GroupsAdmitEveryNeed", refined.Fingerprint);
        // each fix by its own switch
        Assert.Equal("production.productAmount=core.game:Core.Game.Rules.OriginalProductAmount;" +
                     "transport.groupMembership=core.game:Core.Game.Rules.OriginalGroupMembership>refined:Refined.GroupsAdmitEveryNeed",
            MatchKit.RefinedCatalog(("fieldBlessing", "false")).Rules.Fingerprint);
        Assert.Equal(core.Fingerprint, MatchKit.RefinedCatalog(("fieldBlessing", "false"), ("groupedGoods", "false")).Rules.Fingerprint);
    }

    /// <summary>
    /// The checksum of the world as built: core.game's rules add nothing (the original's coverage), so <c>{core.game, refined}</c>
    /// with both fixes off hashes as <c>{core.game}</c>; with a fix on the checksum and the state hash differ from the start.
    /// </summary>
    [Fact]
    public void TheRuleSetEntersTheChecksumOnlyWhenLayered()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var core = MatchKit.Build(map, MatchKit.Setup(map));
        var off = MatchKit.Build(map, MatchKit.Setup(map), MatchKit.RefinedCatalog(("fieldBlessing", "false"), ("groupedGoods", "false")));
        var refined = MatchKit.Build(map, MatchKit.Setup(map), MatchKit.RefinedCatalog());
        Assert.Equal(core.ComputeChecksum(), off.ComputeChecksum());
        Assert.Equal(core.ComputeStateHash(), off.ComputeStateHash());
        Assert.NotEqual(core.ComputeChecksum(), refined.ComputeChecksum());
        Assert.NotEqual(core.ComputeStateHash(), refined.ComputeStateHash());
        Assert.Same(refined.Rules, ((IWorldView)refined).Rules);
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
        var catalog = MatchKit.RefinedCatalog();
        var world = MatchKit.Build(map, MatchKit.Setup(map), catalog);
        var host = MatchKit.Host(world);
        host.Step(10);
        var bytes = host.Save();
        var save = SaveGame.Parse(bytes, MatchKit.Registry);
        Assert.Equal(catalog.Rules.Fingerprint, RuleSet.FingerprintOf(save.Rules!));
        var same = World.Load(catalog, MatchKit.Registry, save);
        Assert.DoesNotContain(same.BuildWarnings, w => w.Contains("rules"));
        var again = MatchKit.Host(same);
        again.Flush();
        Assert.True(again.Save().AsSpan().SequenceEqual(bytes), "saved again, the same bytes");
        var other = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Contains(other.BuildWarnings, w => w.Contains("the save ran by the rules") && w.Contains("refined:Refined.FieldBlessingOfEveryFarm"));
        using var stream = new MemoryStream();
        host.Log.Write(stream, world.Catalog.Commands);
        var header = CommandLog.ReadHeader(stream.ToArray());
        Assert.Equal(catalog.Rules.Fingerprint, RuleSet.FingerprintOf(header.Rules));
        Assert.Equal(catalog.Rules.Fingerprint, RuleSet.FingerprintOf(CommandLog.Read(stream.ToArray(), catalog.Commands).Rules));
    }
}
