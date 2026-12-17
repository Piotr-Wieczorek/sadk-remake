using Sadk.Engine;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The one slot core behind <see cref="RuleSet"/> and <see cref="NamedImplementations"/> (docs/remake/mods.md §14): one
/// semantics for a class with both constructors, and a resolved rule's handle (<see cref="RuleSlot{T}"/>) that costs no
/// lookup and no allocation per call. Their records, fingerprints and diagnostics are <see cref="SlotGoldenTests"/>' proof.
/// </summary>
public sealed class SlotCoreTests
{
    static (string, IReadOnlyList<Type>)[] Sources(params (string Owner, Type[] Types)[] sources) =>
        sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)).ToArray();

    /// <summary>
    /// A class with both constructors wraps when something is below it and replaces when nothing is (the maintainer's
    /// decision 2, 2026-12-17), the same as a rule and as a named piece.
    /// </summary>
    [Fact]
    public void AClassWithBothConstructorsWrapsWhatIsBelowElseReplacesAsARuleAndAsAPiece()
    {
        var diagnostics = new Diagnostics();
        var alone = RuleSet.Resolve(Sources(("a", new[] { typeof(AnswerBothWays) })), null, diagnostics);
        var over = RuleSet.Resolve(Sources(("base", new[] { typeof(AnswerIdentity) }), ("a", new[] { typeof(AnswerBothWays) })), null, diagnostics);
        var pieceAlone = NamedImplementations.Resolve(Sources(("a", new[] { typeof(BothWaysPlacement) })), diagnostics);
        var pieceOver = NamedImplementations.Resolve(Sources(("base", new[] { typeof(NothingAllowedPlacement) }), ("a", new[] { typeof(BothWaysPlacement) })), diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(105, alone.Get<IAnswerRule>().Answer(5));
        Assert.Equal("test.answer=a:SimTestTypes.AnswerBothWays", alone.Fingerprint);
        Assert.Equal(6, over.Get<IAnswerRule>().Answer(5));
        Assert.Equal("test.answer=base:SimTestTypes.AnswerIdentity>a:SimTestTypes.AnswerBothWays", over.Fingerprint);
        Assert.True(pieceAlone.TryGet<IPlacementRule>(PlacementRules.Registry, "test.bothWays", out var replacing));
        Assert.Null(((BothWaysPlacement)replacing).Below);
        Assert.True(pieceOver.TryGet<IPlacementRule>(PlacementRules.Registry, "test.bothWays", out var wrapping));
        Assert.IsType<NothingAllowedPlacement>(((BothWaysPlacement)wrapping).Below);
        Assert.Equal("placement:test.bothWays=base:SimTestTypes.NothingAllowedPlacement>a:SimTestTypes.BothWaysPlacement", pieceOver.Fingerprint);
    }

    /// <summary>
    /// A rule's handle is fetched once: its <see cref="RuleSlot{T}.Top"/> is the very object the set resolved (no wrapper, no
    /// extra hop), it knows whether the rule runs its first implementation alone, and a call through it looks nothing up and
    /// allocates nothing.
    /// </summary>
    [Fact]
    public void AResolvedRuleSlotCostsNoLookupAndNoAllocationPerCall()
    {
        var diagnostics = new Diagnostics();
        var baseOnly = RuleSet.Resolve(Sources(("base", new[] { typeof(AnswerIdentity) })), null, diagnostics);
        var rules = RuleSet.Resolve(Sources(("base", new[] { typeof(AnswerIdentity) }), ("a", new[] { typeof(AnswerPlusOne) })), null, diagnostics);
        Assert.Empty(diagnostics);
        Assert.True(baseOnly.Slot<IAnswerRule>().IsBase);
        var slot = rules.Slot<IAnswerRule>();
        Assert.False(slot.IsBase);
        Assert.Equal("test.answer", slot.Name);
        Assert.Same(rules.Get<IAnswerRule>(), slot.Top);
        Assert.Same(rules.Find("test.answer")!.Implementation, slot.Top);
        int sum = 0;
        for (int i = 0; i < 1000; i++) sum += slot.Top.Answer(i);        // warm up the calls
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100_000; i++) sum += slot.Top.Answer(i);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.NotEqual(0, sum);
        Assert.Throws<KeyNotFoundException>(() => RuleSet.Empty.Slot<IAnswerRule>());
    }
}
