using Core.Game.Settlers.Kernels;
using Core.Game.Village.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class GoToConstructionPlace
{
    /// <summary>
    /// <c>GoToConstructionPlace::Store</c> S 0077dda0: the tag <c>Movie GoToConstructionPlace</c> v0,
    /// <c>MoveToWorkingPlace</c> (nothing), the step.
    /// </summary>
    public override void Save(SaveWriter w) => SaveStepOnly(w, "Movie GoToConstructionPlace");

    public override void Load(SaveReader r) => LoadStepOnly(r, "Movie GoToConstructionPlace");
}

public sealed partial class ConstructBuilding
{
    /// <summary>
    /// <c>ConstructBuilding::Store</c> S 0077da50: the tag <c>Movie ConstructBuilding</c> v0, <c>BeNervous</c>,
    /// <c>Construct</c>, the step.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie ConstructBuilding", 0);
        BeNervous.Save(w);
        Construct.Save(w);
        SaveStep(w);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie ConstructBuilding", 0);
        BeNervous.Load(r);
        Construct.Load(r);
        LoadStep(r);
    }
}

public sealed partial class Construct
{
    /// <summary>
    /// <c>Construct::Store</c> S 0077ffd0: the tag <c>Movie Construct</c> v0, int phase, int strokes left, float work per
    /// stroke (the remake keeps them in the <see cref="ConstructWork"/> its start makes; one that never started writes
    /// zeros and loads as a work object with zeros, which nothing reads before the next start replaces it).
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie Construct", 0);
        w.Int32(Work?.Phase ?? 0);
        w.Int32(Work?.StrokesLeft ?? 0);
        w.Single(Work?.WorkPerStroke ?? 0f);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie Construct", 0);
        int phase = r.Int32(), strokes = r.Int32();
        float work = r.Single();
        Work = new ConstructWork();
        Work.Restore(phase, strokes, work);
    }
}

public sealed partial class BeNervous
{
    /// <summary>
    /// <c>BeNervous::Store</c> S 007773d0: the tag <c>Movie BeNervous</c> v0, int state.
    /// </summary>
    public override void Save(SaveWriter w)
    {
        w.Section("Movie BeNervous", 0);
        w.Int32(State);
    }

    public override void Load(SaveReader r)
    {
        r.Section("Movie BeNervous", 0);
        State = r.Int32();
    }

    internal void RestoreState(int state) => State = state;
}
