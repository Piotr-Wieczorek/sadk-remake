using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Component types for the tests of the world's component store (ComponentStoreTests, mods.md §14.2).

/// <summary>
/// A value an operation attaches to any holder; it does not tick.
/// </summary>
[SlotImplementation(Name)]
public sealed class MarkType : IComponentType
{
    public const string Name = "test.mark";
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext component) => new MarkState();
}

public sealed class MarkState : SavedComponentState
{
    [Saved] public int Value { get; set; }
}

/// <summary>
/// A counter that ticks and writes its holder into the world's <see cref="TickLog"/>, when there is one.
/// </summary>
public sealed class AgeState : SavedComponentState
{
    [Saved] public int Age { get; set; }

    public override void Tick(in ComponentContext component)
    {
        Age++;
        if (component.World.TryGetSystem<TickLog>(out var log)) log.Log.Add($"{component.Holder} {component.Use.Use}");
    }
}

public abstract class AgeType : IComponentType
{
    public abstract string? AttachTo { get; }
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext component) => new AgeState();
}

[SlotImplementation("test.age.world")] public sealed class WorldAge : AgeType { public override string? AttachTo => ComponentHolder.WorldKind; }
[SlotImplementation("test.age.player")] public sealed class PlayerAge : AgeType { public override string? AttachTo => ComponentHolder.PlayerKind; }
[SlotImplementation("test.age.settler")] public sealed class SettlerAge : AgeType { public override string? AttachTo => "settler"; }
[SlotImplementation("test.age.flag")] public sealed class FlagAge : AgeType { public override string? AttachTo => "flag"; }
[SlotImplementation("test.age.street")] public sealed class StreetAge : AgeType { public override string? AttachTo => "street"; }
[SlotImplementation("test.age.package")] public sealed class PackageAge : AgeType { public override string? AttachTo => "package"; }
[SlotImplementation("test.age.deposit")] public sealed class DepositAge : AgeType { public override string? AttachTo => "deposit"; }
[SlotImplementation("test.age.animal")] public sealed class AnimalAge : AgeType { public override string? AttachTo => "animal"; }
[SlotImplementation("test.age.ship")] public sealed class ShipAge : AgeType { public override string? AttachTo => "ship"; }
[SlotImplementation("test.age.building")] public sealed class BuildingAge : AgeType { public override string? AttachTo => "building"; }
[SlotImplementation("test.age.thing")] public sealed class ThingAge : AgeType { public override string? AttachTo => "thing"; }

/// <summary>
/// A ticking counter no kind gets by itself: attached by an operation.
/// </summary>
[SlotImplementation(Name)]
public sealed class LooseAge : AgeType
{
    public const string Name = "test.age.loose";
    public override string? AttachTo => null;
}

/// <summary>
/// The log of the ticking test states, and of this system's own update (it is the world's only system in the engine's
/// tests, so its line shows where the components tick).
/// </summary>
[SimSystem("test.ticklog")]
public sealed class TickLog : SimSystem
{
    public List<string> Log { get; } = new();

    /// <summary>
    /// Events to emit in the next update: the test's stand-in for a system that adds and removes entities.
    /// </summary>
    public List<SimEvent> Emit { get; } = new();

    public override void Update()
    {
        Log.Add("system");
        foreach (var e in Emit) World.Emit(e);
        Emit.Clear();
    }
}

/// <summary>
/// A ticking counter that writes nothing anywhere: for the allocation test.
/// </summary>
[SlotImplementation(Name)]
public sealed class QuietAge : IComponentType
{
    public const string Name = "test.age.quiet";
    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();
    public ComponentState Create(in ComponentContext component) => new QuietState();
}

public sealed class QuietState : SavedComponentState
{
    [Saved] public int Age { get; set; }
    public override void Tick(in ComponentContext component) => Age++;
}
