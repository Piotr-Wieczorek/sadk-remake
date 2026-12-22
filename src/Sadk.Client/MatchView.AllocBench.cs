using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Text;
using EventAttribute = System.Diagnostics.Tracing.EventAttribute;
using Core.Game.ReadModel.Queries;
using Core.Game.Rendering.BuildMode;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// The allocation bench's channel (<c>--alloc-bench</c>, <see cref="MatchView"/>): the EventSource <c>AllocBench</c>, which a
/// trace enables by name (<c>dotnet-trace collect --providers AllocBench</c>), so the trace's allocation events fall into the
/// bench's segments and frames by their time stamps (docs/development.md "Allocation bench"). Every event is written through
/// <see cref="EventSource"/>'s overloads that copy no argument to the heap, so the bench's own frames stay free of garbage.
/// </summary>
[EventSource(Name = "AllocBench")]
public sealed class AllocBenchEvents : EventSource
{
    /// <summary>
    /// The one source of the process.
    /// </summary>
    public static readonly AllocBenchEvents Log = new();

    AllocBenchEvents() { }

    /// <summary>
    /// A measured segment begins: its name, its index in the run, 1 while the simulation runs in it, 0 while it is held. (Not
    /// "SegmentStart": EventSource makes a method named ...Start the start event of a task, with activity ids.)
    /// </summary>
    [Event(1, Level = EventLevel.Informational)]
    public void SegmentBegin(string Name, int Index, int SimRunning) => WriteEvent(1, Name, Index, SimRunning);

    /// <summary>
    /// A measured segment ends after its frames.
    /// </summary>
    [Event(2, Level = EventLevel.Informational)]
    public void SegmentEnd(string Name, int Index, int Frames) => WriteEvent(2, Name, Index, Frames);

    /// <summary>
    /// The segment's byte counters: the whole process's (<see cref="GC.GetTotalAllocatedBytes(bool)"/>, precise), the main
    /// thread's (<see cref="GC.GetAllocatedBytesForCurrentThread"/>) and the main thread's worst frame.
    /// </summary>
    [Event(3, Level = EventLevel.Informational)]
    public void SegmentBytes(long TotalAllocated, long MainThread, long WorstFrame) => WriteEvent(3, TotalAllocated, MainThread, WorstFrame);

    /// <summary>
    /// The collections of the segment, by generation (<see cref="GC.CollectionCount"/>).
    /// </summary>
    [Event(4, Level = EventLevel.Informational)]
    public void SegmentCollections(long Gen0, long Gen1, long Gen2) => WriteEvent(4, Gen0, Gen1, Gen2);

    /// <summary>
    /// A measured frame ended: the segment's index, the frame's index in it and the bytes the main thread allocated in the frame.
    /// Informational as the others, so a trace that names the source without a level (<c>--providers AllocBench</c>) has it.
    /// </summary>
    [Event(5, Level = EventLevel.Informational)]
    public void Frame(long Segment, long Index, long MainThreadBytes) => WriteEvent(5, Segment, Index, MainThreadBytes);

    /// <summary>
    /// The bench is done: the number of measured segments. A trace stops on it (<c>--stopping-event-provider-name AllocBench
    /// --stopping-event-event-name BenchEnd</c>) while the game still runs, so the runtime's rundown reaches the trace.
    /// </summary>
    [Event(6, Level = EventLevel.Informational)]
    public void BenchEnd(int Segments) => WriteEvent(6, Segments);
}

public sealed partial class MatchView
{
    /// <summary>
    /// The launch option <c>--alloc-bench[=&lt;folder&gt;]</c> (after Godot's separator), for a match loaded from a save
    /// (<c>--emit=core.game.match?load=&lt;save&gt;</c>): the allocation bench runs over the match and ends the game
    /// (docs/development.md "Allocation bench"). Null without the option; the folder for its results otherwise (empty: the
    /// user folder's <c>alloc-bench</c>).
    /// </summary>
    internal static string? AllocBenchOption()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            if (a == "--alloc-bench") return "";
            if (a.StartsWith("--alloc-bench=", StringComparison.Ordinal)) return a["--alloc-bench=".Length..];
        }
        return null;
    }

    // --alloc-bench-segments=<name,...>: only these measured segments, both groups (null: all)
    static string? AllocBenchSegments()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
            if (a.StartsWith("--alloc-bench-segments=", StringComparison.Ordinal)) return a["--alloc-bench-segments=".Length..];
        return null;
    }

    // --alloc-bench-shots: pictures of the measured running segments' boxes and panels into the bench's folder (a look check:
    // the pictures' garbage falls into the measured frames)
    static bool AllocBenchShots()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
            if (a == "--alloc-bench-shots") return true;
        return false;
    }

    // --alloc-bench-cold-boxes: the info boxes the view keeps dropped as each segment is set up, so a segment's first selection of
    // a box type builds it (docs/remake/mod-api.md M12 "Kept info boxes"); without it every measured selection shows a kept box
    static bool AllocBenchColdBoxes()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
            if (a == "--alloc-bench-cold-boxes") return true;
        return false;
    }

    // the frames per measured segment: 300, or --alloc-bench-frames=<n> for a short run
    static int AllocBenchFrames()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
            if (a.StartsWith("--alloc-bench-frames=", StringComparison.Ordinal) && int.TryParse(a["--alloc-bench-frames=".Length..], out int n) && n > 0)
                return n;
        return 300;
    }

    /// <summary>
    /// The allocation bench (<c>--alloc-bench</c>): a scripted run over the loaded match that measures the managed garbage per
    /// frame. After a warm-up (idle frames, then one unmeasured pass of the panning, zooming, building and interface actions on
    /// ground the measured segments do not pan over) it measures eight segments with the simulation running, then the same
    /// eight with it paused (held, <see cref="Sadk.Presentation.Simulation.SimDriver.Hold"/>: no tick becomes due, while the
    /// scene tree, the input and the commands go on; the player's pause would stop the tree and the world's input with the
    /// simulation): <c>idle</c> (the start view: the local player's first storage building at the start zoom, the camera
    /// stands), <c>pan-new</c> (the camera moved by the scroll step of a 60 Hz frame, S 00786e70, half the arrow keys' speed,
    /// along a lane it has not panned over: east of the home building while running, west while paused), <c>pan-cached</c>
    /// (the same lane again from the same start), <c>zoom</c> (wheel notches through the viewport's input, in and out over the original's zoom steps),
    /// <c>crowded</c> (the home building at the farthest zoom step, most figures in view), <c>build</c> (the info map on; per
    /// second a left click on a free cell, the build menu's button of the first type of its first tab, a click on the site,
    /// its destroy action confirmed, the cancel of a right click) and <c>ui</c> (the home building selected, an info box tab, the
    /// statistics' tabs, the quest log, the pointer over cells) and <c>pan-far</c> (the farthest zoom step, the camera moved at
    /// the arrow keys' speed over ground no other segment shows: running east along the map's top rows, paused south along its
    /// east columns). <c>--alloc-bench-segments=&lt;name,...&gt;</c> measures only the segments named. Every segment starts
    /// after 60 unmeasured frames that set it up. The info boxes the view keeps (docs/remake/mod-api.md M12 "Kept info boxes")
    /// stand from the warm-up on, so every measured selection shows a kept box; <c>--alloc-bench-cold-boxes</c> drops them as
    /// each segment is set up, so its first selection of a box type builds the box (<c>build</c>'s first site, <c>ui</c>'s
    /// home building) and the later ones show it again.
    /// <para>
    /// Per frame it takes the main thread's allocated bytes (<see cref="GC.GetAllocatedBytesForCurrentThread"/>) as the last
    /// node of the frame (the highest process priority), so each value covers one whole frame; per segment the process's bytes
    /// (<see cref="GC.GetTotalAllocatedBytes(bool)"/>, precise) and the collections by generation. The segments' starts, ends,
    /// counters and frames go through <see cref="AllocBenchEvents"/>; the results into <c>frames.csv</c>, <c>segments.csv</c>
    /// and <c>summary.md</c> in the bench's folder. Then the bench writes <see cref="AllocBenchEvents.BenchEnd"/> and ends the
    /// game 20 real seconds later (the time a trace that stops on that event needs for the runtime's rundown).
    /// </para>
    /// </summary>
    sealed partial class AllocBench : Node
    {
        enum Kind { Idle, PanNew, PanCached, Zoom, Crowded, Build, Ui, PanFar }

        // a segment: what it does, whether the simulation runs, the lane's direction for a pan (Godot's x or z), whether it is
        // measured (the warm-up's rehearsal is not), its frames; a far pan's start cell (else the home building's) and its
        // steps a frame in scroll steps (half the arrow keys' speed: 1; the arrow keys': 2, Strafe and MoveForward move twice it)
        sealed record Segment(string Name, Kind Kind, bool Running, Vector3 Lane, bool Measured, int Frames)
        {
            public (float X, float Y) Start { get; init; } = (-1, -1);
            public float Steps { get; init; } = 1;
        }

        const int SettleFrames = 60;
        const double LingerSeconds = 20;
        // the zoom segment's notches, one every ZoomEvery frames: false out (away from the ground), true in
        static readonly bool[] ZoomNotches = { false, true, true, true, true, false, false, false, false, true, false, true };
        const int ZoomEvery = 25;
        const int BuildCycle = 60;

        readonly MatchView view;
        readonly MatchContext c;
        readonly string folder;
        readonly int frames;
        readonly bool shots = AllocBenchShots();
        readonly bool coldBoxes = AllocBenchColdBoxes();

        // the frames pictured with --alloc-bench-shots (the frame before each is drawn): a site selected, its box after the
        // destroy question; the home building's box, its second page, the statistics' tabs, the quest log
        static bool ShotAt(Kind kind, int f) => kind switch
        {
            Kind.Build => f is 44 or 104,
            Kind.Ui => f is 25 or 55 or 100 or 130 or 160 or 190 or 230,
            _ => false,
        };
        readonly List<Segment> segments = new();
        // per measured frame of the run: the main thread's bytes, the real microseconds since the frame before, the ticks
        readonly long[] bytes, realUs;
        readonly int[] ticks;
        readonly List<string> rows = new();
        readonly List<string> log = new();

        // where the bench stands: -2 waiting for the match's first picture and tick, -3 for the home building's cell, -1 the
        // warm-up's idle frames, then the index of the segment; frame counts within the stretch
        int stage = -2, frame;
        bool settling;
        int warmup;
        int measured;
        int frameBase;
        long lastBytes, lastStamp;
        int lastTick;
        // the segment's start counters
        long totalStart, mainStart;
        int gen0Start, gen1Start, gen2Start, tickStart;
        long stampStart;
        // the home building's cell and point, the start zoom, the lane's start point
        MapPos home = MapPos.None;
        Vector3 homePoint, laneFrom;
        float startZoom;
        // the build segment's type, its cells and the frame's cell
        RegistryEntryRef? buildType;
        readonly List<MapPos> buildCells = new();
        int doneSegments;
        double quitAt = double.NaN;

        sealed record RegistryEntryRef(int Id, string Key, Sadk.Engine.Content.BuildingDef Def);

        public AllocBench() { view = null!; c = null!; folder = ""; bytes = realUs = Array.Empty<long>(); ticks = Array.Empty<int>(); }

        public AllocBench(MatchView view, MatchContext context, string folder, int frames, string? only = null)
        {
            Name = "AllocBench";
            ProcessMode = ProcessModeEnum.Always;
            // the last node of every frame: its reading covers the frame's whole work on the main thread
            ProcessPriority = int.MaxValue;
            this.view = view;
            c = context;
            this.folder = folder.Length > 0 ? folder : Path.Combine(OS.GetUserDataDir(), "alloc-bench");
            this.frames = frames;
            warmup = 2 * frames;
            int rehearsal = Math.Max(1, frames / 2);
            // the warm-up's rehearsal: every action once, on a lane north of the home building that no measured pan takes
            var north = new Vector3(0, 0, 1);
            segments.Add(new Segment("rehearsal-pan", Kind.PanNew, true, north, false, rehearsal));
            segments.Add(new Segment("rehearsal-zoom", Kind.Zoom, true, default, false, rehearsal));
            segments.Add(new Segment("rehearsal-build", Kind.Build, true, default, false, Math.Max(rehearsal, BuildCycle)));
            segments.Add(new Segment("rehearsal-ui", Kind.Ui, true, default, false, Math.Max(rehearsal, frames)));
            // the far pan's rehearsal: the farthest zoom at the arrow keys' speed, on the north lane the first rehearsal took
            segments.Add(new Segment("rehearsal-pan-far", Kind.PanFar, true, north, false, rehearsal) { Steps = 2 });
            foreach (bool running in new[] { true, false })
            {
                // a lane of its own per group, so "new" is new ground in both
                var lane = running ? new Vector3(1, 0, 0) : new Vector3(-1, 0, 0);
                segments.Add(new Segment("idle", Kind.Idle, running, default, true, frames));
                segments.Add(new Segment("pan-new", Kind.PanNew, running, lane, true, frames));
                segments.Add(new Segment("pan-cached", Kind.PanCached, running, lane, true, frames));
                segments.Add(new Segment("zoom", Kind.Zoom, running, default, true, frames));
                segments.Add(new Segment("crowded", Kind.Crowded, running, default, true, frames));
                segments.Add(new Segment("build", Kind.Build, running, default, true, frames));
                segments.Add(new Segment("ui", Kind.Ui, running, default, true, frames));
                // the farthest zoom, the arrow keys' speed, ground no other segment shows: running east along the map's top rows
                // from its west edge, held south along its east columns from a third of its height (start as fractions of the map)
                segments.Add(running
                    ? new Segment("pan-far", Kind.PanFar, true, new Vector3(1, 0, 0), true, frames) { Start = (0.04f, 0.11f), Steps = 2 }
                    : new Segment("pan-far", Kind.PanFar, false, new Vector3(0, 0, -1), true, frames) { Start = (0.91f, 0.27f), Steps = 2 });
            }
            // --alloc-bench-segments=<name,...>: only those measured segments (the warm-up and its rehearsal always run)
            if (!string.IsNullOrEmpty(only))
            {
                var names = only.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                segments.RemoveAll(s => s.Measured && Array.IndexOf(names, s.Name) < 0);
            }
            int all = 0;
            foreach (var s in segments) if (s.Measured) all += s.Frames;
            bytes = new long[all];
            realUs = new long[all];
            ticks = new int[all];
        }

        int Tick => c.Host.Clock.Tick;

        public override void _Process(double delta)
        {
            // the reading first: what this node does below falls into the next frame's reading, as every other node's work does
            long now = GC.GetAllocatedBytesForCurrentThread();
            long stamp = Stopwatch.GetTimestamp();
            if (!double.IsNaN(quitAt))
            {
                if (PresentationClock.Current.Real >= quitAt)
                {
                    quitAt = double.PositiveInfinity;
                    GD.Print("alloc-bench: the game ends");
                    c.Intents.Emit(EngineIds.Quit, ("code", 0));
                }
                return;
            }
            if (stage < -1)
            {
                // -2: waiting for the match; -3: for the answer about the home building
                if (stage == -2) Wait();
                lastBytes = now;
                lastStamp = stamp;
                return;
            }
            if (stage == -1)
            {
                // every event of the channel once before the first measured segment, as segment -1, so what a source's first
                // write may make lies outside the measurements
                if (warmup == 2 * frames)
                {
                    AllocBenchEvents.Log.SegmentBegin("warmup", -1, 1);
                    AllocBenchEvents.Log.Frame(-1, 0, 0);
                    AllocBenchEvents.Log.SegmentEnd("warmup", -1, 0);
                    AllocBenchEvents.Log.SegmentBytes(0, 0, 0);
                    AllocBenchEvents.Log.SegmentCollections(0, 0, 0);
                }
                if (--warmup <= 0) Begin(0);
                lastBytes = now;
                lastStamp = stamp;
                return;
            }
            var s = segments[stage];
            if (settling)
            {
                Settle(s, frame);
                if (++frame < SettleFrames) return;
                // the segment's first frame starts after this one: its counters from here, its first action now
                settling = false;
                frame = 0;
                Start(s);
                lastBytes = GC.GetAllocatedBytesForCurrentThread();
                lastStamp = Stopwatch.GetTimestamp();
                lastTick = Tick;
                Act(s, 0);
                return;
            }
            if (s.Measured)
            {
                int at = frameBase + frame;
                long b = now - lastBytes;
                bytes[at] = b;
                realUs[at] = (stamp - lastStamp) * 1_000_000 / Stopwatch.Frequency;
                int t = Tick;
                ticks[at] = t - lastTick;
                lastTick = t;
                AllocBenchEvents.Log.Frame(stage, frame, b);
            }
            lastBytes = now;
            lastStamp = stamp;
            if (++frame < s.Frames)
            {
                Act(s, frame);
                return;
            }
            End(s);
            if (stage + 1 < segments.Count) Begin(stage + 1);
            else Finish();
        }

        // the match's first picture stands and its first tick ran: the home building is asked, then the warm-up
        void Wait()
        {
            if (view.Preparing || view.original is null || view.map is null || Tick < 0) return;
            stage = -3;
            c.Ask(new HomeBuildingCell(c.Seat.Slot), cell =>
            {
                home = cell ?? MapPos.None;
                if (home.IsNone)
                {
                    GD.PrintErr("alloc-bench: the local player has no finished storage building; the bench needs one");
                    quitAt = PresentationClock.Current.Real;
                    return;
                }
                homePoint = view.map!.Geometry.CellCenter(home);
                startZoom = view.original!.Rules.ZoomTarget;
                buildType = FirstBuildType();
                var size = GetViewport().GetVisibleRect().Size;
                Note($"alloc-bench: save tick {Tick}, local player {c.Seat.Slot}, home {home}, start zoom {startZoom}, window {size.X} x {size.Y}, " +
                     $"game speed {c.Host.Clock.GameSpeed}, build type {buildType?.Key ?? "none"}, {frames} frames a segment, warm-up {warmup} frames");
                stage = -1;
            });
        }

        // the first type of the build menu's first tab for the local player's tribe (the menu's first button there)
        RegistryEntryRef? FirstBuildType()
        {
            if (c.Players.TribeOf(c.Seat.Slot) is not { } tribe) return null;
            BuildMenuEntry? first = null;
            foreach (var e in BuildMenuModel.For(tribe, 0))
            {
                if (!e.Enabled) continue;
                if (first is null || e.Tab < first.Tab) first = e;
            }
            return first is null ? null : new RegistryEntryRef(first.Entry.Id, first.Entry.Key, first.Building);
        }

        void Begin(int index)
        {
            stage = index;
            frame = 0;
            settling = true;
        }

        // the segment's 60 frames of set-up: the simulation's state, the camera on the home building, the segment's own
        void Settle(Segment s, int f)
        {
            if (f == 0)
            {
                // the simulation held or let run (SimDriver.Hold): held, no tick becomes due while the scene tree, the input and the
                // commands' answers go on; the player's pause (core.game.pause) would stop the tree and the world's input with it
                if (view.simDriver is { } driver) driver.Hold = !s.Running;
                c.Intents.Emit("core.game.cancel");
                // the panels an interface segment opens closed again, so no segment measures one left open
                if (c.Frame.Target?.Statistics is { Visible: true, Fading: false }) c.Intents.Emit("core.game.statistics");
                if (c.Frame.Target?.QuestLog is { IsOpen: true }) c.Intents.Emit("core.game.quests");
                var build = c.Services.Get<BuildController>();
                if (coldBoxes) build?.Box.DropKept();
                bool wantInfoMap = s.Kind == Kind.Build;
                if (build is not null && build.InfoMap != wantInfoMap) c.Intents.Emit(BuildController.InfoMapAction);
                laneFrom = homePoint;
                if (s.Start.X >= 0 && view.map is { } m)
                {
                    var start = new MapPos((int)(s.Start.X * m.Geometry.Map.Width), (int)(s.Start.Y * m.Geometry.Map.Height));
                    laneFrom = m.Geometry.CellCenter(start);
                    laneFrom.Y = m.Geometry.HeightAt(laneFrom.X, laneFrom.Z);
                    view.original!.MoveFocus(laneFrom);
                }
                else view.FocusCell(home);
                view.original!.Rules.ZoomTarget = s.Kind is Kind.Crowded or Kind.PanFar
                    ? (view.original.Rules.Unlocked ? view.original.Rules.UnlockedZoomMax : view.original.Rules.ZoomMax)
                    : startZoom;
                // the pointer in the middle of the window, over the world
                PointAt(GetViewport().GetVisibleRect().Size / 2);
                if (s.Kind == Kind.Build) AskBuildCells();
            }
            if (f == SettleFrames - 1)
            {
                if (s.Kind is Kind.Crowded or Kind.PanFar) Footprint(s);
                if ((view.simDriver?.Hold ?? true) == s.Running)
                    Note($"alloc-bench: {s.Name}: the simulation is {(view.simDriver?.Hold == true ? "held" : "running")}, not as the segment asks");
                if (c.Frame.Target is { } frame && (frame.Statistics is { Visible: true } || frame.QuestLog is { IsOpen: true }))
                    Note($"alloc-bench: {s.Name}: a panel of the interface segment is still open (statistics {frame.Statistics?.Visible}, quests {frame.QuestLog?.IsOpen})");
            }
        }

        // the ground the view shows: the window's corners cast onto the plane of the focus, in cells of the map
        void Footprint(Segment s)
        {
            if (GetViewport().GetCamera3D() is not { } camera || view.map is not { } m) return;
            var size = GetViewport().GetVisibleRect().Size;
            var plane = new Plane(Vector3.Up, view.original!.Rules.Focus.Y);
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            foreach (var corner in new[] { Vector2.Zero, new Vector2(size.X, 0), new Vector2(0, size.Y), size })
            {
                if (plane.IntersectsRay(camera.ProjectRayOrigin(corner), camera.ProjectRayNormal(corner)) is not { } hit) continue;
                x0 = Math.Min(x0, hit.X); x1 = Math.Max(x1, hit.X); z0 = Math.Min(z0, hit.Z); z1 = Math.Max(z1, hit.Z);
            }
            var g = m.Geometry;
            float cellX = g.CellCenter(new MapPos(1, 0)).X - g.CellCenter(new MapPos(0, 0)).X;
            float cellZ = Math.Abs(g.CellCenter(new MapPos(0, 2)).Z - g.CellCenter(new MapPos(0, 0)).Z) / 2;
            // the map's four corner cells: in the window or not
            int inView = 0;
            foreach (var corner in new[] { new MapPos(0, 0), new MapPos(g.Map.Width - 1, 0), new MapPos(0, g.Map.Height - 1), new MapPos(g.Map.Width - 1, g.Map.Height - 1) })
            {
                var p = g.CellCenter(corner);
                p.Y = g.HeightAt(p.X, p.Z);
                if (!camera.IsPositionBehind(p) && new Rect2(Vector2.Zero, size).HasPoint(camera.UnprojectPosition(p))) inView++;
            }
            Note($"alloc-bench: {s.Name} ({(s.Running ? "running" : "paused")}): the map's corners in the window: {inView} of 4");
            Note($"alloc-bench: {s.Name} ({(s.Running ? "running" : "paused")}): zoom {view.original.Rules.ZoomTarget}, the view's ground " +
                 $"{(x1 - x0) / cellX:F0} x {(z1 - z0) / cellZ:F0} cells at most (map {g.Map.Width} x {g.Map.Height}), lane from {laneFrom}, " +
                 $"{s.Frames * s.Steps * Camera.CameraRules.ScrollStep(CoreGameSettings.ScrollSpeed, 1f / 60f) / (s.Lane.X != 0 ? cellX : cellZ):F0} cells along it");
        }

        // the cells a building of the bench's type can stand on near the home building: one asked around each of five points
        void AskBuildCells()
        {
            buildCells.Clear();
            if (buildType is not { } type) return;
            int[] dx = { 0, 6, 0, -6, 6 }, dy = { 6, 0, -6, 0, -6 };
            for (int i = 0; i < dx.Length; i++)
            {
                var around = new MapPos(home.X + dx[i], home.Y + dy[i]);
                c.Ask(new NearestPlaceableCell(c.Seat.Slot, type.Def, around, 20), cell =>
                {
                    if (cell is { } at && !buildCells.Contains(at)) buildCells.Add(at);
                });
            }
        }

        void Start(Segment s)
        {
            totalStart = GC.GetTotalAllocatedBytes(true);
            gen0Start = GC.CollectionCount(0);
            gen1Start = GC.CollectionCount(1);
            gen2Start = GC.CollectionCount(2);
            tickStart = Tick;
            stampStart = Stopwatch.GetTimestamp();
            mainStart = GC.GetAllocatedBytesForCurrentThread();
            if (s.Measured) AllocBenchEvents.Log.SegmentBegin(s.Name, stage, s.Running ? 1 : 0);
        }

        // the segment's action in its frame f (0 .. Frames − 1), after the frame's reading
        void Act(Segment s, int f)
        {
            if (shots && s.Measured && s.Running && ShotAt(s.Kind, f))
            {
                Directory.CreateDirectory(folder);
                view.GetViewport().GetTexture().GetImage().SavePng(Path.Combine(folder, $"{s.Name}-{f:000}.png"));
            }
            switch (s.Kind)
            {
                case Kind.PanNew:
                case Kind.PanCached:
                case Kind.PanFar:
                    {
                        // the scroll step of a frame at 60 Hz with the player's scroll speed (S 00786e70) times the segment's
                        // steps, along the lane
                        float step = s.Steps * Camera.CameraRules.ScrollStep(CoreGameSettings.ScrollSpeed, 1f / 60f);
                        var p = laneFrom + s.Lane * (step * (f + 1));
                        p.Y = view.map!.Geometry.HeightAt(p.X, p.Z);
                        view.original!.MoveFocus(p);
                        break;
                    }
                case Kind.Zoom:
                    if (f % ZoomEvery == 0 && f / ZoomEvery < ZoomNotches.Length) Wheel(ZoomNotches[f / ZoomEvery]);
                    break;
                case Kind.Build:
                    Build(f);
                    break;
                case Kind.Ui:
                    Ui(f);
                    break;
            }
        }

        // the mouse moved to a point of the window by a motion event, as the player's mouse arrives (on Wayland, where the
        // automation's warp of the pointer does not move it, the motion is what moves the game's pointer: Boot.MoveMouse)
        static void PointAt(Vector2 at) => Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });

        // a left click at a point of the window: the pointer there, the button pressed and released
        static void ClickAt(Vector2 at)
        {
            PointAt(at);
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at, ButtonMask = MouseButtonMask.Left });
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
        }

        // where a cell's point lies in the window, or null behind the camera
        Vector2? ScreenOf(MapPos cell)
        {
            if (GetViewport().GetCamera3D() is not { } camera) return null;
            var p = view.map!.Geometry.CellCenter(cell);
            p.Y = view.map.Geometry.HeightAt(p.X, p.Z);
            return camera.IsPositionBehind(p) ? null : camera.UnprojectPosition(p);
        }

        void ClickCell(MapPos cell)
        {
            if (ScreenOf(cell) is { } at) ClickAt(at);
        }

        // a notch of the wheel at the middle of the window, through the viewport's input as the player's wheel arrives
        void Wheel(bool nearer)
        {
            var at = GetViewport().GetVisibleRect().Size / 2;
            var button = nearer ? MouseButton.WheelUp : MouseButton.WheelDown;
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Factor = 1, Position = at, GlobalPosition = at });
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Factor = 1, Position = at, GlobalPosition = at });
        }

        void Build(int f)
        {
            if (buildCells.Count == 0 || buildType is not { } type) return;
            int step = f % BuildCycle;
            var cell = buildCells[f / BuildCycle % buildCells.Count];
            var build = c.Services.Get<BuildController>();
            switch (step)
            {
                case 0:
                    // a left click on the free cell: the build menu opens there
                    ClickCell(cell);
                    break;
                case 15:
                    // the menu's button of the type (named by the type's key), clicked as the player clicks it
                    if (build is { Menu.Visible: true } && build.Menu.FindChild(type.Key, true, false) is Control { Visible: true } button)
                        ClickAt(button.GetGlobalRect().GetCenter());
                    break;
                case 35:
                    // a left click on the site: it is selected
                    ClickCell(cell);
                    break;
                case 45:
                    // its destroy action, confirmed (the action panel's click)
                    if (build is not null)
                    {
                        var actions = build.Selection.Actions;
                        for (int i = 0; i < actions.Count; i++)
                            if (actions[i] == Selection.GameActions.BuildingDestroy)
                            {
                                c.Intents.Emit("core.game.action", ("button", i + 1), ("confirm", true), ("click", true));
                                break;
                            }
                    }
                    break;
                case 55:
                    c.Intents.Emit("core.game.cancel");
                    break;
            }
        }

        void Ui(int f)
        {
            switch (f)
            {
                case 0:
                    // the home building selected by a left click: its info box
                    ClickCell(home);
                    break;
                case 30:
                    c.Intents.Emit("core.game.infoboxtab", ("page", 1));
                    break;
                case 60:
                    c.Intents.Emit("core.game.cancel");
                    break;
                case 75:
                case 105:
                case 135:
                case 165:
                    c.Intents.Emit("core.game.statistics", ("tab", (f - 75) / 30));
                    break;
                case 195:
                    if (c.Frame.Target?.Statistics is { Visible: true, Fading: false }) c.Intents.Emit("core.game.statistics");
                    break;
                case 210:
                case 240:
                    c.Intents.Emit("core.game.quests");
                    break;
                default:
                    // the pointer over cells around the home building, for the hover's pick and tooltips
                    if (f >= 255 && f % 10 == 5 && ScreenOf(new MapPos(home.X + (f - 255) / 10 - 2, home.Y + 2)) is { } over) PointAt(over);
                    break;
            }
        }

        void End(Segment s)
        {
            long main = GC.GetAllocatedBytesForCurrentThread() - mainStart;
            long total = GC.GetTotalAllocatedBytes(true) - totalStart;
            int g0 = GC.CollectionCount(0) - gen0Start, g1 = GC.CollectionCount(1) - gen1Start, g2 = GC.CollectionCount(2) - gen2Start;
            double ms = (Stopwatch.GetTimestamp() - stampStart) * 1000.0 / Stopwatch.Frequency;
            // the end of the segment's window in a trace: right after the readings, before anything below makes garbage
            if (s.Measured) AllocBenchEvents.Log.SegmentEnd(s.Name, stage, s.Frames);
            if (!s.Measured)
            {
                Note($"alloc-bench: {s.Name} (not measured): {s.Frames} frames, main thread {main} B, process {total} B, gen0/1/2 {g0}/{g1}/{g2}, ticks {Tick - tickStart}");
                return;
            }
            long worst = 0;
            int worstAt = 0;
            var sorted = new long[s.Frames];
            for (int i = 0; i < s.Frames; i++)
            {
                long b = bytes[frameBase + i];
                sorted[i] = b;
                if (b > worst) { worst = b; worstAt = i; }
            }
            Array.Sort(sorted);
            double median = s.Frames % 2 == 1 ? sorted[s.Frames / 2] : (sorted[s.Frames / 2 - 1] + sorted[s.Frames / 2]) / 2.0;
            long sum = 0;
            for (int i = 0; i < s.Frames; i++) sum += bytes[frameBase + i];
            // the counters of the segment that just ended
            AllocBenchEvents.Log.SegmentBytes(total, sum, worst);
            AllocBenchEvents.Log.SegmentCollections(g0, g1, g2);
            string sim = s.Running ? "running" : "paused";
            rows.Add(string.Create(CultureInfo.InvariantCulture,
                $"{stage},{s.Name},{sim},{s.Frames},{sum},{(double)sum / s.Frames:F0},{median:F0},{worst},{worstAt},{total},{g0},{g1},{g2},{Tick - tickStart},{ms:F0},{tickStart}"));
            Note(string.Create(CultureInfo.InvariantCulture,
                $"alloc-bench: {s.Name} ({sim}): {s.Frames} frames, main thread {sum} B ({(double)sum / s.Frames:F0} B a frame, median {median:F0}, worst {worst} at frame {worstAt}), " +
                $"main thread outside the frames' readings {main - sum} B, process {total} B, gen0/1/2 {g0}/{g1}/{g2}, ticks {Tick - tickStart}, {ms:F0} ms"));
            // where a far pan ended: the map's corners in the window there
            if (s.Kind == Kind.PanFar) Footprint(s);
            frameBase += s.Frames;
            measured++;
        }

        void Note(string line)
        {
            GD.Print(line);
            log.Add(line);
        }

        // the results written, the trace's stop event, then the end of the game after the rundown's time
        void Finish()
        {
            try
            {
                Directory.CreateDirectory(folder);
                var csv = new StringBuilder("segment_index,segment,sim,frame,main_bytes,real_us,ticks\n");
                int at = 0, index = 0;
                foreach (var s in segments)
                {
                    if (s.Measured)
                        for (int i = 0; i < s.Frames; i++, at++)
                            csv.Append(CultureInfo.InvariantCulture,
                                $"{index},{s.Name},{(s.Running ? "running" : "paused")},{i},{bytes[at]},{realUs[at]},{ticks[at]}\n");
                    index++;
                }
                File.WriteAllText(Path.Combine(folder, "frames.csv"), csv.ToString());
                File.WriteAllText(Path.Combine(folder, "segments.csv"),
                    "segment_index,segment,sim,frames,main_bytes,main_mean,main_median,main_worst,main_worst_frame,total_allocated,gen0,gen1,gen2,ticks,real_ms,start_tick\n"
                    + string.Join("\n", rows) + "\n");
                var md = new StringBuilder("| segment | sim | frames | main B/frame mean | median | worst | process B | gen0 | gen1 | gen2 | ticks |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
                foreach (var row in rows)
                {
                    var v = row.Split(',');
                    md.Append(CultureInfo.InvariantCulture, $"| {v[1]} | {v[2]} | {v[3]} | {v[5]} | {v[6]} | {v[7]} | {v[9]} | {v[10]} | {v[11]} | {v[12]} | {v[13]} |\n");
                }
                md.Append('\n');
                foreach (var line in log) md.Append(line).Append('\n');
                File.WriteAllText(Path.Combine(folder, "summary.md"), md.ToString());
                GD.Print($"alloc-bench: results in {folder}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                GD.PrintErr($"alloc-bench: the results were not written to {folder}: {e.Message}");
            }
            AllocBenchEvents.Log.BenchEnd(measured);
            doneSegments = measured;
            GD.Print($"alloc-bench: done, {doneSegments} segments; the game ends in {LingerSeconds} s");
            quitAt = PresentationClock.Current.Real + LingerSeconds;
        }
    }
}
