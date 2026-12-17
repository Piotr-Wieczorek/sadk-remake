using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <remarks>
/// The read model at the handoff (docs/remake/sim-boundary.md §4.4): with the ticks on their own thread, the simulation thread
/// fills a frame at the end of each drawing's ticks, before it gives the world back, when the main thread has taken the last
/// frame and a tick or a command changed the world since (<see cref="FramePublication.Publish"/>); the main thread takes it when
/// it takes the world back (<see cref="EndDraw"/>), so the frame it shows and the live world it holds are of the same tick until
/// it runs a command. <see cref="Shown"/> (what <see cref="ISimHost.World"/> returns) reads that frame for the views switched
/// over and the live world for the rest. Without the thread no frame is published unless asked (<see cref="PublishNow"/>), and
/// every read is live. With <see cref="GridPatches"/> on, every record carries its grid changes (<see cref="TickRecord.Grids"/>).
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
    /// off until a consumer reads them.
    /// </summary>
    public bool GridPatches { get; set; }

    public double PublishTotalMs => publication.PublishTotalMs;

    /// <summary>
    /// Serves the one-shot queries and publishes a frame when one is wanted, something reads it (a view or kind switched over, a
    /// standing query) and the world changed: by the thread that holds the world, at the end of a drawing's ticks.
    /// </summary>
    void ServeAndPublish()
    {
        ServeInbox();
        publication.ServeAsked();
        if (!publication.Wanted || worldVersion == publishedVersion || !(shown.RoutesAny || publication.Watched)) return;
        publication.Publish();
        publishedVersion = worldVersion;
    }

    /// <summary>
    /// The main thread takes the newest frame (with the world, at the handoff) and shows it.
    /// </summary>
    void TakeFrame() => shown.Show(publication.TakeFrame());

    /// <summary>
    /// Publishes a frame of the world as it stands and shows it, answering the one-shot queries first: headless runs and tests
    /// (the read model's differential test), on the thread that holds the world.
    /// </summary>
    public IWorldFrame PublishNow()
    {
        TakeWorld();
        ServeInbox();
        publication.ServeAsked();
        publication.Publish();
        publishedVersion = worldVersion;
        TakeFrame();
        return shown.Frame!;
    }

    // a record's grid changes, when they are wanted
    ReadOnlyMemory<GridPatch> PatchesOf(SimEvent[] events) => GridPatches && events.Length > 0 ? patcher.Collect(world, events) : default;
}
