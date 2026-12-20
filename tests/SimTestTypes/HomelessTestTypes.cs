using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// What the homeless test pieces were asked, kept by the world (a piece keeps no state of a match).
/// </summary>
[SimSystem("settlertest.homelessLog", After = "core.game.settlers")]
public sealed class HomelessLog : SimSystem
{
    /// <summary>
    /// Each <see cref="IHomelessSettler.OnNoHome"/>: the settler and the tick.
    /// </summary>
    public List<(EntityId Settler, int Tick)> NoHome { get; } = new();

    public int AfterStray { get; set; }
}

/// <summary>
/// A homeless piece over core.game's that keeps every soldier from straying (it answers true: the soldier waits) and leaves
/// every other settler to the piece below; each question is counted in <see cref="HomelessLog"/>.
/// </summary>
[SlotImplementation(SettlerNames.NoHome)]
public sealed class WaitingSoldiers(IHomelessSettler below) : HomelessSettler(below)
{
    public override bool OnNoHome(in NoHomeContext c)
    {
        c.World.System<HomelessLog>().NoHome.Add((c.Settler.Id, c.World.Tick));
        return c.Soldier is not null || base.OnNoHome(c);
    }
}

/// <summary>
/// A homeless piece over core.game's under which a soldier strays unharmed, six times in all (its stray count kept in the
/// movie's <see cref="LeaveMap.StrayRetries"/>), and every other settler as the piece below says.
/// </summary>
[SlotImplementation(SettlerNames.NoHome)]
public sealed class HarmlessStrays(IHomelessSettler below) : HomelessSettler(below)
{
    public override bool AfterStray(in NoHomeContext c)
    {
        c.World.System<HomelessLog>().AfterStray++;
        if (c.Soldier is null) return base.AfterStray(c);
        if (c.Movie.StrayRetries >= 5) return false;
        c.Movie.StrayRetries++;
        return true;
    }
}
