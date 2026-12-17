using System.Reflection;
using System.Text;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The proof of the one slot core (docs/remake/mods.md §14): what the resolvers of rules and of named implementations give
/// a match, written out as text and compared byte for byte with <c>SlotGolden.txt</c>, which the resolvers wrote before they
/// shared their core. A mod set with layers (wrappers and replacements), startup and match switches, startup and match
/// parameters, command handlers, a layer that silences a default and classes that fail each check, over core.game and two
/// test mods: the diagnostics in order, and for the set and three matches the identity record (its bytes), the rule and
/// named fingerprints and records, their checksum parts and the active implementations.
/// <para>
/// <c>SADK_UPDATE_GOLDEN=1</c> writes the file anew from the current code (only when a change of the text is intended).
/// </para>
/// </summary>
public sealed class SlotGoldenTests
{
    static readonly (string Owner, Type[] Types)[] TestSources =
    {
        ("w", new[] { typeof(AnswerPlusOne), typeof(AnswerMatchTimes), typeof(AnswerMatchSettings) }),
        ("a", new[] { typeof(AnswerIdentity), typeof(EverywhereNearWater), typeof(NoEvenColumns), typeof(GrownOriginal), typeof(SwitchedBelow) }),
        ("s", new[] { typeof(AnswerPlusOne), typeof(AnswerSwitchedTwice), typeof(WrappedNearWater), typeof(NoThirdColumns), typeof(GrownDirect), typeof(AnswerSwitchSettings) }),
        ("p", new[] { typeof(AnswerScaled), typeof(SwitchedAbove), typeof(AnswerWrongParameter), typeof(AnswerUserParameter), typeof(ParameterSettings) }),
        ("t", new[] { typeof(AnswerMatchTimes), typeof(AnswerMatchReplaced), typeof(AnswerMatchSettings) }),
        ("m", new[] { typeof(MatchSwitchedAbove), typeof(MatchSwitchedAlone), typeof(WrappedAgainNearWater), typeof(PieceMatchSettings) }),
        ("bad", new[]
        {
            typeof(AnswerWithoutContract), typeof(AnswerWrongConstructor), typeof(AnswerTwice), typeof(WrapsNothing), typeof(LooseRule),
            typeof(AbstractRule), typeof(RuleWithArgument), typeof(NamelessRule), typeof(TwiceRuleA), typeof(TwiceRuleB), typeof(HandlesNothing),
        }),
    };

    static readonly (string Name, string Value)[][] Matches =
    {
        Array.Empty<(string, string)>(),
        new[] { ("t.times", "false"), ("t.replace", "true"), ("m.on", "false"), ("matchpiece.toll", "true"), ("matchpiece.tollCoins", "5") },
        new[] { ("t.factor", "7"), ("m.factor", "9"), ("matchpiece.toll", "true") },
    };

    static string GoldenPath([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "SlotGolden.txt");

    [Fact]
    public void TheResolversGiveWhatTheyGaveBeforeTheyShareOneCore()
    {
        var text = Describe();
        if (Environment.GetEnvironmentVariable("SADK_UPDATE_GOLDEN") == "1") File.WriteAllText(GoldenPath(), text);
        var golden = File.ReadAllText(GoldenPath());
        var expected = golden.Split('\n');
        var actual = text.Split('\n');
        for (int i = 0; i < Math.Min(expected.Length, actual.Length); i++)
            Assert.True(expected[i] == actual[i], $"line {i + 1} differs:\n  golden: {expected[i]}\n  now:    {actual[i]}");
        Assert.Equal(expected.Length, actual.Length);
    }

    static string Describe()
    {
        var sb = new StringBuilder();
        Catalog(sb, "core.game alone", new[] { SimKit.CoreGame }, new ModSettings());
        var settings = new ModSettings();
        var sources = new List<SimulationSource> { SimKit.CoreGame };
        foreach (var (id, code) in new[] { ("rulelayers", typeof(global::RuleLayers.RuleLayersMod).Assembly), ("matchpiece", typeof(global::MatchPieceMod.TollRouter).Assembly) })
        {
            foreach (var stage in Stages(code.GetTypes())) settings.Declare(id, stage);
            sources.Add(new SimulationSource(id, new[] { code }));
        }
        foreach (var (owner, types) in TestSources)
        {
            foreach (var stage in Stages(types)) settings.Declare(owner, stage);
            sources.Add(SimulationSource.Of(owner, types.Where(t => !typeof(ISettingsStage).IsAssignableFrom(t)).ToArray()));
        }
        Catalog(sb, "the mixed set", sources, settings);
        return sb.ToString();
    }

    static IEnumerable<ISettingsStage> Stages(IEnumerable<Type> types) =>
        types.Where(t => typeof(ISettingsStage).IsAssignableFrom(t) && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal).Select(t => (ISettingsStage)Activator.CreateInstance(t)!);

    static void Catalog(StringBuilder sb, string title, IEnumerable<SimulationSource> sources, ModSettings settings)
    {
        var catalog = SimKit.Build(sources, settings);
        sb.Append("== ").Append(title).Append('\n');
        foreach (var d in catalog.Diagnostics) sb.Append("diagnostic ").Append(d.Severity).Append(' ').Append(d).Append('\n');
        sb.Append("rules.matchBound ").Append(string.Join(",", catalog.Rules.MatchBound.Order(StringComparer.Ordinal))).Append('\n');
        sb.Append("named.matchBound ").Append(string.Join(",", catalog.Named.MatchBound.Order(StringComparer.Ordinal))).Append('\n');
        Set(sb, "set", catalog.Rules, catalog.Named);
        int n = 0;
        foreach (var values in Matches)
        {
            var match = catalog.MatchSettings(defaults: true);
            var refused = match.Apply(values.Where(v => match.Record.Any(r => r.Name == v.Name)));
            foreach (var r in refused) sb.Append("refused ").Append(r).Append('\n');
            var label = $"match {n++} [{string.Join(",", match.Record.Select(r => $"{r.Name}={r.Value}"))}]";
            Set(sb, label, catalog.Rules.ForMatch(match), catalog.Named.ForMatch(match));
            var identity = MatchIdentity.Of(catalog, null, match) with { EngineVersion = "" };
            var w = new SimBinaryWriter();
            identity.Write(w);
            sb.Append(label).Append(" identity ").Append(System.Convert.ToHexString(w.Written)).Append('\n');
        }
    }

    static void Set(StringBuilder sb, string label, RuleSet rules, NamedImplementations named)
    {
        sb.Append(label).Append(" rules.layered ").Append(rules.Layered).Append('\n');
        sb.Append(label).Append(" rules.fingerprint ").Append(rules.Fingerprint).Append('\n');
        foreach (var (name, layers) in rules.Record) sb.Append(label).Append(" rules.record ").Append(name).Append(" = ").Append(string.Join(" | ", layers)).Append('\n');
        foreach (var r in rules.Rules)
            sb.Append(label).Append(" rules.active ").Append(r.Name).Append(' ').Append(r.Contract.FullName).Append(" -> ").Append(r.Implementation.GetType().FullName).Append('\n');
        if (rules.TryGet<IAnswerRule>(out var answer)) sb.Append(label).Append(" test.answer(5) ").Append(answer.Answer(5)).Append('\n');
        var cw = new ChecksumWriter();
        rules.WriteChecksum(cw);
        sb.Append(label).Append(" rules.checksum ").Append(cw.Count).Append(' ').Append(cw.Value.ToString("x8")).Append('\n');
        sb.Append(label).Append(" named.fingerprint ").Append(named.Fingerprint).Append('\n');
        sb.Append(label).Append(" named.record ").Append(named.Record is null ? "null" : named.Record.Count.ToString()).Append('\n');
        foreach (var (name, implementation) in named.Record ?? Array.Empty<(string, string)>())
            sb.Append(label).Append(" named.record ").Append(name).Append(" = ").Append(implementation).Append('\n');
        foreach (var registry in new[] { "placement", CommandHandlers.Registry })
            foreach (var (name, entry) in named.Registry(registry)?.Entries ?? Enumerable.Empty<(string, NamedImplementation)>())
                sb.Append(label).Append(" named.active ").Append(registry).Append(':').Append(name).Append(" -> ").Append(entry.Type.FullName)
                    .Append(entry.Parameters).Append(" below ").Append(entry.Below?.ToString() ?? "-").Append('\n');
        cw = new ChecksumWriter();
        named.WriteChecksum(cw);
        sb.Append(label).Append(" named.checksum ").Append(cw.Count).Append(' ').Append(cw.Value.ToString("x8")).Append('\n');
    }
}
