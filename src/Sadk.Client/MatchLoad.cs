using System.Diagnostics;

namespace Core.Game.Rendering;

/// <summary>
/// One step of a match's load (<c>MatchView.Load</c>): a progress report, the loading panel's status text (a text key)
/// and the weight that is added to the bar, as <c>EmitTick(text, weight)</c> S 00683b50 reports before the work of its stage;
/// or, with <see cref="Pending"/> and no key, a wait for work that runs on a worker thread (the bar does not move).
/// </summary>
public readonly record struct LoadStep(string? Key, float Weight, Task? Pending = null)
{
    /// <summary>
    /// A wait for <paramref name="work"/>: the load moves past this step once the work is done.
    /// </summary>
    public static LoadStep Await(Task work) => new(null, 0f, work);
}

/// <summary>
/// The stages of the original's load and their weights: <c>EmitTick(text, weight)</c> S 00683b50 adds the weight to the
/// accumulated progress and reports <c>accumulated / 600</c> (the total <c>BuildWorld</c> S 00784d40 sets), clamped to 0..1,
/// to the panel's <c>SetProgress</c> S 0062b2e0, which draws a frame at once. [known] The texts and weights are the emitters'
/// (frontend-screens.md §3.9): <c>nGame::System::BuildScene</c> S 007842e0 (50), <c>S2CG::Scene::Init</c> S 006824c0 (50 for
/// the map renderer, 50 for the config), <c>CCharacterMgr::LoadCharacterDefs</c> S 00694c00 (100),
/// <c>Scene_LoadBuildingsXml</c> S 006821b0 (100), <c>BuildWorld</c> (50 for the rest),
/// <c>TerrainMesh::UpdateVertexPositions</c> S 006bec70 (100 in all) and <c>NLogic::System::PostLoad</c> S 005273d0 (ten times
/// 10).
/// <para>
/// The remake's work is not the original's; each report stands before the remake's counterpart of its stage's work
/// ([inferred]): the scene is the renderer's and the HUD's nodes, the map renderer the map package's read, the characters
/// the shared character library; the config and the building configs have no work of their own (the layers read those
/// tables when they are shown, under the elevation map); the rest is the world's build on a worker thread, the elevation map
/// the layers shown one by one (100 shared among them), the finalizing the feeds and the game screen. [TODO] S 00694c00,
/// S 006821b0: one report per child element (100 divided among them); S 006bec70: one per 16 vertex rows (the remake reports
/// per layer).
/// </para>
/// </summary>
public static class LoadStages
{
    /// <summary>
    /// The total weight (<c>BuildWorld</c> S 00784d40).
    /// </summary>
    public const float Total = 600f;

    /// <summary>
    /// <c>nGame::System::BuildScene</c> S 007842e0.
    /// </summary>
    public static readonly LoadStep Scene = new("!Loading scene...", 50f);

    /// <summary>
    /// <c>S2CG::Scene::Init</c> S 006824c0.
    /// </summary>
    public static readonly LoadStep MapRenderer = new("!Loading maprenderer...", 50f);

    /// <summary>
    /// <c>S2CG::Scene::Init</c> S 006824c0, after the item table.
    /// </summary>
    public static readonly LoadStep Config = new("!Loading config...", 50f);

    /// <summary>
    /// <c>CCharacterMgr::LoadCharacterDefs</c> S 00694c00 (100 in all).
    /// </summary>
    public static readonly LoadStep Characters = new("!Loading characters...", 100f);

    /// <summary>
    /// <c>Scene_LoadBuildingsXml</c> S 006821b0 (100 in all).
    /// </summary>
    public static readonly LoadStep BuildingConfigs = new("!Loading building configs...", 100f);

    /// <summary>
    /// <c>BuildWorld</c> S 00784d40 before the map script and the world file.
    /// </summary>
    public static readonly LoadStep Rest = new("!Loading rest...", 50f);

    /// <summary>
    /// <c>TerrainMesh::UpdateVertexPositions</c> S 006bec70: the text of its reports.
    /// </summary>
    public const string ElevationKey = "!Building Elevation Map...";

    /// <summary>
    /// <c>TerrainMesh::UpdateVertexPositions</c> S 006bec70: the weight of all its reports (<c>TerrainMesh+0xb4</c> = 100,
    /// set by <c>TerrainMesh::Construct</c> S 006bebe0).
    /// </summary>
    public const float Elevation = 100f;

    /// <summary>
    /// <c>NLogic::System::PostLoad</c> S 005273d0: ten reports of this.
    /// </summary>
    public static readonly LoadStep Finalizing = new("!Finalizing world", 10f);
}

/// <summary>
/// A match's load in progress: the steps of <c>MatchView.Load</c>, run to their end at once (<see cref="RunToEnd"/>)
/// or a frame of the loading panel at a time (<see cref="AdvanceToFrame"/>), and the bar's progress, the reports' accumulated
/// weight over <see cref="LoadStages.Total"/> clamped to 0..1 (<c>EmitTick</c> S 00683b50). A step's work runs when the
/// load moves past the step: a report comes before the work of its stage. An exception of a step's work ends the load and
/// reaches the caller as it was thrown.
/// </summary>
public sealed class MatchLoad : IDisposable
{
    readonly IEnumerator<LoadStep> steps;
    readonly Action<string>? trace;
    readonly Stopwatch watch = new();
    float accumulated;
    IDisposable? busy;

    /// <param name="steps">the load's steps</param>
    /// <param name="trace">gets a line per report (the verbose log), or null</param>
    public MatchLoad(IEnumerable<LoadStep> steps, Action<string>? trace = null)
    {
        this.steps = steps.GetEnumerator();
        this.trace = trace;
    }

    /// <summary>
    /// The step the load stands at; its work runs when the load moves on.
    /// </summary>
    public LoadStep Current { get; private set; }

    /// <summary>
    /// The status text of the last report, or null before the first.
    /// </summary>
    public string? Status { get; private set; }

    /// <summary>
    /// The bar: the reports' accumulated weight over the total, 0 to 1.
    /// </summary>
    public float Progress => Math.Clamp(accumulated / LoadStages.Total, 0f, 1f);

    /// <summary>
    /// Whether the load has ended: run to its end, failed, or disposed.
    /// </summary>
    public bool Finished { get; private set; }

    /// <summary>
    /// The time from the load's first step to its end (or to now), the frames between the steps included, in milliseconds.
    /// </summary>
    public long ElapsedMs => watch.ElapsedMilliseconds;

    /// <summary>
    /// Runs the work of the current step and moves to the next; false at the end.
    /// </summary>
    public bool Next()
    {
        if (Finished) return false;
        bool more;
        watch.Start();
        // the busy cursor while the world is built (Game::OnEnter S 005eed00 selects 1 before BuildWorld and 0 after it)
        busy ??= Sadk.Presentation.Ui.UiCursors.BusyWhile();
        try { more = steps.MoveNext(); }
        catch
        {
            Dispose();
            throw;
        }
        if (!more)
        {
            Dispose();
            return false;
        }
        Current = steps.Current;
        if (Current.Key is { } key)
        {
            accumulated += Current.Weight;
            Status = key;
            trace?.Invoke($"loading: {Progress:0.000} {key} at {ElapsedMs} ms");
        }
        return true;
    }

    /// <summary>
    /// Runs the load until the loading panel draws a frame: a report whose status text differs from the last one (stopped
    /// before its work, so the text is on screen while the work runs), or a wait for work not yet done. Reports with the
    /// text already shown move the bar without a frame of their own. False at the end of the load.
    /// </summary>
    public bool AdvanceToFrame()
    {
        while (Current.Pending is not { IsCompleted: false })
        {
            string? shown = Status;
            if (!Next()) return false;
            if (Current.Key is not null && Current.Key != shown) return true;
        }
        return true;
    }

    /// <summary>
    /// Runs the load to its end on the calling thread, blocking on the waits.
    /// </summary>
    public void RunToEnd()
    {
        // WaitAny does not throw for a failed work: the step after the wait takes its result and throws its exception
        while (Next())
            if (Current.Pending is { } work) Task.WaitAny(work);
    }

    /// <summary>
    /// Ends the load where it stands (the steps' enumeration is disposed).
    /// </summary>
    public void Dispose()
    {
        if (Finished) return;
        Finished = true;
        watch.Stop();
        busy?.Dispose();
        Current = default;
        steps.Dispose();
    }
}
