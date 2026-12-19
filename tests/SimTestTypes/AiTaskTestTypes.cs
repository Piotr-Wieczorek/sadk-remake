using Core.Game.AI;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Computer player tasks for AiTaskTests (mods.md §14.4), as a mod brings them.

/// <summary>
/// What the test tasks did: the AI ticks and slots of the logging task's runs with the base task that ran before it, the
/// wrapped military's calls, and the eager task's upgrades.
/// </summary>
[SimSystem("test.aiTaskLog")]
public sealed class AiTaskLog : SimSystem
{
    [Saved] public List<int> Ticks = new();
    [Saved] public List<int> Slots = new();
    [Saved] public List<bool> AfterMilitary = new();
    [Saved] public int MilitaryCalls;
    [Saved] public int LastMilitaryTick = -1;
    [Saved] public List<long> Upgraded = new();
}

/// <summary>
/// Logs its runs every <c>every</c> ticks (1 or more), after the military; it reads the tick the wrapped military last ran.
/// </summary>
[SlotImplementation(Name), AiTaskAfter(AiTaskNames.Military)]
public sealed class LoggingAiTask : AiTask
{
    public const string Name = "test.logging";

    public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        use.Int("every", 1) < 1 ? new[] { "every must be 1 or more" } : Array.Empty<string>();

    public override void Run(in AiTaskContext c)
    {
        if (!c.Every(c.Use.Int("every", 1))) return;
        var log = c.Player.World.System<AiTaskLog>();
        log.Ticks.Add((int)c.Tick);
        log.Slots.Add(c.Player.Slot);
        log.AfterMilitary.Add(log.LastMilitaryTick == (int)c.Tick);
    }
}

/// <summary>
/// Counts the military's runs and leaves them to core.game's (a wrapper: its constructor takes the one below).
/// </summary>
[SlotImplementation(AiTaskNames.Military)]
public sealed class CountedMilitary(IAiTask below) : AiTask(below)
{
    public override void Run(in AiTaskContext c)
    {
        var log = c.Player.World.System<AiTaskLog>();
        log.MilitaryCalls++;
        log.LastMilitaryTick = (int)c.Tick;
        base.Run(c);
    }
}

/// <summary>
/// The tower preference: every <c>every</c> ticks the first of the player's territory buildings whose upgrade can start and
/// whose cost the stock holds is upgraded (<see cref="AiPlayer.TryUpgrade"/>).
/// </summary>
[SlotImplementation(Name), AiTaskAfter(AiTaskNames.Military)]
public sealed class EagerTowerUpgrades : AiTask
{
    public const string Name = "test.upgradeTowers";

    public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        use.Int("every", 31) < 1 ? new[] { "every must be 1 or more" } : Array.Empty<string>();

    public override void Run(in AiTaskContext c)
    {
        if (!c.Every(c.Use.Int("every", 31))) return;
        foreach (var b in c.Player.Village.TerritoryBuildings)
            if (c.Player.TryUpgrade(b))
            {
                c.Player.World.System<AiTaskLog>().Upgraded.Add(b.Id.Value);
                return;
            }
    }
}
