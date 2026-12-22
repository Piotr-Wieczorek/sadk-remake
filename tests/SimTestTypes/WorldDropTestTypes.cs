using System.Collections.Concurrent;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// What the systems of <c>WorldDropTests</c> saw, by the game seed of their world's set-up (each test its own seed, so the
/// tests that run at once do not mix): <c>start:&lt;id&gt;</c> when a system started, <c>drop:&lt;id&gt;@&lt;thread&gt;</c> when its
/// world was dropped, in order.
/// </summary>
public static class DropLog
{
    static readonly ConcurrentDictionary<uint, List<string>> logs = new();

    /// <summary>
    /// The game seed at which <see cref="FailsToStart"/> throws in its start.
    /// </summary>
    public const uint FailingSeed = 0xD0D0_0001;

    /// <summary>
    /// The game seed at which <see cref="FailsToStart"/> throws when its world is dropped.
    /// </summary>
    public const uint FailingDropSeed = 0xD0D0_0002;

    public static void Add(uint seed, string line)
    {
        var log = logs.GetOrAdd(seed, _ => new List<string>());
        lock (log) log.Add(line);
    }

    /// <summary>
    /// The lines of the seed so far.
    /// </summary>
    public static IReadOnlyList<string> Of(uint seed)
    {
        if (!logs.TryGetValue(seed, out var log)) return Array.Empty<string>();
        lock (log) return log.ToArray();
    }
}

/// <summary>
/// The first of the drop tests' systems in the tick.
/// </summary>
[SimSystem("drop.first")]
public sealed class DropFirst : SimSystem
{
    public override void Start(MatchSetup setup) => DropLog.Add(setup.GameSeed, $"start:{Id}");

    public override void OnWorldDropped() => DropLog.Add(World.Setup.GameSeed, $"drop:{Id}@{Environment.CurrentManagedThreadId}");
}

/// <summary>
/// The second, after <see cref="DropFirst"/>.
/// </summary>
[SimSystem("drop.second", After = "drop.first")]
public sealed class DropSecond : SimSystem
{
    public override void Start(MatchSetup setup) => DropLog.Add(setup.GameSeed, $"start:{Id}");

    public override void OnWorldDropped() => DropLog.Add(World.Setup.GameSeed, $"drop:{Id}@{Environment.CurrentManagedThreadId}");
}

/// <summary>
/// The third, after <see cref="DropSecond"/>: its start throws at <see cref="DropLog.FailingSeed"/> (a world whose build fails)
/// and its drop at <see cref="DropLog.FailingDropSeed"/>.
/// </summary>
[SimSystem("drop.failing", After = "drop.second")]
public sealed class FailsToStart : SimSystem
{
    public override void Start(MatchSetup setup)
    {
        DropLog.Add(setup.GameSeed, $"start:{Id}");
        if (setup.GameSeed == DropLog.FailingSeed) throw new InvalidDataException("the drop tests' system does not start at this seed");
    }

    public override void OnWorldDropped()
    {
        DropLog.Add(World.Setup.GameSeed, $"drop:{Id}@{Environment.CurrentManagedThreadId}");
        if (World.Setup.GameSeed == DropLog.FailingDropSeed) throw new InvalidOperationException("the drop tests' system fails at its drop");
    }
}
