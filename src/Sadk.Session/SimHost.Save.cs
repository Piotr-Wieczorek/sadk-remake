using Sadk.Engine.Simulation;

namespace Sadk.Session;

public sealed partial class SimHost
{
    /// <summary>
    /// The world as a save, between two ticks (docs/remake/sim-boundary.md §9: never mid-tick): the plaintext of
    /// <see cref="World.Save(LogicClock, IMessageArchive)"/> with the driver's timing as the logic record's floats (the last frame's scaled
    /// delta, the time the next tick is due, the accumulated time; logic-core.md §3.1). Refused while an advance, step or flush
    /// runs. Saving changes nothing; commands that were submitted but have not run yet are not in the save (as in the
    /// original, save-format.md §7). <paramref name="messages"/>: the presentation's message lists (sim-boundary.md §7), none
    /// for a run without a presentation.
    /// </summary>
    public byte[] Save(IMessageArchive? messages = null)
    {
        TakeWorld();
        if (advancing) throw new InvalidOperationException("a save is written between two ticks, not while the driver advances");
        return world.Save(CurrentLogicClock, messages);
    }

    /// <summary>
    /// <see cref="Save"/> into a save file (<see cref="SaveGame.WriteFile"/>: the original's container, keyed by the file's name).
    /// </summary>
    public void SaveFile(string path, IMessageArchive? messages = null) => SaveGame.WriteFile(path, Save(messages));

    /// <summary>
    /// The driver's timing as the original's logic system keeps it (<c>NLogic::System</c> +0x74, +0x78, +0x7c), in float32 as
    /// the save stores it. <c>nextTickTime</c> is simulation state: the catapult reads it (<c>GameSystem+0x78</c>,
    /// <c>MilitarySystem.NextTickTime</c>) as the world's start value plus the f32 tick interval added once per tick in
    /// float32, as the original's loop adds it after each tick (logic-core.md §3.1); the save stores that sum, not the
    /// driver's double, so a loaded world's catapults read the same times. The frame delta and the accumulated time only
    /// decide when the next tick fires in real time.
    /// </summary>
    public LogicClock CurrentLogicClock
    {
        get
        {
            // the driver's own interval (the game's: cfg GameSpeed, as World.CurrentClock adds it), so the next tick time and the
            // accumulated time it saves come from one clock
            float next = world.StartClock.NextTickTime, interval = (float)options.TickInterval;
            for (int t = world.BuiltTick; t < world.Tick; t++) next += interval;
            return new((float)simDelta, next, (float)now);
        }
    }
}
