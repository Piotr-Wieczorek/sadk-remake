using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Presentation.Rendering;

namespace Sadk.Presentation.Ui;

/// <summary>
/// A mode's view whose first picture is still being made in the background (a match's world, the main menu's 3D village): a
/// <see cref="LoadingScreen"/> over it waits while <see cref="Preparing"/> is true, at most <see cref="LoadingScreen.HoldSeconds"/>,
/// before it fades out over the view.
/// </summary>
[ModApi(Since = "0.3")]
public interface IPreparingView
{
    /// <summary>
    /// Whether the view still makes its first picture.
    /// </summary>
    bool Preparing { get; }
}

/// <summary>
/// The loading panel (<see cref="LoadingPanel"/>, <c>menuLoading.xml</c>) on a layer of its own over everything while a part of
/// the game is loaded, and its end: once the part stands under it (<see cref="Finish"/>) the panel stays over it (the remake's
/// own; the original's load has no work left when its panel goes):
/// <list type="number">
/// <item><see cref="FirstFrames"/> frames are drawn under the panel: the renderer's first picture is built in them, the
/// long frames of a part's start.</item>
/// <item>The garbage of the load is swept (<see cref="Sadk.Presentation.Diagnostics.MemorySweep"/>): the pause is behind the
/// panel instead of in the first minute of play.</item>
/// <item>The panel waits while the part still makes its first picture in the background (<see cref="IPreparingView"/>), at
/// most <see cref="HoldSeconds"/>, then shows <c>!completed</c> at the full bar and fades out over the running part
/// (<see cref="LoadingPanel.Complete"/>); the layer frees itself after the fade.</item>
/// </list>
/// A match's load (core.game's <c>MatchLoadingView</c>) and the start of the game (the host, from the first frame of a start on a
/// converted installation to the finished main menu) show it.
/// </summary>
public sealed partial class LoadingScreen : CanvasLayer
{
    /// <summary>
    /// The frames drawn under the panel after the loaded part stands, before the collection.
    /// </summary>
    public const int FirstFrames = 3;

    /// <summary>
    /// The longest the panel waits for the part's background work after the load, in real seconds.
    /// </summary>
    public const double HoldSeconds = 10;

    /// <summary>
    /// The layer the screen is drawn on: over the modes, the overlays and a match's interface.
    /// </summary>
    public const int DrawLayer = 100;

    readonly string what = "", sweep = "";
    Func<bool>? preparing;
    int shown;
    long finishedAt;
    ulong finishedFrame;
    bool collected, done;

    public LoadingScreen() { }

    /// <param name="ui">builds the panel's widgets (the layouts' templates and textures)</param>
    /// <param name="layout">the panel's layout (<see cref="LoadingPanel.LayoutFile"/>); a plain colour without it</param>
    /// <param name="what">who loads, for the log's line (<c>core.game.match</c>)</param>
    /// <param name="sweep">what was loaded, for the sweep's line (<c>the match's load</c>)</param>
    public LoadingScreen(UiBuilder ui, XDocument? layout, string what, string sweep)
    {
        Name = "Loading";
        Layer = DrawLayer;
        this.what = what;
        this.sweep = sweep;
        var root = UiTheme.Root("Ui");
        AddChild(root);
        Panel = new LoadingPanel(ui, layout, ui.Screen);
        root.AddChild(Panel);
    }

    /// <summary>
    /// The screen of a render context: the panel built from its <c>templates.xml</c> and <see cref="LoadingPanel.LayoutFile"/>.
    /// </summary>
    public static LoadingScreen Of(RenderContext rc, string what, string sweep)
    {
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        return new LoadingScreen(ui, rc.Document(LoadingPanel.LayoutFile), what, sweep);
    }

    /// <summary>
    /// The panel; null once it has faded out.
    /// </summary>
    public LoadingPanel? Panel { get; private set; }

    /// <summary>
    /// Whether <see cref="Finish"/> was called.
    /// </summary>
    public bool Finishing => preparing is not null;

    /// <summary>
    /// The panel has faded out and the screen goes (before it is freed).
    /// </summary>
    public event Action? Gone;

    /// <summary>
    /// The status text (a text key) and the bar (<see cref="LoadingPanel.SetProgress"/>).
    /// </summary>
    public void SetProgress(string status, float fraction)
    {
        if (Panel is not null && IsInstanceValid(Panel)) Panel.SetProgress(status, fraction);
    }

    /// <summary>
    /// The loaded part stands under the panel: its first frames, the sweep, the wait while it prepares, then the fade.
    /// </summary>
    /// <param name="preparing">whether the part still makes its first picture (<see cref="IPreparingView"/>)</param>
    public void Finish(Func<bool> preparing)
    {
        if (this.preparing is not null) return;
        this.preparing = preparing;
        // the sweep of the change to the mode under the panel, if it has not run, is left to this screen's own after the first frames
        Sadk.Presentation.Diagnostics.MemorySweep.Cancel();
        finishedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        finishedFrame = Godot.Engine.GetProcessFrames();
    }

    public override void _Process(double delta)
    {
        // the frames under the panel count from the one after the part entered
        if (preparing is null || done || Godot.Engine.GetProcessFrames() == finishedFrame) return;
        if (++shown <= FirstFrames) return;
        if (!collected)
        {
            collected = true;
            Sadk.Presentation.Diagnostics.MemorySweep.Now(sweep);
            return;
        }
        double held = System.Diagnostics.Stopwatch.GetElapsedTime(finishedAt).TotalSeconds;
        if (preparing() && held < HoldSeconds) return;
        done = true;
        GD.Print($"{what}: the loading panel fades {held:0.0} s after the load");
        if (Panel is not null && IsInstanceValid(Panel)) Panel.Complete(End);
        else End();
    }

    void End()
    {
        Panel = null;
        Gone?.Invoke();
        if (IsInstanceValid(this)) QueueFree();
    }
}
