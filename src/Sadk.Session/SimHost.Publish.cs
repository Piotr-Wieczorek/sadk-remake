using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <remarks>
/// The read model's publications (docs/remake/sim-boundary.md §4.4): with the ticks on their own thread, the simulation thread
/// fills a frame at a service point between two ticks when the main thread has taken the last frame and a tick or a command
/// changed the world since (<see cref="FramePublication.Publish()"/>); the main thread takes the newest frame at the start of
/// its own frame (<see cref="Advance"/>), without waiting, so what it shows is of a tick near the newest records it took, a
/// frame of its own later than it asked at the latest. <see cref="Shown"/> (what <see cref="ISimHost.World"/> returns) reads
/// that frame for the views switched over and refuses the rest. Without the thread no frame is published unless asked
/// (<see cref="PublishNow"/>), and every read is live. With <see cref="GridPatches"/> on, every record carries its grid changes
/// (<see cref="TickRecord.Grids"/>).
/// </remarks>
public sealed partial class SimHost
{
    readonly ShownWorld shown;
    readonly FramePublication publication;
    readonly GridPatcher patcher;
    // the world's changes (a tick, a gap that ran commands) and the change the last publication shows
    long worldVersion, publishedVersion = -1;

    /// <summary>
    /// The world as the presentation reads it (<see cref="ShownWorld"/>): the published frame for the views switched over while a
    /// frame is shown, the live world otherwise.
    /// </summary>
    public ShownWorld Shown => shown;

    /// <summary>
    /// The world's read model: its frames, standing and one-shot queries (<see cref="FramePublication"/>).
    /// </summary>
    public FramePublication Publication => publication;

    /// <summary>
    /// Whether the records carry the changes of the published grids (<see cref="TickRecord.Grids"/>, <see cref="GridPatcher"/>):
    /// off until a consumer reads them (<see cref="MirrorGrids"/>).
    /// </summary>
    public bool GridPatches { get; set; }

    /// <summary>
    /// The presentation's copy of the published grids, kept current by the records the main thread takes; null until
    /// <see cref="MirrorGrids"/>.
    /// </summary>
    public GridMirror? Grids { get; private set; }

    /// <summary>
    /// Copies the published grids from the world as it stands and keeps the copy current from then on: the records carry their
    /// grid patches (<see cref="GridPatches"/>), the main thread applies them in record order as it takes the records, and
    /// <see cref="Shown"/>'s map reads the copy (<see cref="ShownWorld.ShowGrids"/>). The game calls it once the world is built,
    /// before the ticks run on a thread of their own (it reads the world).
    /// </summary>
    public GridMirror MirrorGrids()
    {
        if (Grids is { } made) return made;
        if (threaded) throw new InvalidOperationException("the grid mirror is made before the simulation thread starts: it copies the world's grids");
        var mirror = new GridMirror(world, patcher.Grids.Values);
        patcher.Drain(world);
        GridPatches = true;
        Grids = mirror;
        shown.ShowGrids(mirror);
        return mirror;
    }

    public double PublishTotalMs => publication.PublishTotalMs;

    /// <summary>
    /// Serves the one-shot queries and publishes a frame when one is wanted, something reads it (a view or kind switched over, a
    /// standing query) and the world changed: by the thread that holds the world, between two ticks.
    /// </summary>
    void ServeAndPublish()
    {
        ServeInbox();
        publication.ServeAsked();
        // nothing new to show: the world stands and every watched query has its answer
        if (!publication.Wanted || worldVersion == publishedVersion && !publication.WatchedChanged) return;
        if (!(shown.RoutesAny || publication.Watched)) return;
        publication.Publish(shown);
        publishedVersion = worldVersion;
    }

    /// <summary>
    /// The main thread takes the newest frame and shows it, with the answers to its questions.
    /// </summary>
    void TakeFrame() => shown.Show(publication.TakeFrame());

    /// <summary>
    /// Publishes a frame of the world as it stands and shows it, answering the one-shot queries first: headless runs and tests
    /// (the read model's differential test), on the thread that holds the world; not while the ticks run on a thread of their
    /// own, which publishes itself.
    /// </summary>
    public IWorldFrame PublishNow()
    {
        if (threaded) throw new InvalidOperationException("the simulation thread publishes the frames itself; PublishNow is the synchronous driver's");
        ServeInbox();
        publication.ServeAsked();
        publication.Publish();
        publishedVersion = worldVersion;
        TakeFrame();
        return shown.Frame!;
    }

    // a record's grid changes, when they are wanted
    // (the grids that track their own changes report them without an event)
    ReadOnlyMemory<GridPatch> PatchesOf(SimEvent[] events) => GridPatches ? patcher.Collect(world, events) : default;

    // the main thread takes a frame's records: their patches into the grid mirror, in record order
    void MirrorRecords(List<TickRecord> records)
    {
        if (Grids is not { } mirror) return;
        foreach (var r in records) mirror.Apply(r.Grids.Span);
    }
}
