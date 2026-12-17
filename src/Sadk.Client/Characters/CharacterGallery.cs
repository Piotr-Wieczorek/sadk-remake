using System.Globalization;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Formats.Settings;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// <c>core.game.charactergallery {map?, tribe?, clip?, owner?, walkers?, field?, x?, z?, yaw?, pitch?, distance?, view?, lod?,
/// notifiers?, ownPhase?, stats?, back?}</c>: the character layer without a simulation (renderer.md §9). On a map (the first
/// package when <c>map</c> is absent), at its flattest dry spot near the centre (or at <c>x</c>, <c>z</c>): every settler
/// type of a tribe (<c>tribe</c>, Bavarian by default) in a grid playing a clip (<c>clip</c>: a slot name such as
/// <c>WorkLoop0</c>, which each settler resolves to its own animation, or an animation name; <c>Stand</c> by default), every
/// animal type, the ox and the tribe's ship, a row of settlers walking to and fro (<c>walkers</c>, 8 by default) with
/// synthetic motion samples at 10 ticks per second, interpolated per frame, and a row of one settler at growing distances
/// for the levels of detail. <c>field</c> adds that many more walkers on a square field, for measuring, behind the grid or
/// at <c>fieldX</c>, <c>fieldZ</c> from the gallery's centre (far away: the layer's CPU work without drawing them, with
/// <c>notifiers=false</c>).
/// <para>
/// The camera starts on the grid (<c>view=grid</c>), its first settler close up (<c>first</c>), the walkers (<c>walker</c>), the
/// animals and the ox (<c>animals</c>), the ship (<c>ship</c>),
/// the row of levels (<c>lod</c>) or the walking field (<c>field</c>), changed by <c>yaw</c>, <c>pitch</c> (degrees) and <c>distance</c>. Switches: <c>lod</c>
/// (<c>Original</c> or <c>Refined</c>), <c>level</c> (every character draws that level, as the original's
/// <c>Character/ForceLOD</c>), <c>notifiers</c>, <c>ownPhase</c>; <c>stats</c> logs the frame's cost every two seconds;
/// <c>hud=false</c> hides the panel. The map's objects on the gallery's ground are taken away, so nothing hides the cast.
/// For unattended pictures:
/// <code><![CDATA[
/// --emit=core.game.charactergallery?tribe=Egyptian&clip=WorkLoop0 --shot-after=12 --shot=out.png
/// --emit=core.game.charactergallery?view=walker&distance=8 --shot-after=12 --shot=walker.png
/// --emit=core.game.charactergallery?field=1000&view=field&stats=true --shot-after=20 --shot=field.png
/// ]]></code>
/// </para>
/// </summary>
[Mode("core.game.charactergallery")]
public sealed class CharacterGalleryMode : Mode<CharacterGalleryParams>
{
    readonly ModContext ctx;
    CharacterGallery? view;

    public CharacterGalleryMode(ModContext ctx) => this.ctx = ctx;

    protected override object? Enter(CharacterGalleryParams p)
    {
        var rc = new RenderContext(ctx);
        var map = p.Map ?? rc.Vfs.Enumerate(AssetKinds.Map).FirstOrDefault()?.Path;
        view = new CharacterGallery(rc, Intents, map, p);
        return view;
    }

    public override void Exit() => view?.Close();
}

public sealed record CharacterGalleryParams(string? Map = null, string? Tribe = null, string? Clip = null, int? Owner = null,
    int? Walkers = null, int? Field = null, float? FieldX = null, float? FieldZ = null, float? X = null, float? Z = null,
    float? Yaw = null, float? Pitch = null, float? Distance = null,
    string? View = null, string? Lod = null, int? Level = null, bool? Notifiers = null, bool? OwnPhase = null, bool Stats = false,
    bool Hud = true, string? Back = null);

/// <summary>
/// The gallery's node: a map renderer with its character layer, the orbit camera, a HUD (clip, levels of detail, notifiers,
/// walk cycles, back) and the driver that feeds the layer: a synthetic simulation clock of 10 ticks per second, a sample per
/// tick for every walker.
/// </summary>
public sealed partial class CharacterGallery : Node3D
{
    // the gallery's own values (a test driver's, not the original's): ticks per second, walking speed, spacing
    const double TickInterval = 0.1;
    // at most this many ticks per frame; a slower frame drops the rest (the gallery's own, so a slow picture does not
    // spiral into ever longer catch-ups)
    const int MaxTicksPerFrame = 5;
    const float WalkSpeed = 2.5f, Spacing = 2.6f, WalkLength = 14f;

    readonly MapRenderer renderer = null!;
    readonly OrbitCamera camera = null!;
    readonly CharacterGalleryParams p = null!;
    readonly Label report = new()
    {
        AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(460, 0),
        AutoTranslateMode = AutoTranslateModeEnum.Disabled,
    };
    readonly OptionButton clips = new() { AutoTranslateMode = AutoTranslateModeEnum.Disabled };
    readonly List<(long Id, Vector3 From, Vector3 To, float Phase)> walkers = new();
    readonly List<long> grid = new();
    readonly CharacterGalleryStats? stats;
    MapData? map;
    CharacterLayer? layer;
    int tick;
    double accumulator;
    double sinceReport;
    long nextId = 1;
    float aimHeight;
    Vector3 shipAt;

    /// <summary>
    /// The driver's milliseconds (its motion samples handed to the layer) since the statistics last took them.
    /// </summary>
    public double DriverMs { get; set; }

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public CharacterGallery() { }

    public CharacterGallery(RenderContext rc, IntentEmitter intents, string? mapPath, CharacterGalleryParams p)
    {
        Name = "CharacterGallery";
        this.p = p;
        // the driver runs before the renderer's layers in each frame
        ProcessPriority = -1;
        var s = rc.Settings;
        if (p.Lod is { } lod && Enum.TryParse<CharacterLodMode>(lod, true, out var mode)) s.CharacterLod = mode;
        if (p.Notifiers is { } n) s.ObjectVisibility = n;
        if (p.OwnPhase is { } o) s.CharacterOwnPhase = o;
        renderer = new MapRenderer(rc, s);
        AddChild(renderer);
        camera = new OrbitCamera(renderer);
        AddChild(camera);
        BuildHud(intents);
        if (mapPath is null) { report.Text = "!core.game.mapview.nomap"; return; }
        try { map = MapData.Load(rc, mapPath); }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException)
        {
            report.Text = $"{mapPath}: {e.Message}";
            return;
        }
        renderer.Show(map);
        layer = renderer.Layer<CharacterLayer>();
        if (layer is null) { report.Text = "core.game.characters: not registered"; return; }
        layer.Clock = () => new CharacterClock(tick, (float)(accumulator / TickInterval), TickInterval);
        if (p.Level is { } level) layer.ForcedLevel = level;
        Populate(rc);
        if (p.Stats) stats = new CharacterGalleryStats(renderer, layer, this);
        GD.Print(string.Join("\n", ShowReport()));
    }

    public override void _Ready()
    {
        if (stats is not null) AddChild(stats);
        Aim();
    }

    void BuildHud(IntentEmitter intents)
    {
        var hud = new CanvasLayer { Name = "Hud", ProcessMode = ProcessModeEnum.Always, Visible = p.Hud };
        AddChild(hud);
        var ui = UiTheme.Root("Ui");
        hud.AddChild(ui);
        var panel = new PanelContainer { Position = new Vector2(8, 8), ThemeTypeVariation = ThemeVariations.Hud };
        ui.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        var row = new HBoxContainer();
        var back = new Button { Text = "!core.game.mapview.back" };
        back.Pressed += () => intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
        row.AddChild(back);
        row.AddChild(new Label { Text = "!core.game.charactergallery.clip" });
        row.AddChild(clips);
        box.AddChild(row);
        var s = renderer.Settings;
        box.AddChild(Toggle("!core.game.charactergallery.lod", s.CharacterLod == CharacterLodMode.Refined, on =>
        {
            s.CharacterLod = on ? CharacterLodMode.Refined : CharacterLodMode.Original;
            s.NotifyChanged();
        }));
        box.AddChild(Toggle("!core.game.charactergallery.notifiers", s.ObjectVisibility, on => { s.ObjectVisibility = on; s.NotifyChanged(); }));
        box.AddChild(Toggle("!core.game.charactergallery.phase", s.CharacterOwnPhase, on => { s.CharacterOwnPhase = on; s.NotifyChanged(); }));
        box.AddChild(report);
        clips.ItemSelected += i => PlayGrid(clips.GetItemText((int)i));
    }

    static CheckButton Toggle(string text, bool on, Action<bool> changed)
    {
        var b = new CheckButton { Text = text, ButtonPressed = on };
        b.Toggled += v => changed(v);
        return b;
    }

    // ── the cast ────────────────────────────────────────────────────────────────────────────────────────────────────────

    void Populate(RenderContext rc)
    {
        var lib = CharacterLibrary.Of(rc);
        var settings = lib.Settings;
        string tribe = p.Tribe ?? "Bavarian";
        int owner = p.Owner ?? 0;
        int? tribeId = rc.Registry.Entries(Sadk.Engine.Content.BaseKinds.Tribe)
            .FirstOrDefault(e => e.Definition is Sadk.Engine.Content.TribeDef t && t.Name == tribe)?.Id;
        var types = settings.Settlers.Where(c => c.Name.StartsWith(tribe + "_", StringComparison.Ordinal)).Select(c => c.Name).ToList();
        var centre = FindSpot();
        int columns = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(types.Count)));
        // the grid of settler types, facing the camera's default direction (+z)
        float facing = CharacterPose.HeadingTowards(Vector3.Zero, Vector3.Back);
        for (int i = 0; i < types.Count; i++)
        {
            var at = centre + new Vector3((i % columns - (columns - 1) / 2f) * Spacing, 0, -(i / columns) * Spacing);
            Add(new CharacterSpec(CharacterFamily.Settler, types[i], owner, tribeId), at, facing, grid);
        }
        // animals, the ox, the tribe's ship in a row in front of the grid
        var front = centre + new Vector3(-(columns - 1) / 2f * Spacing, 0, 2.5f * Spacing);
        int k = 0;
        foreach (var a in settings.Animals)
            Add(new CharacterSpec(CharacterFamily.Animal, a.Name), front + new Vector3(k++ * Spacing * 1.6f, 0, 0), facing, grid);
        Add(new CharacterSpec(CharacterFamily.Ox, ""), front + new Vector3(k++ * Spacing * 1.6f, 0, 0), facing, grid);
        Add(new CharacterSpec(CharacterFamily.Ship, tribe, owner), front + new Vector3(k * Spacing * 1.6f + 6, 0, 3), facing, grid);
        // the ship rocks with the swell of a ship at rest (ShipFeed: 1)
        layer!.SetInstanceValue(nextId - 1, 1);
        // walkers to the side of the grid
        var side = centre + new Vector3((columns + 1) / 2f * Spacing + 2, 0, 0);
        int count = p.Walkers ?? 8;
        for (int i = 0; i < count && types.Count > 0; i++)
        {
            var from = side + new Vector3(0, 0, -i * 1.6f);
            AddWalker(new CharacterSpec(CharacterFamily.Settler, types[i % types.Count], owner, tribeId), from,
                from + new Vector3(WalkLength, 0, 0), i * 0.37f);
        }
        // the levels of detail: one settler at growing distances, starting behind the grid, going away from the camera
        var lodStart = centre + new Vector3(-(columns + 3) / 2f * Spacing - 4, 0, 0);
        if (types.Count > 0)
        {
            // on a fan, so they stand side by side in the picture
            for (int i = 0; i < LodDistances.Length; i++)
            {
                float d = LodDistances[i];
                Add(new CharacterSpec(CharacterFamily.Settler, types[0], owner, tribeId),
                    lodStart + new Vector3((i - (LodDistances.Length - 1) / 2f) * d * 0.12f, 0, 4 - d), facing, grid);
            }
        }
        // the stage is the cast's ground; the measuring field (below) stands among the map's objects
        ClearStage(lodStart);
        // the measuring field: walkers on a square
        int field = p.Field ?? 0;
        int sideCount = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(field)));
        var fieldOrigin = p.FieldX is not null || p.FieldZ is not null
            ? centre + new Vector3(p.FieldX ?? 0, 0, p.FieldZ ?? 0)
            : centre + new Vector3(-sideCount * 0.6f, 0, -(types.Count / columns + 4) * Spacing - sideCount * 1.4f);
        for (int i = 0; i < field && types.Count > 0; i++)
        {
            var from = fieldOrigin + new Vector3((i % sideCount) * 1.2f, 0, (i / sideCount) * 1.4f);
            AddWalker(new CharacterSpec(CharacterFamily.Settler, types[i % types.Count], i % 8, tribeId), from,
                from + new Vector3(8, 0, 0), i * 0.13f);
        }
        // the clips the grid offers: the settler slots, then every name of the set
        foreach (var name in CharacterSettings.SettlerSlots.Concat(settings.SettlerAnimations.Animations.Select(a => a.Name)).Distinct())
            clips.AddItem(name);
        string clip = p.Clip ?? "Stand";
        for (int i = 0; i < clips.ItemCount; i++)
            if (clips.GetItemText(i) == clip) clips.Select(i);
        PlayGrid(clip);
        shipAt = front + new Vector3(k * Spacing * 1.6f + 6, 0, 3);
        PlaceCamera(centre, side, lodStart, front + new Vector3(k * Spacing * 0.8f + 3, 0, 0), fieldOrigin, sideCount,
            grid.Count > 0 && layer!.Get(grid[0]) is { } firstOne ? firstOne.Current.Position : centre);
    }

    // the map objects on the gallery's ground (the cast's rectangle and the row of levels' line of sight) go
    void ClearStage(Vector3 lodStart)
    {
        if (renderer.Layer<Objects.ObjectLayer>() is not { } objects) return;
        float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
        foreach (var r in layer!.Records)
        {
            var at = r.Current.Position;
            x0 = MathF.Min(x0, at.X); x1 = MathF.Max(x1, at.X);
            z0 = MathF.Min(z0, at.Z); z1 = MathF.Max(z1, at.Z);
        }
        const float margin = 10;
        bool Inside(Vector3 at) =>
            at.X >= x0 - margin && at.X <= x1 + margin && at.Z >= z0 - margin && at.Z <= z1 + margin
            || MathF.Abs(at.X - lodStart.X) < 14 && at.Z > lodStart.Z - 90 && at.Z < lodStart.Z + 10;
        foreach (var id in objects.Records.Where(o => Inside(o.Transform.Origin)).Select(o => o.Id).ToList()) objects.RemoveObject(id);
    }

    /// <summary>
    /// The row of levels: eye distances on both sides of the original's ranges (30, 40, 60) when the camera stands at the
    /// row's start (the gallery's own values).
    /// </summary>
    static readonly float[] LodDistances = { 12, 25, 35, 50, 75 };

    void Add(CharacterSpec spec, Vector3 at, float heading, List<long> into)
    {
        long id = nextId++;
        at.Y = renderer.HeightAt(at.X, at.Z);
        if (layer!.Add(id, spec, tick, new CharacterPose(at, heading))) into.Add(id);
    }

    void AddWalker(CharacterSpec spec, Vector3 from, Vector3 to, float phase)
    {
        long id = nextId++;
        var pose = WalkerPose(from, to, phase, tick);
        if (!layer!.Add(id, spec, tick, pose)) return;
        walkers.Add((id, from, to, phase));
        layer.PlayType(id, AnimationChoice.MovementType(true, false), tick, once: false);
    }

    // where a walker is at a tick: to and fro along its line at the walking speed
    static CharacterPose WalkerPose(Vector3 from, Vector3 to, float phase, int tick)
    {
        float length = from.DistanceTo(to);
        float s = (float)(tick * TickInterval * WalkSpeed) + phase * length;
        float u = s % (2 * length);
        bool back = u > length;
        float along = back ? 2 * length - u : u;
        var pos = from + (to - from) * (along / length);
        return new CharacterPose(pos, CharacterPose.HeadingTowards(back ? to : from, back ? from : to));
    }

    // the clip of the grid: a slot name each settler resolves to its own animation; an animal plays its walk or stand,
    // the ship its move
    void PlayGrid(string clip)
    {
        int slot = -1;
        for (int i = 0; i < CharacterSettings.SettlerSlots.Count; i++)
            if (CharacterSettings.SettlerSlots[i] == clip) slot = i;
        bool walking = clip.StartsWith("Walk", StringComparison.Ordinal) || clip.StartsWith("SwimFwd", StringComparison.Ordinal);
        foreach (var id in grid)
        {
            if (layer!.Get(id) is not { Visual: { } v }) continue;
            switch (v.Family)
            {
                case CharacterFamily.Animal:
                    layer.Play(id, new ClipRequest(walking ? "Walk" : "Stand1", tick, false));
                    break;
                case CharacterFamily.Ship:
                    layer.Play(id, new ClipRequest(walking ? "move" : "idle", tick, false));
                    break;
                default:
                    if (slot >= 0) layer.PlayType(id, slot, tick, once: false);
                    else layer.Play(id, new ClipRequest(clip, tick, false));
                    break;
            }
        }
    }

    // the flattest dry square near the centre (or x, z when given)
    Vector3 FindSpot()
    {
        var g = map!.Geometry;
        if (p.X is not null || p.Z is not null)
        {
            var at = new Vector3(p.X ?? 0, 0, p.Z ?? 0);
            return at with { Y = renderer.HeightAt(at.X, at.Z) };
        }
        var (x0, x1, z0, z1) = g.Extent;
        var mid = new Vector3((x0 + x1) / 2, 0, (z0 + z1) / 2);
        Vector3 best = mid;
        float bestScore = float.MaxValue;
        const float half = 24, step = 12;
        for (float x = x0 + half + 30; x <= x1 - half - 30; x += step)
            for (float z = z0 + half + 30; z <= z1 - half - 30; z += step)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                bool dry = true;
                for (int i = -2; i <= 2 && dry; i++)
                    for (int j = -2; j <= 2; j++)
                    {
                        float h = g.HeightAt(x + i * half / 2, z + j * half / 2);
                        if (h < g.WaterY + 0.5f) { dry = false; break; }
                        lo = MathF.Min(lo, h);
                        hi = MathF.Max(hi, h);
                    }
                if (!dry) continue;
                float score = (hi - lo) + 0.002f * new Vector2(x - mid.X, z - mid.Z).Length();
                if (score < bestScore) { bestScore = score; best = new Vector3(x, 0, z); }
            }
        best.Y = renderer.HeightAt(best.X, best.Z);
        return best;
    }

    void PlaceCamera(Vector3 centre, Vector3 side, Vector3 lodStart, Vector3 animals, Vector3 fieldOrigin, int fieldSide, Vector3 first)
    {
        string view = p.View ?? "grid";
        camera.Pitch = Mathf.DegToRad(35);
        camera.Distance = 30;
        // close views aim at a figure's chest rather than at the ground the orbit camera focuses on
        aimHeight = 0;
        switch (view)
        {
            case "walker":
                camera.Focus = side + new Vector3(WalkLength / 2, 0, 0);
                camera.Distance = 8;
                camera.Pitch = Mathf.DegToRad(15);
                // from behind the walkers' lines, so the animals in front of the grid stay out of the picture
                camera.Yaw = Mathf.DegToRad(200);
                aimHeight = 1;
                break;
            case "first":
                camera.Focus = first;
                camera.Distance = 5;
                camera.Pitch = Mathf.DegToRad(10);
                aimHeight = 1.1f;
                break;
            case "lod":
                // the eye at the row's start, looking along it, low
                camera.Focus = lodStart + new Vector3(0, 0, -30);
                camera.Distance = 34;
                camera.Pitch = Mathf.DegToRad(8);
                break;
            case "animals":
                camera.Focus = animals;
                camera.Distance = 42;
                camera.Pitch = Mathf.DegToRad(30);
                break;
            case "ship":
                camera.Focus = shipAt;
                camera.Distance = 22;
                camera.Pitch = Mathf.DegToRad(25);
                break;
            case "field":
                camera.Focus = fieldOrigin + new Vector3(fieldSide * 0.6f + 4, 0, fieldSide * 0.7f);
                camera.Distance = MathF.Max(40, fieldSide * 1.6f);
                camera.Pitch = Mathf.DegToRad(45);
                break;
            default:
                camera.Focus = centre + new Vector3(0, 0, -4);
                break;
        }
        if (p.Yaw is { } yaw) camera.Yaw = Mathf.DegToRad(yaw);
        if (p.Pitch is { } pitch) camera.Pitch = Mathf.DegToRad(pitch);
        if (p.Distance is { } d) camera.Distance = d;
        camera.Apply();
    }

    // the close views' aim, once the orbit camera has placed itself (its _Ready applies its pose again)
    void Aim()
    {
        if (aimHeight <= 0) return;
        var eye = renderer.Camera.GlobalTransform.Origin;
        renderer.Camera.LookAtFromPosition(eye, camera.Focus + Vector3.Up * aimHeight, Vector3.Up);
    }

    // ── the driver ──────────────────────────────────────────────────────────────────────────────────────────────────────

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (layer is null) return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        accumulator += renderer.Clock.GameDelta;
        if (accumulator > MaxTicksPerFrame * TickInterval) accumulator = MaxTicksPerFrame * TickInterval;
        while (accumulator >= TickInterval)
        {
            accumulator -= TickInterval;
            tick++;
            foreach (var (id, from, to, phase) in walkers) layer.Sample(id, tick, WalkerPose(from, to, phase, tick));
        }
        DriverMs += (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        sinceReport += renderer.Clock.RealDelta;
        if (sinceReport >= 1)
        {
            sinceReport = 0;
            ShowReport();
        }
    }

    List<string> ShowReport()
    {
        var lines = renderer.Report();
        if (layer is not null)
            lines.Insert(0, string.Create(CultureInfo.InvariantCulture, $"tick {tick}, {layer.DrawnCount} of {layer.Count} characters drawn"));
        report.Text = string.Join("\n", lines.Where(l => l.Contains("character", StringComparison.OrdinalIgnoreCase)
            || l.StartsWith("  ", StringComparison.Ordinal) || l.StartsWith("tick", StringComparison.Ordinal)).Take(16));
        return lines;
    }

    /// <summary>
    /// Takes the map away and closes it (the mode was left).
    /// </summary>
    public void Close()
    {
        renderer.Clear();
        map?.Dispose();
        map = null;
    }
}

/// <summary>
/// The gallery's statistics (<c>stats=true</c>; renderer.md §20): after three seconds to settle, every two seconds one log
/// line with the averages since the last: frames per second, the main view's CPU and GPU time, draw calls, primitives, the
/// characters drawn and in batches, and the character layer's own CPU time per frame (interpolation and levels with the
/// proxy nodes' share, batch uploads, visibility bookkeeping), batch uploads, visibility and level changes per frame.
/// </summary>
public sealed partial class CharacterGalleryStats : Node
{
    const double Settle = 3, Window = 2;
    readonly MapRenderer renderer = null!;
    readonly CharacterLayer layer = null!;
    readonly CharacterGallery gallery = null!;
    double clock, window, driver;
    int frames;
    double cpu, gpu, draws, primitives, interpolation, nodes, upload, bookkeeping, uploads, changes, levels, process;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public CharacterGalleryStats() { }

    public CharacterGalleryStats(MapRenderer renderer, CharacterLayer layer, CharacterGallery gallery)
    {
        Name = "Stats";
        this.renderer = renderer;
        this.layer = layer;
        this.gallery = gallery;
    }

    public override void _Ready() => RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        double real = renderer.Clock.RealDelta;
        clock += real;
        var c = layer.TakeCounters();
        double d = gallery.DriverMs;
        gallery.DriverMs = 0;
        if (clock < Settle) return;
        driver += d;
        var main = GetViewport().GetViewportRid();
        frames++;
        window += real;
        cpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(main);
        gpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(main);
        draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        primitives += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        process += Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000;
        interpolation += c.InterpolationMs;
        nodes += c.NodesMs;
        upload += c.UploadMs;
        bookkeeping += c.BookkeepingMs;
        uploads += c.Uploads;
        changes += c.Changes;
        levels += c.LevelChanges;
        if (window < Window) return;
        double n = frames;
        var ci = CultureInfo.InvariantCulture;
        GD.Print(string.Create(ci, $"STATS characters t={clock:0.0}s fps={n / window:0.0} main cpu={cpu / n:0.00}ms gpu={gpu / n:0.00}ms process={process / n:0.00}ms")
                 + string.Create(ci, $" draws={draws / n:0} primitives={primitives / n:0} | characters {layer.DrawnCount}/{layer.Count} drawn, {layer.BatchCount} batches")
                 + string.Create(ci, $" interpolation={interpolation / n:0.000}ms/frame (proxy nodes {nodes / n:0.000}) upload={upload / n:0.000}ms/frame")
                 + string.Create(ci, $" visibility bookkeeping={bookkeeping / n:0.000}ms/frame uploads/frame={uploads / n:0.0}")
                 + string.Create(ci, $" visibility changes/frame={changes / n:0.0} level changes/frame={levels / n:0.0} | samples (driver)={driver / n:0.000}ms/frame"));
        frames = 0;
        window = cpu = gpu = draws = primitives = interpolation = nodes = upload = bookkeeping = uploads = changes = levels = process = driver = 0;
    }
}
