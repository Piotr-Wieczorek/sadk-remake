using Core.Game.MapScript;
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
/// Not built: [TODO] S 0062d7b0 the speakers' avatars (<c>avatar0</c>, <c>avatar1</c>: <c>CinematicSpeakerSlot</c>,
/// <c>InGameAvatar</c>); [TODO] S 0062df00 the panel's minimap (<c>miniMap</c> with the view's frustum, its frame); [TODO]
/// S 005eabd0 the info-map overlay faded out and back. The fog of war is not drawn while the pages play
/// (<see cref="FogOfWar.FogOfWarLayer.Suspend"/>); [TODO] S 0068a120 the objects the fog hides are not shown for it.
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
    Control? black, panel;
    Label? headline, description, missionTitle, missionSub;
    readonly Dictionary<CinematicPart, Tween> tweens = new();
    IDisposable? hudHiding, pointer, fogOff;
    bool hudFading;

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
        Build();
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
    /// A cinematic closed (after its <see cref="CinematicFinished"/> was sent).
    /// </summary>
    [ModApi]
    public event Action? Closed;

    void Build()
    {
        var ui = match.PanelUi;
        if (match.Render.Document(LayoutFile)?.Root is not { } xml)
        {
            GD.PrintErr($"core.game: {LayoutFile} missing; the cinematics show no screen");
            return;
        }
        var layout = ui.Templates.Element(xml);
        var screen = ui.Screen;
        // blackDesktop: the 1 × 1 texel of ui_ingame stretched over the screen (anchor center without a size: the whole parent)
        black = ui.Build(layout.Child("blackDesktop"), root, screen, "picture");
        Stretch(black, Control.LayoutPreset.FullRect, 0);
        black.Visible = false;
        var p = layout.Child("panel");
        panel = ui.Build(p, root, screen, "container");
        Stretch(panel, Control.LayoutPreset.FullRect, 0);
        panel.Visible = false;
        // the letterbox: barTop 107 high over the screen's width, barBottom 135 at its bottom (their slices stretched)
        var top = ui.Build(p.Child("barTop"), panel, screen, "picture");
        Stretch(top, Control.LayoutPreset.TopWide, top.Size.Y);
        var bottom = ui.Build(p.Child("barBottom"), panel, screen, "picture");
        Stretch(bottom, Control.LayoutPreset.BottomWide, bottom.Size.Y);
        // PanelCinematic::Create S 0062dbc0 hangs the texts under the bars: the caption and the spoken text under barBottom, the
        // mission block (and the minimap) under barTop, so their positions are the bars'
        var bottomSize = new Vector2(screen.X, bottom.Size.Y);
        var topSize = new Vector2(screen.X, top.Size.Y);
        headline = (ui.Build(p.Child("textHeadline"), bottom, bottomSize, "label") as UiNode)?.Label;
        description = (ui.Build(p.Child("textDescription"), bottom, bottomSize, "label") as UiNode)?.Label;
        // textMissionBlock (a TextBlock at "10 45", 800 × 87, Head_Garamond): "<vcenter>" + the map's name + "  <_sub>" + its
        // subtitle in the panel's textMissionSubFont, one line centred in the block's height (PanelCinematic::Update S 0062df00)
        var mission = p.Child("textMissionBlock");
        var block = new HBoxContainer { Name = "textMissionBlock", MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.Begin };
        var rect = mission.Rect(topSize, screen);
        block.Position = mission.Pair("pos") ?? rect.Position;
        block.Size = rect.Size;
        top.AddChild(block);
        missionTitle = UiFonts.StyleLayout(new Label { VerticalAlignment = VerticalAlignment.Center, SizeFlagsVertical = Control.SizeFlags.ExpandFill }, mission.Attr("font"));
        missionSub = UiFonts.StyleLayout(new Label { VerticalAlignment = VerticalAlignment.Center, SizeFlagsVertical = Control.SizeFlags.ExpandFill }, p.Attr("textMissionSubFont"));
        block.AddChild(missionTitle);
        block.AddChild(missionSub);
    }

    static void Stretch(Control c, Control.LayoutPreset preset, float height)
    {
        c.SetAnchorsPreset(preset);
        if (preset == Control.LayoutPreset.TopWide) (c.OffsetTop, c.OffsetBottom) = (0, height);
        else if (preset == Control.LayoutPreset.BottomWide) (c.OffsetTop, c.OffsetBottom) = (-height, 0);
        else (c.OffsetLeft, c.OffsetTop, c.OffsetRight, c.OffsetBottom) = (0, 0, 0, 0);
        c.OffsetLeft = 0;
        c.OffsetRight = 0;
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
        if (missionTitle is not null) missionTitle.Text = Locale.FetchMap(mapName);
        if (missionSub is not null) missionSub.Text = "  " + Locale.FetchMap(mapName + "_sub");
        ShowTexts("", "", CinematicSpeaker.None, CinematicSpeaker.None);
        Model.Show(simulationSeconds);
    }

    public override void _Process(double delta)
    {
        if (!Model.Open) return;
        Model.Update((float)match.Renderer.Clock.RealDelta);
    }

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
        // the caption goes to the headline's text as given (Cinematic::SetText S 005faec0); the shipped keys (B1_0_1_title) are
        // looked up as the text widget looks up a key [inferred]
        if (headline is not null) headline.Text = caption.Length == 0 ? "" : Locale.FetchMap(caption);
        if (description is not null) description.Text = text;
    }

    public void Fade(CinematicPart part, bool shown, float seconds)
    {
        if (part == CinematicPart.Hud)
        {
            FadeHud(shown, seconds);
            return;
        }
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
        if (cinematic) fogOff ??= match.Renderer.Layer<FogOfWar.FogOfWarLayer>()?.Suspend();
        else
        {
            fogOff?.Dispose();
            fogOff = null;
        }
        // [TODO] S 005eabd0: the info-map overlay faded out and back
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
        if (black is not null) black.Visible = false;
        if (panel is not null) panel.Visible = false;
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
    }
}
