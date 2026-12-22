using Core.Game;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// What the match identity records of the rules and the named implementations (docs/remake/mod-api.md U4): a slot whose every
/// layer is the base game's records nothing, so the base game opening another rule or piece changes no save's, log's or join
/// hash's bytes; every layer beyond the base game (a mod's replacement, a mod's wrapper with what it reaches below) and every
/// slot a match setting decides stays in, so the effective sets beyond the base game stay apart. A load reads the base game's
/// entries of an older record, which listed them, as the base game's.
/// </summary>
public sealed class IdentityRecordTests
{
    static byte[] Bytes(MatchIdentity identity)
    {
        var w = new SimBinaryWriter();
        identity.Write(w);
        return w.ToArray();
    }

    // core.game as the mod set builds it, without the classes of left: the base game before it opened them
    static SimulationSource CoreWithout(params Type[] left) =>
        new("core.game", Array.Empty<System.Reflection.Assembly>(), typeof(PlayerTable).Assembly.GetTypes().Where(t => !left.Contains(t)).ToList(), BuiltIn: true);

    // a rule (sacrifice.targets) and a piece (construction.builder) that core.game opened late
    static readonly Type[] Opened = { typeof(Core.Game.Sacrifices.CoreGameSacrificeTargets), typeof(Core.Game.Settlers.CoreGameConstructionBuilder) };

    static byte[] IdentityOf(params SimulationSource[] sources) => Bytes(MatchIdentity.Of(SimKit.Catalog(sources), null));

    [Fact]
    public void TheBaseGameOpeningARuleOrAPieceLeavesTheIdentityAsItWas()
    {
        Assert.Equal(IdentityOf(CoreWithout(Opened)), IdentityOf(SimKit.CoreGame));
        // with mods beside it: a wrapper of core.game's rules and a replacement of one of its pieces
        var mods = new[] { SimKit.RuleLayers, SimulationSource.Of("test", typeof(EverywhereNearWater)) };
        Assert.Equal(IdentityOf(mods.Prepend(CoreWithout(Opened)).ToArray()), IdentityOf(mods.Prepend(SimKit.CoreGame).ToArray()));
        // the base game alone records no rule (an empty part, not an unrecorded one) and no named implementation
        var core = MatchIdentity.Of(SimKit.Catalog(SimKit.CoreGame), null);
        Assert.NotNull(core.Rules);
        Assert.Empty(core.Rules);
        Assert.Null(core.Named);
        Assert.True(SimKit.Catalog(SimKit.CoreGame).BaseOwners.SetEquals(new[] { SimulationCatalog.EngineOwner, "core.game" }));
    }

    // a base game of the test's own (owner "base", built in) beside the mods' layers
    static SimulationSource Base(params Type[] types) => new("base", Array.Empty<System.Reflection.Assembly>(), types, BuiltIn: true);

    static SimulationCatalog Built(SimulationSource[] sources, ModSettings settings)
    {
        var c = SimKit.Build(sources, settings);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    static string RulesOf(SimulationCatalog c) => RuleSet.FingerprintOf(c.Rules.Record);

    static string NamedOf(SimulationCatalog c) => string.Join(";", (c.Named.Record ?? Array.Empty<(string, string)>()).Select(p => $"{p.Item1}={p.Item2}"));

    /// <summary>
    /// The four kinds of slot: the base game's alone (not recorded), a mod's replacement (its layer alone), a mod's wrapper (with
    /// the base game's layer it reaches), a layer the match decides (recorded although it is the base game's own); for rules and
    /// for pieces alike. Each set beyond the base game has an identity of its own, and the base game opening another rule
    /// beside any of them changes none.
    /// </summary>
    [Fact]
    public void EveryLayerBeyondTheBaseGameIsRecordedAndOnlyTheBaseGamesAdditionChangesNothing()
    {
        var plainBase = new[] { typeof(AnswerIdentity), typeof(SwitchedBelow) };
        var grown = plainBase.Append(typeof(GrownOriginal)).ToArray();                    // the base game opened test.grown
        var sets = new (string Name, Func<Type[], SimulationSource[]> Sources, string Rules, string Named)[]
        {
            ("base", b => new[] { Base(b) }, "", ""),
            ("replaced", b => new[] { Base(b), SimulationSource.Of("r", typeof(AnswerFortyTwo), typeof(SwitchedAbove)) },
                "test.answer=r:SimTestTypes.AnswerFortyTwo", "placement:test.switched=r:SimTestTypes.SwitchedAbove[factor=3]"),
            ("wrapped", b => new[] { Base(b), SimulationSource.Of("m", typeof(AnswerPlusOne), typeof(MatchSwitchedAbove)) },
                "test.answer=base:SimTestTypes.AnswerIdentity>m:SimTestTypes.AnswerPlusOne",
                "placement:test.switched=base:SimTestTypes.SwitchedBelow>m:SimTestTypes.MatchSwitchedAbove[factor=3]"),
            ("bound", b => new[] { Base(b.Append(typeof(TollPerMatch)).ToArray()) }, "test.toll=base:SimTestTypes.TollPerMatch[coins=2]", ""),
        };
        var identities = new List<byte[]>();
        foreach (var (name, sources, rules, named) in sets)
        {
            var before = Built(sources(plainBase), Settings());
            var after = Built(sources(grown), Settings());
            Assert.True(rules == RulesOf(before), $"{name}: rules {RulesOf(before)}");
            Assert.True(named == NamedOf(before), $"{name}: named {NamedOf(before)}");
            Assert.Equal(named.Length == 0, before.Named.Record is null);
            // the base game's new rule is in the set, runs, and is not recorded
            Assert.False(after.Rules.Find("test.grown")!.Recorded);
            Assert.Equal(Bytes(MatchIdentity.Of(before, null)), Bytes(MatchIdentity.Of(after, null)));
            identities.Add(Bytes(MatchIdentity.Of(before, null)));
        }
        for (int i = 0; i < identities.Count; i++)
            for (int k = i + 1; k < identities.Count; k++)
                Assert.False(identities[i].AsSpan().SequenceEqual(identities[k]), $"{sets[i].Name} and {sets[k].Name} have one identity");
    }

    // the settings the layers read: the base game's toll per match, the replacement's startup switch and parameter, the
    // wrapper's match switch and parameter
    static ModSettings Settings()
    {
        var settings = new ModSettings();
        settings.Declare("base", new RuleTollSettings());
        settings.Declare("r", new ParameterSettings());
        settings.Declare("m", new PieceMatchSettings());
        return settings;
    }

    /// <summary>
    /// A load compares the records part by part with the base game's owners: a record written before U4, which listed the base
    /// game's rules and pieces, matches the base game's empty one and a mod set's; a layer of a mod one side records alone, even
    /// a replacement of a single layer, is a difference.
    /// </summary>
    [Fact]
    public void ALoadReadsTheBaseGamesEntriesOfAnOlderRecordAsTheBaseGames()
    {
        var owners = new HashSet<string> { "core.game" };
        var empty = new MatchIdentity { Rules = Array.Empty<(string, IReadOnlyList<RuleLayer>)>() };
        var older = new MatchIdentity
        {
            Rules = new (string, IReadOnlyList<RuleLayer>)[]
            {
                ("a.rule", new[] { new RuleLayer("core.game", "A") }),
                ("b.rule", new[] { new RuleLayer("core.game", "B"), new RuleLayer("rulelayers", "C") }),
            },
            Named = new[] { ("work:work.mining", "core.game:Core.Game.Mining"), ("placement:near", "core.game:Near[distance=3]>m:Wrap[factor=2]") },
        };
        var now = new MatchIdentity
        {
            Rules = new (string, IReadOnlyList<RuleLayer>)[] { ("b.rule", new[] { new RuleLayer("core.game", "B"), new RuleLayer("rulelayers", "C") }) },
            Named = new[] { ("placement:near", "core.game:Near[distance=3]>m:Wrap[factor=2]") },
        };
        Assert.Empty(older.Compare(now, "the save", owners));
        Assert.Empty(now.Compare(older, "the save", owners));
        var baseOlder = older with { Rules = older.Rules!.Take(1).ToList(), Named = older.Named!.Take(1).ToList() };
        Assert.Empty(baseOlder.Compare(empty, "the save", owners));
        // without the owners, the named implementations compare entry for entry
        Assert.Single(older.Compare(now, "the save"));
        // a mod's single layer recorded on one side is a difference, a mod's piece too
        var replaced = new MatchIdentity
        {
            Rules = new (string, IReadOnlyList<RuleLayer>)[] { ("a.rule", new[] { new RuleLayer("m", "R") }) },
            Named = new[] { ("work:work.mining", "m:Mining") },
        };
        Assert.Equal(new[] { "the save ran by the rules a.rule=m:R; this mod set's are the base game's alone" }, replaced.Compare(empty, "the save", owners));
        Assert.Equal(new[] { "the log ran by the rules of the base game alone; this mod set's are a.rule=m:R" }, empty.Compare(replaced, "the log", owners));
        Assert.Contains(replaced.Compare(older, "the save", owners), w => w.Contains("named implementations"));
    }
}
