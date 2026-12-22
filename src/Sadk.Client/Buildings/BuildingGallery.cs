using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// <c>core.game.buildinggallery {map?, tribe?, progress?, upgrade?, health?, lod?, flags?, ruins?, door?, work?, demolish?, pauseafter?, focus?, x?,
/// z?, yaw?, pitch?, distance?, stats?, back?}</c>: every building type of a tribe on a map, in a grid on the flattest ground the
/// map has (or around <c>x</c>, <c>z</c>), drawn by the building layer without a simulation (renderer.md §13). The gallery
/// is the layer's source (<see cref="IBuildingSource"/>): <c>progress</c> (0 to 1, default 1) builds every type that far,
/// split into the frame and the main phase by its material counts; <c>upgrade</c> shows the types that have an upgrade
/// that far into it; <c>health</c> sets the hit points (the fire count); <c>lod</c> is a <see cref="BuildingLodMode"/> (without it, the setting <c>&lt;Buildings lod&gt;</c>);
/// <c>flags</c> gives military buildings their flag; <c>ruins</c> adds the tribe's ruins; <c>door</c> and <c>work</c> start the
/// clips; <c>demolish</c> demolishes everything that many seconds (game time) after the start; <c>pauseafter</c> pauses the
/// game that many seconds after the start (the clips and the demolition stop where they are, for pictures); <c>focus</c> frames one type (registry key, gfx name or index);
/// <c>stats</c> prints the frame's cost every two seconds (<see cref="MapViewStats"/>), the fires' and dust's among it. The HUD has a progress slider, the LOD switch
/// and buttons for the clips, demolition and rebuilding. For unattended pictures:
/// <code><![CDATA[
/// --emit=core.game.buildinggallery?tribe=Scots&progress=0.7 --shot-after=12 --shot=scots.png
/// --emit=core.game.buildinggallery?tribe=Bavarian&focus=Sawmill&work=true --shot-after=12 --shot=sawmill.png
/// ]]></code>
/// </summary>
[Mode("core.game.buildinggallery")]
public sealed class BuildingGalleryMode : Mode<BuildingGalleryParams>
{
    readonly ModContext ctx;
    BuildingGallery? view;

    public BuildingGalleryMode(ModContext ctx) => this.ctx = ctx;

    protected override object? Enter(BuildingGalleryParams p)
    {
        var rc = new RenderContext(ctx);
        var map = p.Map ?? rc.Vfs.Enumerate(AssetKinds.Map).FirstOrDefault()?.Path;
        view = new BuildingGallery(rc, Intents, map, p);
        return view;
    }

    public override void Exit() => view?.Close();
}

/// <summary>
/// The building gallery's parameters (<see cref="BuildingGalleryMode"/>).
/// </summary>
public sealed record BuildingGalleryParams(string? Map = null, string? Tribe = null, float? Progress = null, float? Upgrade = null,
    float? Health = null, string? Lod = null, bool Flags = true, bool Ruins = true, bool Door = false, bool Work = false,
    float? Demolish = null, float? PauseAfter = null, string? Focus = null, float? X = null, float? Z = null, float? Yaw = null, float? Pitch = null, float? Distance = null,
    string? Back = null, bool Stats = false, string? Movie = null, string? Effect = null);

/// <summary>
/// The building gallery as a source of buildings: a tribe's types placed on cells, their states made from one construction
/// progress, an upgrade progress, a health and the flag switch.
/// </summary>
public sealed class GalleryBuildings : IBuildingSource
{
    /// <summary>
    /// One placed type.
    /// </summary>
    public sealed record Entry(long Id, string Key, BuildingDef Def, Cell Cell);

    readonly List<Entry> buildings = new();
    readonly List<RemainsSpawn> ruins = new();
    readonly string tribe;
    readonly Color colour;
    IBuildingSink? sink;
    readonly HashSet<long> demolished = new();

    public GalleryBuildings(string tribe, Color colour)
    {
        this.tribe = tribe;
        this.colour = colour;
    }

    public IReadOnlyList<Entry> Buildings => buildings;
    public IReadOnlyList<RemainsSpawn> Ruins => ruins;

    /// <summary>
    /// The construction progress of every type, 0 to 1.
    /// </summary>
    public float Progress { get; set; } = 1;

    /// <summary>
    /// The progress of the upgrade shown on finished types that have one, or null for none.
    /// </summary>
    public float? Upgrade { get; set; }

    public float Health { get; set; } = 1;
    public bool Flags { get; set; } = true;

    public void Place(long id, string key, BuildingDef def, Cell cell) => buildings.Add(new Entry(id, key, def, cell));

    /// <summary>
    /// A ruin of a remains type; <paramref name="building"/> the type whose ground decal it lays (the dead building's), or none.
    /// </summary>
    public void PlaceRuin(long id, string key, Cell cell, string? building = null) =>
        ruins.Add(new RemainsSpawn(id, key, tribe, cell, Building: building));

    public IDisposable Connect(IBuildingSink sink)
    {
        this.sink = sink;
        AddAll();
        return new Connection(this, sink);
    }

    sealed class Connection(GalleryBuildings source, IBuildingSink sink) : IDisposable
    {
        public void Dispose()
        {
            if (source.sink == sink) source.sink = null;
        }
    }

    void AddAll()
    {
        if (sink is null) return;
        foreach (var e in buildings) sink.Add(new BuildingSpawn(e.Id, e.Key, tribe, 0, colour, e.Cell, StateOf(e)));
        foreach (var r in ruins) sink.AddRemains(r);
        demolished.Clear();
    }

    /// <summary>
    /// Sends every building's state again (after a change of the progress, upgrade, health or flags).
    /// </summary>
    public void Refresh()
    {
        if (sink is null) return;
        foreach (var e in buildings)
            if (!demolished.Contains(e.Id)) sink.Update(e.Id, StateOf(e));
    }

    /// <summary>
    /// A type's state: the progress split by its frame and main material counts (a type built at once, construction time
    /// 0 or less, is always finished), the upgrade where it has one, the gallery's own choice of flag (types with
    /// soldiers get an active one with their soldier limit). The upgrade is the type's own <c>upgrade</c>: the gallery has no
    /// match, and the rule <c>village.upgradeTarget</c> answers for a building of one (in a match the layer draws the
    /// target the simulation's <see cref="Sadk.Engine.Simulation.UpgradeStarted"/> names).
    /// </summary>
    public BuildingState StateOf(Entry e)
    {
        var c = e.Def.Construction;
        var (frame, build) = c.ConstructionTime > 0
            ? BuildingRules.SplitProgress(Progress, c.FrameCost.Sum(a => a.Amount), c.Cost.Sum(a => a.Amount))
            : (1f, 1f);
        BuildingUpgrade? upgrade = null;
        if (Upgrade is { } u && frame >= 1 && build >= 1 && e.Def.Military.Upgrade is { IsResolved: true } target
            && target.Definition is BuildingDef td)
        {
            var (uf, ub) = BuildingRules.SplitProgress(u, td.Construction.FrameCost.Sum(a => a.Amount), td.Construction.Cost.Sum(a => a.Amount));
            if (u < 1) upgrade = new BuildingUpgrade(target.Entry!.Key, uf, ub);
        }
        var m = e.Def.Military;
        MilitaryFlagState? flag = Flags && m.SoldierLimit > 0
            ? new MilitaryFlagState(true, m.SoldierLimit, 0, m.TerritoryBuilding, 0)
            : null;
        return new BuildingState { Frame = frame, Build = build, Upgrade = upgrade, Health = Health, Flag = flag };
    }

    public void Doors()
    {
        foreach (var e in buildings) sink?.Door(e.Id);
    }

    public void Work(float seconds)
    {
        foreach (var e in buildings) sink?.Work(e.Id, seconds);
    }

    public void Demolish()
    {
        foreach (var e in buildings)
            if (demolished.Add(e.Id)) sink?.Remove(e.Id, BuildingExit.Demolish);
    }

    /// <summary>
    /// Takes everything away at once and adds it again (new colour slots in the same order, LIFO).
    /// </summary>
    public void Rebuild()
    {
        if (sink is null) return;
        foreach (var e in buildings)
            if (!demolished.Contains(e.Id)) sink.Remove(e.Id, BuildingExit.Vanish);
        foreach (var r in ruins) sink.Remove(r.Id, BuildingExit.Vanish);
        AddAll();
    }
}

/// <summary>
/// The building gallery's node: the map renderer, the orbit camera, the gallery's buildings and a HUD.
/// </summary>
public sealed partial class BuildingGallery : Node3D
{
    /// <summary>
    /// The space the gallery keeps between two buildings' bounds, in world units (the gallery's own value).
    /// </summary>
    const float Gap = 4;

    readonly MapRenderer renderer = null!;
    readonly OrbitCamera camera = null!;
    readonly Label report = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(480, 0) };
    readonly Label progressValue = new();
    GalleryBuildings? source;
    BuildingLayer? layer;
    // the gallery's source on the layer (BuildingLayer.AddSource)
    IDisposable? added;
    MapData? map;
    double sinceReport;
    readonly BuildingGalleryParams start = null!;
    bool startedClips, demolished;
    double shownAt = -1;
    int reports;
    string tribeKey = "";

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public BuildingGallery() { }

    public BuildingGallery(RenderContext rc, IntentEmitter intents, string? mapPath, BuildingGalleryParams p)
    {
        Name = "BuildingGallery";
        start = p;
        renderer = new MapRenderer(rc, rc.Settings);
        AddChild(renderer);
        camera = new OrbitCamera(renderer);
        AddChild(camera);
        var hud = new CanvasLayer { Name = "Hud", ProcessMode = ProcessModeEnum.Always };
        AddChild(hud);
        var ui = UiTheme.Root("Ui");
        hud.AddChild(ui);
        var panel = new PanelContainer { Position = new Vector2(8, 8), ThemeTypeVariation = ThemeVariations.Hud };
        ui.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        var back = new Button { Text = "!core.game.buildinggallery.back" };
        back.Pressed += () => intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
        box.AddChild(back);

        if (mapPath is null) { report.Text = "!core.game.buildinggallery.nomap"; box.AddChild(report); return; }
        report.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        try { map = MapData.Load(rc, mapPath); }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException)
        {
            report.Text = $"{mapPath}: {e.Message}";
            box.AddChild(report);
            return;
        }
        renderer.Show(map);
        if (p.Stats) AddChild(new MapViewStats(renderer));
        layer = renderer.Layer<BuildingLayer>();
        var tribe = FindTribe(map.Registry, p.Tribe);
        if (layer is null || tribe is null)
        {
            report.Text = layer is null ? "no building layer" : $"no tribe {p.Tribe}";
            box.AddChild(report);
            return;
        }
        tribeKey = tribe.Value.Key;
        if (Enum.TryParse<BuildingLodMode>(p.Lod, true, out var lod)) layer.LodMode = lod;
        source = new GalleryBuildings(tribe.Value.Key, OwnerColour(rc))
        {
            Progress = Math.Clamp(p.Progress ?? 1, 0, 1), Upgrade = p.Upgrade, Health = Math.Clamp(p.Health ?? 1, 0, 1), Flags = p.Flags,
        };
        var centre = Lay(map, tribe.Value.Key, tribe.Value.Def, p);
        ClearSites(map);
        added = layer.AddSource(source);
        Frame(map, p, centre);
        Controls(box);
        box.AddChild(report);
        GD.Print(string.Join("\n", renderer.Report()));
    }

    // the tribe by registry key or name (Bavarian, Egyptian, Scots); the first tribe without one
    static (string Key, TribeDef Def)? FindTribe(Sadk.Engine.Registry.Registry registry, string? tribe)
    {
        foreach (var e in registry.Entries(BaseKinds.Tribe))
            if (e.Definition is TribeDef t && (tribe is null || e.Key.Equals(tribe, StringComparison.OrdinalIgnoreCase)
                                                || t.Name.Equals(tribe, StringComparison.OrdinalIgnoreCase)))
                return (e.Key, t);
        return null;
    }

    // player 0's colour of menu.cfg (the military flags' cloth)
    static Color OwnerColour(RenderContext rc)
    {
        string text = "";
        if (rc.Vfs.Find("game/scripts/menu.cfg") is { } e)
        {
            using var s = rc.Vfs.Open(e);
            using var r = new StreamReader(s, System.Text.Encoding.Latin1);
            text = r.ReadToEnd();
        }
        var c = SettlerColours.PlayerColours(text)[0];
        return new Color(c[0], c[1], c[2]);
    }

    /// <summary>
    /// Places the tribe's types (and its ruins) in a grid, spaced by the largest of their bounds, where the ground under
    /// the grid is flattest and dry (or centred on <c>x</c>, <c>z</c>); returns the grid's centre.
    /// </summary>
    Vector3 Lay(MapData m, string tribeKey, TribeDef tribe, BuildingGalleryParams p)
    {
        var g = m.Geometry;
        var types = new List<(string Key, BuildingDef Def)>();
        foreach (var r in tribe.Buildings)
            if (r is { IsResolved: true } && r.Definition is BuildingDef d && types.All(t => t.Key != r.Entry!.Key)) types.Add((r.Entry!.Key, d));
        var ruinKeys = p.Ruins ? m.Registry.Entries(BaseKinds.Remains).Select(e => e.Key).ToList() : new List<string>();
        float size = 8;
        foreach (var (key, _) in types)
            if (layer!.TypeBounds(key, tribeKey) is { } b) size = MathF.Max(size, MathF.Max(b.Size.X, b.Size.Z));
        float spacing = size + Gap;
        int count = types.Count + ruinKeys.Count;
        int columns = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(count)));
        int rows = (count + columns - 1) / columns;
        var offsets = Enumerable.Range(0, count)
            .Select(i => new Vector2((i % columns - (columns - 1) / 2f) * spacing, (i / columns - (rows - 1) / 2f) * spacing)).ToList();
        var centre = p.X is not null || p.Z is not null
            ? new Vector2(p.X ?? 0, p.Z ?? 0)
            : FlattestCentre(g, offsets, size / 2);
        for (int i = 0; i < count; i++)
        {
            var o = centre + offsets[i];
            if (g.CellAt(o.X, o.Y) is not { } cell) continue;
            if (i < types.Count) source!.Place(i + 1, types[i].Key, types[i].Def, cell);
            else
            {
                // the ruin lays the decal of the first shown type that leaves it (bp_setRemains)
                string key = ruinKeys[i - types.Count];
                source!.PlaceRuin(1000 + i, key, cell, types.FirstOrDefault(t => t.Def.Remains?.Entry?.Key == key).Key);
            }
        }
        return new Vector3(centre.X, g.HeightAt(centre.X, centre.Y), centre.Y);
    }

    // the grid centre whose slots lie on the least uneven dry ground: per slot the height range over its footprint
    static Vector2 FlattestCentre(MapGeometry g, List<Vector2> offsets, float radius)
    {
        var (x0, x1, z0, z1) = g.Extent;
        float reachX = offsets.Max(o => MathF.Abs(o.X)) + radius, reachZ = offsets.Max(o => MathF.Abs(o.Y)) + radius;
        var best = new Vector2((x0 + x1) / 2, (z0 + z1) / 2);
        float bestCost = float.MaxValue;
        float step = 4 * g.StepX * 2;
        for (float cz = z0 + reachZ; cz <= z1 - reachZ; cz += step)
            for (float cx = x0 + reachX; cx <= x1 - reachX; cx += step)
            {
                float cost = 0;
                foreach (var o in offsets)
                {
                    float lo = float.MaxValue, hi = float.MinValue;
                    for (int k = 0; k <= 8; k++)
                    {
                        var q = k == 0 ? Vector2.Zero : Vector2.FromAngle(k * Mathf.Tau / 8) * radius;
                        float h = g.HeightAt(cx + o.X + q.X, cz + o.Y + q.Y);
                        lo = MathF.Min(lo, h);
                        hi = MathF.Max(hi, h);
                    }
                    cost += hi - lo + (lo <= g.WaterY ? 1000 : 0);
                    if (cost >= bestCost) break;
                }
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = new Vector2(cx, cz);
                }
            }
        return best;
    }

    /// <summary>
    /// Takes the map objects off the gallery's sites (a match's simulation never builds on them): those within each
    /// type's bounds around its cell.
    /// </summary>
    void ClearSites(MapData m)
    {
        if (renderer.Layer<Objects.ObjectLayer>() is not { } objects) return;
        var sites = new List<(Vector3 Centre, float Radius)>();
        foreach (var e in source!.Buildings)
            if (layer!.TypeBounds(e.Key, tribeKey) is { } b)
                sites.Add((m.Geometry.CellCenter(e.Cell), 0.5f * MathF.Max(b.Size.X, b.Size.Z) + 1));
        foreach (var r in source.Ruins) sites.Add((m.Geometry.CellCenter(r.Cell), 8));
        var gone = objects.Records.Where(o => sites.Any(s =>
        {
            var d = o.Transform.Origin - s.Centre;
            return d.X * d.X + d.Z * d.Z < s.Radius * s.Radius;
        })).Select(o => o.Id).ToList();
        foreach (var id in gone) objects.RemoveObject(id);
    }

    // the camera over the grid, or over the focused type
    void Frame(MapData m, BuildingGalleryParams p, Vector3 centre)
    {
        var focus = centre;
        float distance = MathF.Sqrt(source!.Buildings.Count + source.Ruins.Count) * 30 + 40;
        if (p.Focus is { } f && FocusCell(f) is { } e)
        {
            focus = m.Geometry.CellCenter(e.Cell);
            distance = e.Size * 1.6f + 10;
        }
        camera.Focus = focus;
        camera.Yaw = Mathf.DegToRad(p.Yaw ?? 0);
        camera.Pitch = Mathf.DegToRad(p.Pitch ?? 40);
        camera.Distance = p.Distance ?? distance;
        camera.Apply();
    }

    // a placed type by index, registry key or gfx name, or a ruin by its remains key; its cell and size
    (Cell Cell, float Size)? FocusCell(string focus)
    {
        var e = int.TryParse(focus, out int index) && index >= 0 && index < source!.Buildings.Count ? source.Buildings[index]
            : source!.Buildings.FirstOrDefault(b => b.Key.Equals(focus, StringComparison.OrdinalIgnoreCase)
                                                   || b.Def.GfxName.Equals(focus, StringComparison.OrdinalIgnoreCase));
        if (e is not null) return (e.Cell, layer!.TypeBounds(e.Key, tribeKey) is { } b ? b.Size.Length() : 20);
        var r = source.Ruins.FirstOrDefault(r => r.Remains.Equals(focus, StringComparison.OrdinalIgnoreCase));
        return r is null ? null : (r.Cell, 20);
    }

    void Controls(VBoxContainer box)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = "!core.game.buildinggallery.progress" });
        var slider = new HSlider { MinValue = 0, MaxValue = 1, Step = 0.01, Value = source!.Progress, CustomMinimumSize = new Vector2(220, 0) };
        progressValue.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        progressValue.Text = source.Progress.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        slider.ValueChanged += v =>
        {
            source.Progress = (float)v;
            progressValue.Text = v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            source.Refresh();
        };
        row.AddChild(slider);
        row.AddChild(progressValue);
        box.AddChild(row);

        var lodRow = new HBoxContainer();
        lodRow.AddChild(new Label { Text = "!core.game.buildinggallery.lod" });
        var lod = new OptionButton();
        foreach (var mode in Enum.GetValues<BuildingLodMode>()) lod.AddItem($"!core.game.buildinggallery.lod.{mode}", (int)mode);
        lod.Selected = (int)layer!.LodMode;
        lod.ItemSelected += i => layer.LodMode = (BuildingLodMode)lod.GetItemId((int)i);
        lodRow.AddChild(lod);
        box.AddChild(lodRow);

        var flags = new CheckBox { Text = "!core.game.buildinggallery.flags", ButtonPressed = source.Flags };
        flags.Toggled += on =>
        {
            source.Flags = on;
            source.Refresh();
        };
        box.AddChild(flags);

        var buttons = new HBoxContainer();
        Button Action(string key, Action act)
        {
            var b = new Button { Text = key };
            b.Pressed += act;
            buttons.AddChild(b);
            return b;
        }
        Action("!core.game.buildinggallery.door", source.Doors);
        Action("!core.game.buildinggallery.work", () => source.Work(30));
        Action("!core.game.buildinggallery.demolish", source.Demolish);
        Action("!core.game.buildinggallery.rebuild", source.Rebuild);
        box.AddChild(buttons);
    }

    double lastEffect = double.NegativeInfinity;
    int effectRounds;

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (map is null) return;
        if (source is not null && shownAt < 0) shownAt = renderer.Clock.Game;
        if (source is not null && !demolished && start.Demolish is { } at && renderer.Clock.Game - shownAt >= at)
        {
            demolished = true;
            source.Demolish();
        }
        if (source is not null && start.PauseAfter is { } pause && renderer.Clock.Game - shownAt >= pause && !GetTree().Paused)
            GetTree().Paused = true;
        if (!startedClips && source is not null)
        {
            // the clips start once the buildings are in the tree
            startedClips = true;
            if (start.Door) source.Doors();
            if (start.Work) source.Work(600);
            // movie=<name>: an effect movie on every building at its links (the sacrifice movies at the Sacrifice bone)
            if (start.Movie is { } movie && layer is { } l && renderer.Layer<Particles.ParticleLayer>() is { } particles)
            {
                int played = 0;
                foreach (var b in source.Buildings)
                    if (l.Node(b.Id) is { } node && particles.Play(movie, node, link => l.LinkTransform(b.Id, link) ?? Transform3D.Identity) is { } play)
                    {
                        played++;
                        // the turn each started keyframe's emitter got from its link (EffectMovieElement::Start S 006c6bc0)
                        if (start.Focus is { } f && (b.Key.Equals(f, StringComparison.OrdinalIgnoreCase) || b.Def.GfxName.Equals(f, StringComparison.OrdinalIgnoreCase)))
                            foreach (var e in play.Emitters)
                                if (e is not null && e.IsInsideTree())
                                    GD.Print($"movie {movie} on {b.Key}: {e.Effect} at {e.GlobalPosition}, turned {e.GlobalBasis.GetEuler() * (180f / Mathf.Pi)} (node {node.GlobalBasis.GetEuler() * (180f / Mathf.Pi)})");
                    }
                GD.Print($"movie {movie}: on {played} of {source.Buildings.Count} buildings ({particles.Effects?.Movies.All.Count ?? 0} movies known, {particles.Emitters.Count} emitters, {particles.Movies.Count} playing)");
            }
        }
        // effect=<name>: a one-shot in front of every building each second (a strike's HitDamage)
        if (start.Effect is { } effect && source is not null && layer is { } bl && renderer.Clock.Game - lastEffect >= 1
            && renderer.Layer<Particles.ParticleLayer>() is { } fx)
        {
            lastEffect = renderer.Clock.Game;
            int shots = 0;
            foreach (var b in source.Buildings)
                if (bl.WorldBounds(b.Id) is { } box && fx.OneShot(effect, new Vector3(box.GetCenter().X, box.Position.Y + 2, box.End.Z + 1)) is not null)
                    shots++;
            if (++effectRounds % 5 == 1) GD.Print($"effect {effect}: {shots} one-shots in front of the buildings");
        }
        sinceReport += renderer.Clock.RealDelta;
        if (sinceReport < 1) return;
        sinceReport = 0;
        var lines = new List<string>();
        layer?.Report(lines);
        report.Text = string.Join("\n", lines.Take(14));
        // the layer's counts on the log every few seconds, for unattended runs
        if (++reports % 4 == 0) GD.Print(string.Join("\n", lines.Take(2)));
    }

    /// <summary>
    /// Takes the map away and closes it (the mode was left).
    /// </summary>
    public void Close()
    {
        if (IsInsideTree()) GetTree().Paused = false;
        added?.Dispose();
        added = null;
        renderer.Clear();
        map?.Dispose();
        map = null;
    }
}
