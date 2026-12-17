using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// The capability of <c>SystemPeriodTests</c>: systems that answer a name.
/// </summary>
[Capability]
public interface INamesItself
{
    string Name { get; }
}

/// <summary>
/// An interface that is no capability (no <see cref="CapabilityAttribute"/>).
/// </summary>
public interface INotACapability;

/// <summary>
/// A system that runs every third tick and records the ticks it ran on.
/// </summary>
[SimSystem("period.third", Every = 3)]
public sealed class EveryThirdTick : SimSystem, INamesItself, INotACapability
{
    public List<int> Ran { get; } = new();

    public string Name => "third";

    public override void Update() => Ran.Add(World.Tick);
}

/// <summary>
/// A system that runs every tick, after <see cref="EveryThirdTick"/>.
/// </summary>
[SimSystem("period.every", After = "period.third")]
public sealed class EveryTick : SimSystem, INamesItself
{
    public int Runs { get; private set; }

    public string Name => "every";

    public override void Update() => Runs++;
}

/// <summary>
/// A system with a period below one: a load error.
/// </summary>
[SimSystem("period.never", Every = 0)]
public sealed class NeverTick : SimSystem;
