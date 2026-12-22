using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Startup settings beyond the rules' switch: a named implementation and a system switched by one, as if not registered
/// while it is off, and the parameters of rules and named implementations (<see cref="StartupSettingAttribute"/>), recorded
/// with the implementation.
/// </summary>
public sealed class SettingSwitchTests
{
    static ModSettings Settings(params (string Name, string Value)[] values)
    {
        var s = new ModSettings();
        s.Declare("m", new ParameterSettings());
        s.SetValues(values.Select(v => ($"m.{v.Name}", v.Value)));
        return s;
    }

    static (string, IReadOnlyList<Type>)[] Sources(params (string Owner, Type[] Types)[] sources) =>
        sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)).ToArray();

    [Fact]
    public void ARuleReadsItsParametersFromStartupSettings()
    {
        var sources = Sources(("base", new[] { typeof(AnswerIdentity) }), ("m", new[] { typeof(AnswerScaled) }));
        var errors = new Diagnostics();
        var rules = RuleSet.Resolve(sources, Settings(), errors);
        Assert.Empty(errors);
        Assert.Equal(15, rules.Get<IAnswerRule>().Answer(5));                     // 5 × 3 + 0 (0.5 rounded down)
        Assert.Equal(22, RuleSet.Resolve(sources, Settings(("factor", "4"), ("ratio", "2.5")), errors).Get<IAnswerRule>().Answer(5));
        // the values are part of the layer, so the record, the fingerprint and the checksum of a layered set name them
        Assert.Equal("test.answer=base:SimTestTypes.AnswerIdentity>m:SimTestTypes.AnswerScaled[factor=3,ratio=0.5]",
            RuleSet.Resolve(sources, Settings(), errors).Fingerprint);
        Assert.Empty(errors);
    }

    [Fact]
    public void AParameterThatDoesNotFitItsSettingIsAnError()
    {
        var errors = new Diagnostics();
        RuleSet.Resolve(Sources(("base", new[] { typeof(AnswerIdentity) }), ("m", new[] { typeof(AnswerWrongParameter) })), Settings(), errors);
        Assert.Contains(errors.Texts(), e => e.Contains("is a Int32; the setting m.ratio is a Single"));
        errors = new Diagnostics();
        RuleSet.Resolve(Sources(("base", new[] { typeof(AnswerIdentity) }), ("m", new[] { typeof(AnswerUserParameter) })), Settings(), errors);
        Assert.Contains(errors.Texts(), e => e.Contains("m.later, which is no declared startup setting"));
        errors = new Diagnostics();
        RuleSet.Resolve(Sources(("base", new[] { typeof(AnswerIdentity) }), ("m", new[] { typeof(AnswerScaled) })), null, errors);
        Assert.Contains(errors.Texts(), e => e.Contains("m.factor, which is no declared startup setting"));
    }

    [Fact]
    public void ASwitchedOffNamedImplementationLeavesTheOneBelow()
    {
        var sources = Sources(("base", new[] { typeof(SwitchedBelow) }), ("m", new[] { typeof(SwitchedAbove) }));
        var errors = new Diagnostics();
        var on = NamedImplementations.Resolve(sources, errors, Settings(("factor", "2")));
        Assert.Empty(errors);
        Assert.True(on.TryGet<IPlacementRule>(PlacementRules.Registry, "test.switched", out var above));
        Assert.Equal(2, Assert.IsType<SwitchedAbove>(above).Factor);
        Assert.Equal("placement:test.switched=m:SimTestTypes.SwitchedAbove[factor=2]", on.Fingerprint);
        var off = NamedImplementations.Resolve(sources, errors, Settings(("on", "false")), null, new HashSet<string> { "base" });
        Assert.Empty(errors);
        Assert.True(off.TryGet<IPlacementRule>(PlacementRules.Registry, "test.switched", out var below));
        Assert.IsType<SwitchedBelow>(below);
        Assert.Null(off.Record);                                                 // the base game's class alone: nothing recorded
        NamedImplementations.Resolve(sources, errors);
        Assert.Contains(errors.Texts(), e => e.Contains("m.on is no declared bool startup or match setting"));
    }

    [Fact]
    public void ASwitchedOffSystemIsNotDeclared()
    {
        var source = SimulationSource.Of("test", typeof(SwitchedSystem));
        ModSettings settings(string on)
        {
            var s = new ModSettings();
            s.Declare("test", new ParameterSettings());
            s.SetValues(new[] { ("test.on", on) });
            return s;
        }
        var with = SimulationCatalog.Build(new[] { source }, settings("true"));
        Assert.Empty(with.Diagnostics.Errors);
        Assert.Contains(with.Systems, s => s.Id == "test.switchedSystem");
        var without = SimulationCatalog.Build(new[] { source }, settings("false"));
        Assert.Empty(without.Diagnostics.Errors);
        Assert.DoesNotContain(without.Systems, s => s.Id == "test.switchedSystem");
        Assert.DoesNotContain(MatchIdentity.Of(without, null).Systems!, s => s.Id == "test.switchedSystem");
    }
}
