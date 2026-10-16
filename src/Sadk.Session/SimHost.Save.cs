using Sadk.Engine.Simulation;

namespace Sadk.Session;

public sealed partial class SimHost
{
    /// <summary>
    /// The world as a save, between two ticks (docs/remake/sim-boundary.md §9: never mid-tick): the plaintext of
    /// <see cref="World.Save(LogicClock)"/> with the driver's timing as the logic record's floats (the last frame's scaled
    /// delta, the time the next tick is due, the accumulated time; logic-core.md §3.1). Refused while an advance, step or flush
    /// runs. Saving changes nothing; commands that were submitted but have not run yet are not in the save (as in the
    /// original, save-format.md §7).
    /// </summary>
    public byte[] Save()
    {
        if (advancing) throw new InvalidOperationException("a save is written between two ticks, not while the driver advances");
        return world.Save(CurrentLogicClock);
    }

    /// <summary>
    /// <see cref="Save"/> into a save file (<see cref="SaveGame.WriteFile"/>: the original's container, keyed by the file's name).
    /// </summary>
    public void SaveFile(string path) => SaveGame.WriteFile(path, Save());

    /// <summary>
    /// The driver's timing as the original's logic system keeps it (<c>NLogic::System</c> +0x74, +0x78, +0x7c), in float32 as
    /// the save stores it.
    /// </summary>
    public LogicClock CurrentLogicClock => new((float)simDelta, (float)nextTickTime, (float)now);
}
