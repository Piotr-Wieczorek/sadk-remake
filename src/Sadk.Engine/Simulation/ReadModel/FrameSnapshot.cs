namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// A published copy of one view (docs/remake/sim-boundary.md §4.4): the base of the snapshot classes the read model's generator
/// writes for <see cref="PublishedAttribute"/> interfaces. A snapshot belongs to one of the three frames of a publication and is
/// refilled in place when that frame is filled again; with the fences on (debug builds, tests) a read of a snapshot whose frame
/// is not the one the main thread holds, or that the frame's last fill left out, throws: a reference kept across frames.
/// </summary>
[ModApi]
public abstract class FrameSnapshot
{
    WorldFrame? frame;
    long generation;

    // the frame the snapshot was last filled for; null for a snapshot outside a publication (a test's, a nested one)
    internal WorldFrame? FilledFor => frame;

    /// <summary>
    /// Called by the generated getters before they answer: throws, with the fences on, when the snapshot is read outside the
    /// frame it was filled for (see the class).
    /// </summary>
    protected void CheckFrame()
    {
        var f = frame;
        if (f is null || !f.Fenced) return;
        if (!f.IsFront || f.Generation != generation)
            throw new InvalidOperationException($"read model fence: a {GetType().Name} of frame {f.Index} (filled for generation {generation}) was read while that frame "
                + (f.IsFront ? $"holds generation {f.Generation}: the entity or view left the frame" : "is not the main thread's")
                + "; a view read from a frame is valid for that frame only (sim-boundary.md §4.4)");
    }

    // whether the snapshot was filled by the frame's fill of this generation
    internal bool StampedFor(long fill) => generation == fill;

    /// <summary>
    /// Marks the snapshot filled for the frame's current fill.
    /// </summary>
    internal void Stamp(WorldFrame owner)
    {
        frame = owner;
        generation = owner.Generation;
    }
}
