using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class IdleWalk : ISavedIdleWalk
{
    /// <summary>
    /// The original's idle walks (<c>IdleOutside</c> S 0077ae00, <c>ReturnFromIdle</c> S 0077d350,
    /// <c>LeaveBuildingFromIdle</c> S 0077e490): the tag, <c>MoveToFinePosition</c> (nothing), the step, here the leg
    /// (0 not started, 1 and 2 walking, 3 done).
    /// </summary>
    public void Save(SaveWriter w, string tag)
    {
        w.Section(tag, 0);
        w.Int32(Leg);
    }

    public void Load(SaveReader r, string tag)
    {
        r.Section(tag, 0);
        Leg = r.Int32();
    }
}
