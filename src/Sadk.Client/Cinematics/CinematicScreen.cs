using Core.Game.MapScript;
using Core.Game.Rendering.Avatars;
using Core.Game.Rendering.Minimap;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Audio;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Cinematics;

/// <summary>
/// The cinematic screen (<c>nMenu::Cinematic</c> with its <c>PanelCinematic</c>, camera-input-cutscenes.md §3.8) from its layout
/// <c>game/ui/layout/menucinematic.xml</c> (<see cref="LayoutFile"/>; <c>PanelCinematic::LoadFromXml</c> S 0062dd10): the black
/// desktop, the letterbox bars, the map's name and subtitle (<c>textMissionBlock</c>, under the top bar), the page's caption
/// (<c>textHeadline</c>) and spoken text (<c>textDescription</c>, under the bottom bar: <c>PanelCinematic::Create</c> S 0062dbc0
/// hangs them there), over the world seen through the page's camera path. Its rules are
/// <see cref="Cinematic"/>; this is the view they move (<see cref="ICinematicView"/>).
/// <para>
/// Open, it takes the keyboard and the mouse buttons (<c>OnKeyDown</c> S 005fae80: Escape skips, Space advances, every other key
/// is swallowed; the right button skips as Escape, <c>OnMouseButton1Down</c>), hides the pointer (<c>Cursor.bActive</c>) and the
/// HUD, and the match cannot be paused (<see cref="CurrentMatch.CinematicOpen"/>). It closes into the match with the command
/// <see cref="CinematicFinished"/>, which stands for what <c>OnHide</c> S 005faee0 and <c>nGame::System::EndCinematic</c>
/// S 00782bb0 do to the simulation and the map script (the sacrifices resumed, <c>quest_cinematicDone</c>).
/// </para>
/// <para>
/// The speakers' avatars slide in and out in their slots (<see cref="CinematicSpeakerSlot"/>, <see cref="AvatarView"/>); the panel's
/// minimap shows the cinematic camera's frustum (<see cref="MinimapView"/>). Not built: [TODO] S 005eabd0 the info-map overlay
/// faded out and back. The fog of war is not drawn while the pages play
/// (<see cref="FogOfWar.IFogOfWar.Suspend"/>): <c>CLandscape::SetFogOfWarOverlay(0)</c> S 0068a120 fills the overlay and
/// reveals every block, so the objects the fog hides are shown (the layers follow <see cref="FogOfWar.IFogOfWar.Changed"/>).
/// [deviation] A building whose fog flag is off (its anchor unexplored at the last exploration change over it) is shown too; the
/// original leaves that flag (S 006aa150) as it is.
/// </para>
/// </summary>
[ModApi]
public sealed partial class CinematicScreen : CanvasLayer, ICinematicView
{
    /// <summary>
    /// The screen's layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menucinematic.xml";

    /// <summary>
    /// The reason the screen hides the HUD and the pointer under (<see cref="MatchView.HideHud"/>).
    /// </summary>
    public const string HidingReason = "core.game.cinematic";

    /// <summary>
    /// The canvas layer: above the HUD (0), below the dialogs and overlays (10).
    /// </summary>
    public const int CanvasLayerIndex = 5;

    readonly MatchContext match = null!;
    readonly CutsceneFiles files = null!;
    readonly Func<IGameCommand, bool> submit = null!;
    readonly string mapName = "";
    readonly Control root = null!;
    Control? black, panel, top, bottom, frame;
    Label? headline, description;
    UiTextBlock? mission;
    MinimapView? minimap;
    IDisposable? minimapFeed;
    readonly CinematicSpeakerSlot[] slots = new CinematicSpeakerSlot[2];
    readonly AvatarView?[] avatars = new AvatarView?[2];
    readonly Dictionary<CinematicPart, Tween> tweens = new();
    readonly Dictionary<CinematicPart, bool> shownParts = new();
    IDisposable? hudHiding, pointer, fogOff;
    bool hudFading;
    string caption = "", spoken = "";
    Vector2I builtFor;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public CinematicScreen() { }

    /// <param name="match">the match's shared parts</param>
    /// <param name="files">where the pages' camera paths are found</param>
    /// <param name="mapName">the map's name (<c>C01</c>): the mission block's text keys</param>
    /// <param name="submit">sends a command for the local player</param>
    public CinematicScreen(MatchContext match, CutsceneFiles files, string mapName, Func<IGameCommand, bool> submit)
    {
        this.match = match;
        this.files = files;
        this.mapName = mapName;
        this.submit = submit;
        Name = "Cinematic";
        Layer = CanvasLayerIndex;
        ProcessMode = ProcessModeEnum.Always;
        Model = new Cinematic(this, Locale.FetchMap);
        root = UiTheme.Root("CinematicRoot");
        root.Visible = false;
        AddChild(root);
        slots[0] = new CinematicSpeakerSlot();
        slots[1] = new CinematicSpeakerSlot();
    }

    /// <summary>
    /// The screen's rules: its pages, phase and timers.
    /// </summary>
    public Cinematic Model { get; } = null!;

    /// <summary>
    /// The cinematics this screen closed.
    /// </summary>
    public int Played { get; private set; }

    /// <summary>
    /// The speaker slots (<c>avatar0</c>, <c>avatar1</c>).
    /// </summary>
    public IReadOnlyList<CinematicSpeakerSlot> Speakers => slots;

    /// <summary>
    /// A cinematic closed (after its <see cref="CinematicFinished"/> was sent).
    /// </summary>
    public event Action? Closed;

    public override void _Ready()
    {
        GetViewport().SizeChanged += OnScreenResized;
        Build();
    }

    void OnScreenResized()
    {
        if (ScreenSize() != builtFor) Build();
    }

    Vector2I ScreenSize()
    {
        var size = IsInsideTree() ? GetViewport().GetVisibleRect().Size : new Vector2(1024, 768);
        return new Vector2I(Math.Max(1, (int)size.X), Math.Max(1, (int)size.Y));
    }

    /// <summary>
    /// The panel from its layout for the current screen size (<c>PanelCinematic::Create</c> S 0062dbc0,
    /// <c>PanelCinematic::LoadFromXml</c> S 0062dd10): every value of the layout is a fraction of the screen the original converts
    /// its pixels with (<c>nUi_PixelsToRelativeX/Y</c> S 004aaae0), so the panel is built anew when the screen's size changes.
    /// <list type="bullet">
    /// <item><description><c>blackDesktop</c> and <c>panel</c> (<c>anchor="center"</c>): the whole screen.</description></item>
    /// <item><description><c>barTop</c> (<c>anchor="top"</c>, 107 high) and <c>barBottom</c> (<c>anchor="bottom"</c>, 135 high): the
    /// screen's width (<c>Deployment::ApplyDock</c> S 004bc570 keeps only the height of their size).</description></item>
    /// <item><description>Under <c>barTop</c>: <c>textMissionBlock</c>, a TextBlock at its own <c>pos</c> 10, 45 (pixels, over the
    /// deployment's, <c>Object::LoadFromXml</c> S 004a76c0), 800 × 87, with the panel's <c>textMissionSubFont</c> registered as
    /// <c>_sub</c> (<c>TextBlock::SetFont</c> S 004b7aa0); the <c>miniMap</c>, 182 × 182 at the bar's top right less 20, 20, with
    /// <c>miniMapFrame</c> (208 × 208) centred on it.</description></item>
    /// <item><description>Under <c>barBottom</c>: <c>textHeadline</c> at 23 % of the screen's width, 45, and <c>textDescription</c> at
    /// 23 %, 75 (wrapping at 600).</description></item>
    /// <item><description><c>avatar0</c> and <c>avatar1</c>: the speaker slots (<see cref="CinematicSpeakerSlot"/>), drawn after the
    /// panel's widgets (<c>PanelCinematic::Draw</c> S 0062d560) and not faded with it.</description></item>
    /// </list>
    /// </summary>
    void Build()
    {
        var screenSize = builtFor = ScreenSize();
        var screen = new Vector2(screenSize.X, screenSize.Y);
        var rc = match.Render;
        if (rc.Document(LayoutFile)?.Root is not { } xml)
        {
            GD.PrintErr($"core.game: {LayoutFile} missing; the cinematics show no screen");
            return;
        }
        if (minimap is not null) minimap.GetParent()?.RemoveChild(minimap);
        foreach (var child in root.GetChildren()) child.QueueFree();
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Screen = screen };
        var layout = ui.Templates.Element(xml);
        black = ui.Build(layout.Child("blackDesktop"), root, screen, "picture");
        black.Visible = false;
        var p = layout.Child("panel");
        panel = ui.Build(p, root, screen, "container");
        panel.Visible = false;
        top = ui.Build(p.Child("barTop"), panel, screen, "picture");
        mission = ui.Build<UiTextBlock>(p.Child("textMissionBlock"), top, top.Size);
        mission.SetFont("_sub", p.Attr("textMissionSubFont"));
        bottom = ui.Build(p.Child("barBottom"), panel, screen, "picture");
        headline = (ui.Build(p.Child("textHeadline"), bottom, bottom.Size, "label") as UiNode)?.Label;
        description = (ui.Build(p.Child("textDescription"), bottom, bottom.Size, "label") as UiNode)?.Label;
        // the minimap under barTop and its frame under the minimap: placed here, the minimap made when the screen opens
        var map = p.Child("miniMap");
        var mapRect = map.Rect(top.Size, screen);
        var holder = new Control { Name = "miniMapPlace", Position = mapRect.Position, Size = mapRect.Size, MouseFilter = Control.MouseFilterEnum.Ignore };
        top.AddChild(holder);
        if (minimap is not null) holder.AddChild(minimap);
        frame = ui.Build(p.Child("miniMapFrame"), holder, mapRect.Size, "picture");
        // the speakers: one avatar per slot, over the panel
        for (int i = 0; i < 2; i++)
        {
            var e = p.Child($"avatar{i}");
            var old = slots[i];
            slots[i] = CinematicSpeakerSlot.FromLayout(e);
            if (old.Pending.Length > 0) slots[i].SetSpeaker(old.Pending, old.CurrentFlag);
            var view = avatars[i] = new AvatarView(AvatarModels.Of(rc)) { Name = $"avatar{i}", Dist = slots[i].Dist, Heading = slots[i].Heading, Elevation = slots[i].Elevation };
            view.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            view.Visible = false;
            root.AddChild(view);
        }
        // the fades' last targets and the texts carried over
        foreach (var (part, shown) in shownParts)
        {
            var c = part == CinematicPart.Panel ? panel : part == CinematicPart.BlackDesktop ? black : null;
            if (c is not null) c.Visible = shown;
        }
        foreach (var t in tweens.Where(t => t.Key != CinematicPart.Hud).ToList())
        {
            t.Value.Kill();
            tweens.Remove(t.Key);
        }
        if (Model.Open) SetMission();
        ShowCurrentTexts();
    }

    // PanelCinematic::Update S 0062df00: "<vcenter>" + the map's name + "  <_sub>" + its subtitle (S 007f44b4, S 007f44a8),
    // set without a second lookup (TextBlock::SetText S 004b7dc0, localize false)
    void SetMission()
    {
        if (mission is not null) mission.Text = "<vcenter>" + Locale.FetchMap(mapName) + "  <_sub>" + Locale.FetchMap(mapName + "_sub");
    }

    void ShowCurrentTexts()
    {
        // the caption goes to the headline's text as given (Cinematic::SetText S 005faec0); the shipped keys (B1_0_1_title) are
        // looked up as the text widget looks up a key [inferred]
        if (headline is not null) headline.Text = caption.Length == 0 ? "" : Locale.FetchMap(caption);
        if (description is not null) description.Text = spoken;
    }

    // the minimap of the panel (nMenu::MiniMap with renderfrustrum, the HUD's class: RenderSymbols S 005f5bb0 draws the camera's
    // frustum, DrawCameraFrustum S 005f2a50), made when the screen opens and fed the ticks' events while it is open
    void OpenMinimap()
    {
        if (minimap is not null || top?.GetNodeOrNull<Control>("miniMapPlace") is not { } holder) return;
        var rc = match.Render;
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Screen = builtFor };
        if (rc.Document(LayoutFile)?.Root is not { } xml) return;
        var e = ui.Templates.Element(xml).Child("panel").Child("miniMap");
        var c = match;
        // focus canReceiveFocus="false": the cinematic's minimap takes no clicks
        minimap = new MinimapView(ui, e, rc, c.Map, c.World, c.Local, c.Colours, (_, _, _) => { }, c.Renderer,
            MinimapSymbols.Read(rc.Document(MinimapSymbols.File)), c.Host) { MouseFilter = Control.MouseFilterEnum.Ignore };
        holder.AddChild(minimap);
        holder.MoveChild(minimap, 0);
        minimapFeed = c.Events.OnRecord(r =>
        {
            if (r.Tick < 0 || minimap is null) return;
            foreach (var ev in r.Events.Span) minimap.Note(ev);
        });
    }

    void CloseMinimap()
    {
        minimapFeed?.Dispose();
        minimapFeed = null;
        minimap?.QueueFree();
        minimap = null;
    }

    /// <summary>
    /// <c>menu.startCinematic</c> S 005dd3c0: the screen opens (<c>OnShow</c> S 005fbd30); a screen still open is closed first
    /// without a command [inferred: the simulation's cinematic is still the one begun].
    /// </summary>
    /// <param name="simulationSeconds">the simulation time the match has run</param>
    public void Open(double simulationSeconds)
    {
        if (Model.Open) EndScreen();
        root.Visible = true;
        match.Match.CinematicOpen = true;
        pointer ??= CursorMode.Request(HidingReason, CursorState.Hidden);
        if (panel is null) Build();
        SetMission();
        OpenMinimap();
        foreach (var slot in slots) slot.Clear();
        ShowTexts("", "", CinematicSpeaker.None, CinematicSpeaker.None);
        Model.Show(simulationSeconds);
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (!Model.Open) return;
        float dt = (float)match.Renderer.Clock.RealDelta;
        Model.Update(dt);
        if (!Model.Open) return;
        minimap?.Flush();
        UpdateSpeakers(dt);
    }

    // PanelCinematic::Update S 0062df00 (UpdateFade S 0062d810 per slot) and PanelCinematic::Draw S 0062d560
    // (CinematicSpeakerSlot_Render S 0062d3c0 per slot): only while the panel is drawn
    void UpdateSpeakers(float dt)
    {
        for (int i = 0; i < 2; i++)
        {
            var slot = slots[i];
            slot.Update(dt);
            if (avatars[i] is not { } view) continue;
            bool drawn = slot.Shows && panel is { Visible: true };
            view.Visible = drawn;
            if (!drawn) continue;
            view.AvatarName = slot.Current;
            view.Active = slot.CurrentFlag;
            view.Point = slot.Point(builtFor);
        }
    }

    public void PreloadSpeaker(string name) => AvatarModels.Of(match.Render).Load(name);

    public override void _Input(InputEvent e)
    {
        if (!Model.Open) return;
        switch (e)
        {
            case InputEventKey k:
                if (k.Pressed && !k.Echo)
                {
                    if (k.Keycode == Key.Escape) Model.Skip();
                    else if (k.Keycode == Key.Space) Model.Advance();
                }
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseButton mb:
                if (mb.Pressed && mb.ButtonIndex == MouseButton.Right) Model.Skip();
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    // ICinematicView

    public bool VoicePlaying => AudioService.Current?.System.Voice.Path.Length > 0;

    public void PlayVoice(string key)
    {
        GD.Print($"core.game: cinematic page {Model.CurrentPage + 1}/{Model.Pages.Count} {key}");
        AudioService.Current?.System.Voice.Play(Locale.LanguageFile($"voices/{key}.ogg"));
    }

    public void StopVoice() => AudioService.Current?.System.Voice.Stop();

    public void PlayCutscene(CinematicPage page)
    {
        bool hasCell = !page.Cell.IsNone && page.Cell.X >= 0;
        if (files.Find(page.Cutscene, hasCell) is not { } file)
        {
            GD.PrintErr($"core.game: cinematic page {page.TextKey}: no cutscene file {page.Cutscene}");
            return;
        }
        var path = CutscenePath.Read(file.Code, file.Name, line => GD.PrintErr($"core.game: {line}"));
        if (hasCell) path.Offset(CellFlat(page.Cell));
        match.View.PlayCutscene(path);
    }

    /// <summary>
    /// <c>TerrainGrid::CellToWorldPosFlat</c> S 00687190 in the original's world: <c>x = (4 cx + (cy odd ? 2 : 0)) · stepX + originX</c>,
    /// <c>y = 0</c>, <c>z = 4 cy · stepZ + originZ</c> (the cell's first vertex on its row, at height 0).
    /// </summary>
    Vector3 CellFlat(MapPos cell)
    {
        var g = match.Map.Geometry;
        var v = g.Vertex(4 * cell.X + ((cell.Y & 1) != 0 ? 2 : 0), 4 * cell.Y);
        return new Vector3(v.X, 0f, -v.Z);
    }

    public void StopCutscene() => match.View.StopCutscene();

    public void ShowTexts(string caption, string text, CinematicSpeaker left, CinematicSpeaker right)
    {
        this.caption = caption;
        spoken = text;
        ShowCurrentTexts();
        // Cinematic::Update S 005fb3e0: the first tag to slot 0, the second to slot 1; no tag empties the slot
        slots[0].SetSpeaker(left.Name, left.Flag);
        slots[1].SetSpeaker(right.Name, right.Flag);
    }

    public void Fade(CinematicPart part, bool shown, float seconds)
    {
        if (part == CinematicPart.Hud)
        {
            FadeHud(shown, seconds);
            return;
        }
        shownParts[part] = shown;
        var c = part == CinematicPart.Panel ? panel : black;
        if (c is null) return;
        if (tweens.Remove(part, out var old)) old.Kill();
        if (shown && !c.Visible)
        {
            c.Modulate = new Color(1, 1, 1, 0);
            c.Visible = true;
        }
        if (!c.Visible) return;
        float to = shown ? 1f : 0f;
        if (seconds <= 0f)
        {
            c.Modulate = new Color(1, 1, 1, to);
            c.Visible = shown;
            return;
        }
        var t = CreateTween();
        t.TweenProperty(c, "modulate:a", to, seconds);
        if (!shown) t.TweenCallback(Callable.From(() => c.Visible = false));
        tweens[part] = t;
    }

    // the HUD's root fades (nUi::Object::FadeOut on the game screen's widgets); faded out it is hidden with the pointer and the
    // world's clicks (MatchView.HideHud), faded in it is shown again first
    void FadeHud(bool shown, float seconds)
    {
        var hud = match.Ui;
        if (tweens.Remove(CinematicPart.Hud, out var old)) old.Kill();
        if (shown)
        {
            hudHiding?.Dispose();
            hudHiding = null;
            if (seconds <= 0f)
            {
                hud.Modulate = Colors.White;
                return;
            }
            var t = CreateTween();
            t.TweenProperty(hud, "modulate:a", 1f, seconds);
            tweens[CinematicPart.Hud] = t;
            return;
        }
        if (seconds <= 0f)
        {
            hudHiding ??= match.View.HideHud(HidingReason);
            return;
        }
        hudFading = true;
        var f = CreateTween();
        f.TweenProperty(hud, "modulate:a", 0f, seconds);
        f.TweenCallback(Callable.From(() =>
        {
            hudFading = false;
            if (Model.Open) hudHiding ??= match.View.HideHud(HidingReason);
            hud.Modulate = Colors.White;
        }));
        tweens[CinematicPart.Hud] = f;
    }

    public void Music(bool cinematic)
    {
        if (AudioService.Current is not { } audio) return;
        if (cinematic) audio.MenuMusic.Play("briefing");
        else audio.MenuMusic.Stop();
        audio.System.SetDucking(cinematic);
    }

    public void Overlays(bool cinematic)
    {
        // CLandscape::SetFogOfWarOverlay S 0068a120: the whole map while the pages play
        if (cinematic) fogOff ??= match.Renderer.Services.Get<FogOfWar.IFogOfWar>()?.Suspend();
        else
        {
            fogOff?.Dispose();
            fogOff = null;
        }
        // [TODO] S 005eabd0: the info-map overlay faded out and back
    }

    /// <summary>
    /// The local game speed as the host's clock reports it; set as the match's local time scale
    /// (<see cref="IMatchDriver.SetLocalTimeScale"/>: the ticks per real second, never a command), nothing without the match's
    /// driver service.
    /// </summary>
    public float LocalSpeed
    {
        get => match.Clock.TimeScale;
        set => match.Services.Get<IMatchDriver>()?.SetLocalTimeScale(value);
    }

    public void Close()
    {
        EndScreen();
        Played++;
        GD.Print($"core.game: cinematic closed after {Model.CurrentPage}/{Model.Pages.Count} pages");
        // OnHide S 005faee0: quest_cinematicDone (GameScript_CallQuestCinematicDone S 005b2360), with EndCinematic S 00782bb0 before
        submit(new CinematicFinished());
        Closed?.Invoke();
    }

    // the screen's own state back: the HUD, the pointer, the pause, the music
    void EndScreen()
    {
        foreach (var t in tweens.Values) t.Kill();
        tweens.Clear();
        if (hudFading) hudFading = false;
        match.Ui.Modulate = Colors.White;
        hudHiding?.Dispose();
        hudHiding = null;
        pointer?.Dispose();
        pointer = null;
        fogOff?.Dispose();
        fogOff = null;
        shownParts.Clear();
        if (black is not null) black.Visible = false;
        if (panel is not null) panel.Visible = false;
        foreach (var slot in slots) slot.Clear();
        foreach (var view in avatars)
            if (view is not null) view.Visible = false;
        CloseMinimap();
        root.Visible = false;
        match.Match.CinematicOpen = false;
    }

    public override void _ExitTree()
    {
        if (Model is { Open: true })
        {
            StopVoice();
            Music(false);
            StopCutscene();
        }
        hudHiding?.Dispose();
        hudHiding = null;
        pointer?.Dispose();
        pointer = null;
        CloseMinimap();
        if (GetViewport() is { } v) v.SizeChanged -= OnScreenResized;
    }
}
