using Godot;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// A match entered with <c>loading=true</c>: the loading panel over the screen (<see cref="LoadingScreen"/>), drawn alone for
/// one frame, then the match's load (<see cref="MatchView.Loading"/>) a frame at a time: a frame whenever the status text
/// changes, before the work of its stage, and every frame while the world is built on its worker thread; the bar moves by the
/// original's stages (<see cref="LoadStages"/>). After the load the match's view enters the tree under this node, the panel
/// shows <c>!completed</c> at the full bar (S 005eed00) and stays over it through the screen's end
/// (<see cref="LoadingScreen.Finish"/>: the first frames, the sweep of the load's garbage, the wait while a layer still makes
/// its part of the first picture in the background, <see cref="MatchView.Preparing"/>, then the fade over the running match).
/// The match runs under the panel meanwhile, as it runs under the fade.
/// <para>
/// A load that throws is ended and handed to <c>failed</c>. When this node leaves the tree before the view entered it (the
/// mode was left, the game quit), the view is closed (the load ended, a world being built waited for) and freed.
/// </para>
/// </summary>
public sealed partial class MatchLoadingView : Node3D
{
    readonly LoadingScreen? screen;
    readonly Action<Exception>? failed;
    int frames;
    bool entered;

    public MatchLoadingView() { }

    /// <param name="rc">the match's render context (the layouts and their textures)</param>
    /// <param name="view">the match's view, its load not yet run</param>
    /// <param name="failed">gets the exception of a load that threw</param>
    public MatchLoadingView(Sadk.Presentation.Rendering.RenderContext rc, MatchView view, Action<Exception> failed)
    {
        Name = "MatchLoading";
        View = view;
        this.failed = failed;
        screen = LoadingScreen.Of(rc, "core.game.match", "the match's load");
        AddChild(screen);
    }

    /// <summary>
    /// The match's view (in the tree once its load has finished).
    /// </summary>
    public MatchView? View { get; }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (View is null || entered) return;
        // the first frame draws the panel alone
        if (View.Loading.Finished || ++frames < 2) return;
        var load = View.Loading;
        try
        {
            if (load.AdvanceToFrame())
            {
                if (load.Status is { } status && IsInstanceValid(screen)) screen!.SetProgress(status, load.Progress);
                return;
            }
        }
        catch (Exception e)
        {
            GD.PrintErr($"core.game.match: the load failed: {e}");
            failed?.Invoke(e);
            return;
        }
        entered = true;
        AddChild(View);
        GD.Print($"core.game.match: loaded in {load.ElapsedMs} ms, {frames - 1} frames");
        if (!IsInstanceValid(screen)) return;
        screen!.SetProgress(LoadingPanel.CompletedKey, 1f);
        var view = View;
        screen.Finish(() => IsInstanceValid(view) && view.Preparing);
    }

    public override void _ExitTree()
    {
        if (View is null || entered || !IsInstanceValid(View)) return;
        View.Close();
        View.Free();
    }
}
