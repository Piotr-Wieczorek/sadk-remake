using Sadk.Engine.Simulation;

namespace Core.Game.Settlers.Kernels;

public partial class SettlerCore
{
    /// <summary>
    /// The unique id read from the settler's record (the original's <c>ctor_ForLoad</c> takes no new id; the record's
    /// <c>Unique</c> sets it, settlers-jobs.md §7).
    /// </summary>
    protected void RestoreUniqueId(long id) => UniqueId = id;
}

public abstract partial class Movie
{
    /// <summary>
    /// The movie's store (virtual slot 1, settlers-jobs.md §7): its section tag, its fields and its sub-movies in the
    /// original's order. The leaf movies keep no state of their own: their slot is the empty function S 0064b9c0 (no tag, no
    /// field), as this default is.
    /// </summary>
    public virtual void Save(SaveWriter w) { }

    /// <summary>
    /// The movie's load (virtual slot 2): reads what <see cref="Save"/> wrote, without starting anything.
    /// </summary>
    public virtual void Load(SaveReader r) { }
}

public abstract partial class MoviePackage
{
    /// <summary>
    /// <c>NMovie::Package::Store</c> S 0077dee0: the int current step, the last field of every package.
    /// </summary>
    protected void SaveStep(SaveWriter w) => w.Int32(CurrentStep);

    protected void LoadStep(SaveReader r) => CurrentStep = r.Int32();

    /// <summary>
    /// A package whose class the remake runs without its own <c>Save</c> (the catapult attack's step is all its state:
    /// its sub-movies store nothing): the tag, version 0, and the step; a mod's package of leaf movies saves itself so.
    /// </summary>
    public void SaveStepOnly(SaveWriter w, string tag)
    {
        w.Section(tag, 0);
        SaveStep(w);
    }

    /// <summary>
    /// Reads what <see cref="SaveStepOnly"/> wrote.
    /// </summary>
    public void LoadStepOnly(SaveReader r, string tag)
    {
        r.Section(tag, 0);
        LoadStep(r);
    }
}
