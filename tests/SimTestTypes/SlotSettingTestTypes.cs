using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A test mod's slot settings (docs/remake/mods.md §6.2, the slot scope; SlotSettingTests): apart from Sadk.Tests, whose assembly
// is a built-in test mod's simulation code, where every [SimSystem] would join the catalog.

/// <summary>
/// A system that adds each slot's value of the slot setting <c>handicap</c> to that slot's total every tick: the values reach the
/// state, the save and the lockstep's check.
/// </summary>
[SimSystem("slots.handicap")]
public sealed class SlotHandicap : SimSystem
{
    /// <summary>
    /// Each slot's handicap, by slot index.
    /// </summary>
    [SlotSetting("handicap", Default = 100, Min = 0, Max = 500, Description = "A slot's handicap in percent")]
    public IReadOnlyList<int> Handicap { get; set; } = Array.Empty<int>();

    /// <summary>
    /// The sum of each slot's handicap over the ticks so far.
    /// </summary>
    [Saved] public int[] Totals = new int[MatchSetup.SlotCount];

    public override void Update()
    {
        for (int slot = 0; slot < Totals.Length; slot++) Totals[slot] += Handicap[slot];
    }
}

/// <summary>
/// A layer of the test rule that adds slot <c>x mod 8</c>'s value of the slot setting <c>bonus</c>: a rule's slot setting property
/// takes the match's values when its world is made.
/// </summary>
[SlotImplementation]
public sealed class AnswerPlusSlotBonus(IAnswerRule below) : IAnswerRule
{
    [SlotSetting("bonus", Default = 0, Min = -10, Max = 10)]
    public IReadOnlyList<int> Bonus { get; set; } = Array.Empty<int>();

    public int Answer(int x) => below.Answer(x) + Bonus[x % Bonus.Count];
}

/// <summary>
/// A component on the world whose state reads a startup, a match and a slot setting through its properties: the store sets them
/// on every state its type makes, as a system's are set (mods.md §14.2).
/// </summary>
[SlotImplementation("slots.tally")]
public sealed class TallyType : IComponentType
{
    public string? AttachTo => ComponentHolder.WorldKind;
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext component) => new TallyState();
}

public sealed class TallyState : SavedComponentState
{
    [StartupSetting("tallyBase", Default = 5, Min = 0, Max = 9)] public int Base { get; set; }
    [MatchSetting("tallyWeight", Default = 2, Min = 0, Max = 9)] public int Weight { get; set; }
    [SlotSetting("handicap")] public IReadOnlyList<int> Handicap { get; set; } = Array.Empty<int>();

    /// <summary>
    /// The sum of the base, the weight and slot 1's handicap over the ticks so far.
    /// </summary>
    [Saved] public int Total { get; set; }

    public override void Tick(in ComponentContext component) => Total += Base + Weight + Handicap[1];
}

/// <summary>
/// A component state whose setting property names a setting nobody declares: the load refuses it.
/// </summary>
public sealed class UndeclaredState : SavedComponentState
{
    [MatchSetting("nobody")] public int Value { get; set; }
}
