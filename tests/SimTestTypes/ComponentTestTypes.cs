using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Component types for the component system's tests (BuildingComponentTests, mods.md §14.2).

/// <summary>
/// Counts its ticks by <c>step</c> (a parameter, 1 or more); action 1 sets the count to 0, any other action is refused.
/// </summary>
[SlotImplementation(Name)]
public sealed class CounterType : IComponentType
{
    public const string Name = "test.counter";

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        use.Int("step", 1) < 1 ? new[] { "step must be 1 or more" } : Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new CounterState(component.Use.Int("step", 1));

    public CommandResult Validate(ComponentState state, int action, in ComponentContext component, CommandContext command) =>
        action == 1 ? CommandResult.Ok : CommandResult.Refused("component-action");

    public void Execute(ComponentState state, int action, in ComponentContext component, CommandContext command) => ((CounterState)state).Count = 0;
}

/// <summary>
/// A counter made on the construction site already.
/// </summary>
[SlotImplementation(Name)]
public sealed class SiteCounterType : IComponentType
{
    public const string Name = "test.siteCounter";

    public bool OnConstructionSite => true;

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new CounterState(1);
}

/// <summary>
/// What the presentation sees of a counter (<see cref="IComponentStateView{TView}"/>).
/// </summary>
public sealed record CounterView(int Count, int Step);

/// <summary>
/// The counter's state; its section is the count as a bar of 100 and a reset button, its snapshot the count and the step.
/// </summary>
public sealed class CounterState(int step) : ComponentState, IInspectable, IComponentStateView<CounterView>
{
    public CounterView View(in ComponentContext component) => new(Count, Step);

    public int Step { get; } = step;

    public int Count { get; set; }

    public override void Tick(in ComponentContext component) => Count += Step;

    public override void Save(SaveWriter w) => w.Int32(Count);

    public override void Load(SaveReader r, SaveLoad load) => Count = r.Int32();

    public override void WriteChecksum(ChecksumWriter w) => w.Int32(Count);

    public string Title => "!COUNTER";

    public void Describe(in ComponentContext component, List<ComponentRow> rows)
    {
        rows.Add(new ComponentText("!COUNTING"));
        rows.Add(new ComponentBar("!COUNT", Math.Min(Count, 100), 100));
        rows.Add(new ComponentButton("!RESET", 1));
    }
}

/// <summary>
/// Counts its ticks up to <c>limit</c> (a parameter); its state describes no section, so its section is written as data
/// (ComponentSectionTests, mods.md §14.4); action 1 sets the count to 0.
/// </summary>
[SlotImplementation(Name)]
public sealed class PlainCounterType : IComponentType
{
    public const string Name = "test.plainCounter";

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        use.Int("limit", 1) < 1 ? new[] { "limit must be 1 or more" } : Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new PlainCounterState(component.Use.Int("limit", 1));

    public CommandResult Validate(ComponentState state, int action, in ComponentContext component, CommandContext command) =>
        action == 1 ? CommandResult.Ok : CommandResult.Refused("component-action");

    public void Execute(ComponentState state, int action, in ComponentContext component, CommandContext command) => ((PlainCounterState)state).Count = 0;
}

/// <summary>
/// The plain counter's state: the count, and whether it reached the limit.
/// </summary>
public sealed class PlainCounterState(int limit) : SavedComponentState
{
    [Saved] public int Count { get; set; }

    public bool Full => Count >= limit;

    public override void Tick(in ComponentContext component)
    {
        if (!Full) Count++;
    }
}
