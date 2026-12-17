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
    /// float32, as the original's loop adds it after each tick (logic-core.md §3.1); the driver keeps that sum, so a loaded
    /// world's catapults read the same times. The frame delta and the accumulated time only decide when the next tick fires
    /// in real time.
    /// <para>
    /// The accumulated time is saved below the next tick time, as the original's loop always leaves it between two ticks
    /// (S 00527070 returns once <c>accumulatedTime &lt; nextTickTime</c>): the driver's double can lie within half a float32
    /// step below the next tick time and would round onto it, and the load rule (<c>World.LoadLogic</c>, the accumulated
    /// time set to the next tick time − 0.01) would then change the loaded world's clock, so a re-save would differ.
    /// </para>
    /// </summary>
    public LogicClock CurrentLogicClock
    {
        get
        {
            float accumulated = (float)now;
            if (!(accumulated < nextTickTime)) accumulated = MathF.BitDecrement(nextTickTime);
            return new((float)simDelta, nextTickTime, accumulated);
        }
    }

    int saveEvery, savedAt = int.MinValue;
    volatile int saveDue = -1;

    /// <summary>
    /// The interval in ticks of a save every machine of a network match writes after the same tick (docs/remake/multiplayer.md §9,
    /// the autosave of network matches): after each tick that is a multiple of it the driver stops before the next tick, as the
    /// lockstep's gate stops it, until the save of that tick is taken (<see cref="SaveDue"/>, <see cref="SaveTaken"/>); not right
    /// after the world was built (tick 0) or loaded (a save loaded at such a tick was taken there). 0: none. Set before the ticks run on
    /// their own thread.
    /// </summary>
    public int SaveEvery
    {
        get => saveEvery;
        set => saveEvery = Math.Max(0, value);
    }

    /// <summary>
    /// The tick whose save the driver waits for (<see cref="SaveEvery"/>), null while it waits for none. The world stands after that
    /// tick until <see cref="SaveTaken"/>; safe from any thread.
    /// </summary>
    public int? SaveDue => saveDue is >= 0 and var t ? t : null;

    /// <summary>
    /// The save of <paramref name="tick"/> (<see cref="SaveDue"/>) was written: the ticks go on.
    /// </summary>
    public void SaveTaken(int tick)
    {
        if (saveDue != tick) return;
        savedAt = tick;
        saveDue = -1;
    }

    // the save gate before the next tick: the world stands after a multiple of the interval whose save is not taken yet
    bool HoldsForSave()
    {
        if (saveEvery <= 0) return false;
        int tick = world.Tick;
        if (tick <= 0 || tick == world.BuiltTick || tick % saveEvery != 0 || tick == savedAt) return false;
        saveDue = tick;
        return true;
    }
}
