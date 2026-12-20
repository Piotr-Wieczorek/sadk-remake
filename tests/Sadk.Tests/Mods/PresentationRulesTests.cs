using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;
using Sadk.Tests.Audio;

namespace Sadk.Tests.Mods;

/// <summary>
/// Presentation rules (docs/remake/mod-api.md M2, <see cref="SlotAttribute.Presentation"/>): resolved by the simulation rules'
/// resolver over client code, with its two constructors and diagnostics, apart from the simulation's rules both ways, and
/// never switched by a match setting.
/// </summary>
public sealed class PresentationRulesTests
{
    static PresentationRules Resolve(Diagnostics diagnostics, ModSettings? settings, params (string Owner, Type[] Types)[] sources) =>
        PresentationRules.Resolve(sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)), settings, diagnostics);

    [Fact]
    public void ALayerWrapsWhatIsBelowAndAReplacementEndsTheChain()
    {
        var diagnostics = new Diagnostics();
        var rules = Resolve(diagnostics, null, ("base", new[] { typeof(BasePitch) }), ("a", new[] { typeof(HigherPitch) }));
        Assert.Empty(diagnostics);
        Assert.Equal(2f, rules.Get<IPitchRule>().Pitch(new PitchQuery(1f)));
        var slot = rules.Slot<IPitchRule>();
        Assert.Equal("test.pitch", slot.Name);
        Assert.False(slot.IsBase);
        Assert.Equal("test.pitch=base:Sadk.Tests.Mods.PresentationRulesTests+BasePitch>a:Sadk.Tests.Mods.PresentationRulesTests+HigherPitch", rules.Fingerprint);
        // a class with both constructors wraps when something is below, else replaces (decision 2)
        var both = Resolve(new Diagnostics(), null, ("base", new[] { typeof(BasePitch) }), ("b", new[] { typeof(EitherPitch) }));
        Assert.Equal(11f, both.Get<IPitchRule>().Pitch(new PitchQuery(1f)));
        var alone = Resolve(new Diagnostics(), null, ("b", new[] { typeof(EitherPitch) }));
        Assert.Equal(10f, alone.Get<IPitchRule>().Pitch(new PitchQuery(1f)));
        Assert.True(alone.Slot<IPitchRule>().IsBase);
        // a replacement over a layer ends the chain
        var replaced = Resolve(new Diagnostics(), null, ("base", new[] { typeof(BasePitch) }), ("a", new[] { typeof(HigherPitch) }), ("c", new[] { typeof(FixedPitch) }));
        Assert.Equal(7f, replaced.Get<IPitchRule>().Pitch(new PitchQuery(1f)));
        Assert.Equal("c:Sadk.Tests.Mods.PresentationRulesTests+FixedPitch", Assert.Single(replaced.Find("test.pitch")!.Layers).ToString());
    }

    [Fact]
    public void AWrapperWithNothingBelowIsAnError()
    {
        var diagnostics = new Diagnostics();
        Resolve(diagnostics, null, ("a", new[] { typeof(HigherPitch) }));
        Assert.Contains(diagnostics.Errors, d => d.Message.Contains("wraps the rule test.pitch, which no mod before it implements"));
    }

    [Fact]
    public void ThePresentationsRulesAndTheSimulationsAreApart()
    {
        // the simulation's resolver sees no presentation rule, and its implementations are no error there
        var diagnostics = new Diagnostics();
        var simulation = RuleSet.Resolve(new[] { ("base", (IReadOnlyList<Type>)new[] { typeof(BasePitch), typeof(HigherPitch) }) }, null, diagnostics);
        Assert.Empty(diagnostics);
        Assert.Empty(simulation.Rules);
        Assert.Null(RuleSet.NameOf(typeof(IPitchRule)));
        Assert.Equal("test.pitch", PresentationRules.NameOf(typeof(IPitchRule)));
        // the presentation's resolver sees no simulation rule
        var presentation = Resolve(diagnostics, null, ("base", new[] { typeof(SimTestTypes.GrownOriginal) }));
        Assert.Empty(diagnostics);
        Assert.Empty(presentation.Rules);
        Assert.Null(PresentationRules.NameOf(typeof(SimTestTypes.IGrownRule)));
        // a class that implements a rule of each is an error in the simulation's
        RuleSet.Resolve(new[] { ("base", (IReadOnlyList<Type>)new[] { typeof(Mixed) }) }, null, diagnostics);
        Assert.Contains(diagnostics.Errors, d => d.Message.Contains("implements exactly one slot interface") && d.Message.Contains("it implements 2"));
    }

    [Fact]
    public void AMatchSettingCannotSwitchAPresentationRule()
    {
        var settings = new ModSettings();
        settings.DeclareMod("a", Array.Empty<Type>(), new ISettingsStage[] { new MatchSwitchStage() });
        var diagnostics = new Diagnostics();
        Resolve(diagnostics, settings, ("base", new[] { typeof(BasePitch) }), ("a", new[] { typeof(SwitchedPitch) }));
        Assert.Contains(diagnostics.Errors, d => d.Owner == "a" && d.Message.Contains("reads the match setting a.louder")
            && d.Message.Contains("resolved once for the mod set"));
    }

    /// <summary>
    /// core.game's audio rules: every audio slot has core.game's base implementation alone.
    /// </summary>
    [Fact]
    public void TheBaseGameImplementsEveryAudioRule()
    {
        var audioRules = typeof(AudioService).Assembly.GetTypes().Where(t => PresentationRules.NameOf(t) is not null).ToList();
        Assert.NotEmpty(audioRules);
        foreach (var contract in audioRules)
        {
            var rule = AudioKit.CoreGame.Rules.Single(r => r.Contract == contract);
            Assert.Equal("core.game", Assert.Single(rule.Layers).Owner);
            Assert.StartsWith("Core.Game.Rendering.Audio.CoreGame", Assert.Single(rule.Layers).Implementation);
        }
    }

    // ── test types ──

    public readonly record struct PitchQuery(float Pitch);

    [Slot("test.pitch", Presentation = true)]
    public interface IPitchRule
    {
        float Pitch(in PitchQuery query);
    }

    [SlotImplementation]
    public sealed class BasePitch : IPitchRule
    {
        public float Pitch(in PitchQuery query) => query.Pitch;
    }

    [SlotImplementation]
    public sealed class HigherPitch(IPitchRule below) : StackedRule<IPitchRule>(below), IPitchRule
    {
        public float Pitch(in PitchQuery query) => Below.Pitch(query) * 2;
    }

    [SlotImplementation]
    public sealed class EitherPitch : IPitchRule
    {
        readonly IPitchRule? below;

        public EitherPitch() { }

        public EitherPitch(IPitchRule below) => this.below = below;

        public float Pitch(in PitchQuery query) => 10f + (below?.Pitch(query) ?? 0f);
    }

    [SlotImplementation]
    public sealed class FixedPitch : IPitchRule
    {
        public float Pitch(in PitchQuery query) => 7f;
    }

    [SlotImplementation(Setting = "louder")]
    public sealed class SwitchedPitch(IPitchRule below) : StackedRule<IPitchRule>(below), IPitchRule
    {
        public float Pitch(in PitchQuery query) => Below.Pitch(query) + 1;
    }

    [SlotImplementation]
    public sealed class Mixed : IPitchRule, SimTestTypes.IGrownRule
    {
        public float Pitch(in PitchQuery query) => 0f;

        public int Base(int x) => x;

        public int More(int x) => x;
    }

    sealed class MatchSwitchStage : ISettingsStage
    {
        public void Declare(ModSettings settings) => settings.Bool("louder", false, SettingScope.Match);
    }
}
