using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The match's smaller parts, each installed into the match's view and returning what undoes exactly that
/// (<see cref="MatchView"/> installs them in the original's loading order and undoes them in the reverse order;
/// <see cref="WorldFeeds"/> and <see cref="MatchHud"/> are the larger ones).
/// </summary>
public static class MatchInstallers
{
    /// <summary>
    /// The game screen's audio, after the world is built (<c>GameMusic_Init</c> at the end of <c>BuildWorld</c> S 00784d40): the
    /// listener, the game speed, the pause (<see cref="CurrentMatch.PauseChanged"/>), the music and the map's ambient emitters
    /// (<c>Ambients::PostLoad</c> S 005366f0 → <c>Sound_AddEmitterAtCell</c> S 0078c320). Its undo closes it: the playlist reset, the
    /// emitters gone; a pause still on is ended by the close itself (<c>MatchAudio.Close</c> resumes the sounds first), so the
    /// game screen's end (<see cref="CurrentMatch.End"/>), undone later, finds the sounds resumed either way.
    /// </summary>
    public static IDisposable Audio(MatchContext c, LoadedMap loaded)
    {
        var geometry = c.Geometry;
        var audio = new Sadk.Presentation.Audio.MatchAudio(Sadk.Presentation.Audio.AudioService.Current, c.Host, c.Renderer.Camera,
            (x, z) => geometry.HeightAt(x, z), c.Local);
        c.View.AddChild(audio);
        c.Match.PauseChanged += audio.SetPaused;
        audio.PlaceEmitters(Rendering.Audio.MapAmbients.Emitters(loaded.Map.Ambients, cell => geometry.CellCenter(cell)));
        return new Undo(() =>
        {
            c.Match.PauseChanged -= audio.SetPaused;
            audio.Close();
        });
    }

    /// <summary>
    /// The match's clock: the autosave timer (<c>nGame::Autosave</c>, ticked by <c>nGame::System::Update</c> S 00780d20 every frame),
    /// the tick driver (<see cref="MatchSession"/>) whose records feed the match in the order of the subscriptions, and the debug
    /// panel that shows the session (its close button hides it, the match runs on), with the session's node right after the
    /// panel under the HUD's root. Its undo stops the driver.
    /// </summary>
    /// <param name="c">the match</param>
    /// <param name="published">the view's consumer of each tick record, the first one</param>
    /// <param name="advanced">the view's consumers after a frame's ticks, in order</param>
    /// <param name="showDebug">whether the debug panel shows (<c>debug=true</c>)</param>
    /// <param name="session">the session made</param>
    public static IDisposable Session(MatchContext c, Action<TickRecord> published, Action<FrameTicks>[] advanced, bool showDebug,
                                      out MatchSession session)
    {
        var intents = c.Intents;
        c.View.AddChild(new Autosave(c.Host, c.Match, c.Messages, c.Local, (name, gate) => c.Match.SaveNow(name, gate)));
        c.Ui.AddChild(new QuickSave(c.Host, c.Match, c.Messages, intents, c.Local, c.Params.Back));
        var running = session = new MatchSession(c.Host, c.Match, intents, c.Params.Ticks, c.Params.Log, c.HotkeyClick);
        running.Driver.Published += published;
        foreach (var a in advanced) running.Driver.Advanced += a;
        var debug = new SimDebugView(running, c.Match, intents, new SimDebugParams(), "!core.game.match.title");
        debug.CloseRequested += () => debug.Visible = false;
        debug.Visible = showDebug;
        c.Ui.AddChild(debug);
        c.Ui.AddChild(running);
        return new Undo(() =>
        {
            running.Driver.Published -= published;
            foreach (var a in advanced) running.Driver.Advanced -= a;
            running.Stop();
        });
    }

    /// <summary>
    /// The build mode (the build menu, the placement clicks, the info-map overlay, the selection's boxes;
    /// <see cref="BuildMode.BuildController"/>): fed the tick records after the view, bound as the target of the selection's,
    /// the build mode's and the sacrifice boxes' intents.
    /// </summary>
    public static IDisposable Build(MatchContext c, MatchSession session, WorldFeeds feeds, out BuildMode.BuildController build)
    {
        var made = build = BuildMode.BuildController.ForMatch(c.Renderer, c.Ui, c.Match, c.Intents, c.Host, c.Local, c.Icons, c.HotkeyClick, c.Players, c.MapInfo);
        made.Ships = feeds.Ships;
        made.FocusCell = c.View.FocusCell;
        session.Driver.Published += made.Apply;
        c.View.AddChild(made);
        var bound = c.Handlers.BindBuild(made);
        return new Undo(() =>
        {
            session.Driver.Published -= made.Apply;
            made.Close();
            bound.Dispose();
        });
    }

    /// <summary>
    /// The in-game settings panel (<c>btSettings</c>, the key L): transport priorities, goods distribution, military sliders;
    /// bound as the target of <c>core.game.settings…</c>.
    /// </summary>
    public static IDisposable Settings(MatchContext c)
    {
        var host = c.Host;
        var panel = new Panels.IngameSettingsPanel(c.PanelUi, c.Render.Document(Panels.IngameSettingsPanel.LayoutFile), host, c.Local,
            cmd => host.Submit(cmd).Queued, c.Icons, c.Match, c.Intents, c.HotkeyClick, c.Colours.Palette, c.Players, c.MapInfo, c.Questions);
        c.Ui.AddChild(panel);
        return c.Handlers.BindSettings(panel);
    }
}
