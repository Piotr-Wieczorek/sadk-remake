using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering;

/// <summary>
/// The match's game screen frame (hud-panels.md §3.5, §3.7; <see cref="Hud.HudFrame"/>) behind every panel, its handlers bound
/// while the match runs, and the selection's marker on the ground; <see cref="AttachPanels"/> builds the frame's widgets
/// (<see cref="Hud.HudWidgets"/>: the selection picture and its buttons, the minimap, the message list, the statistics, the top
/// bar with its drop-downs and their load, save and leave panels, the sacrifice target chooser and bar, the quest log and
/// lines, the chat, and what mods register).
/// </summary>
public sealed class MatchHud : IDisposable
{
    readonly MatchContext c;
    readonly IDisposable bound;

    /// <summary>
    /// The frame at the back of the HUD's root, its handlers bound, and the selection ring.
    /// </summary>
    /// <param name="c">the match</param>
    /// <param name="build">the build mode whose selection the picture and the ring show</param>
    public MatchHud(MatchContext c, BuildMode.BuildController build)
    {
        this.c = c;
        var renderer = c.Renderer;
        Frame = new Hud.HudFrame(c.PanelUi, c.Render.Document(UiLayout.IngameFile), c.Render);
        c.Ui.AddChild(Frame);
        c.Ui.MoveChild(Frame, 0);
        bound = Undo.All(c.Handlers.BindHud(Frame), c.Frame.Bind(Frame));
        // the selection's marker on the ground turns with the simulation's accumulated seconds (SelectionMarker::UpdateDecal S 006b0d00)
        var host = c.Host;
        renderer.AddChild(new Selection.SelectionRing(renderer, build.Selection, c.Local) { SimTime = () => host.Clock.Now });
    }

    public Hud.HudFrame Frame { get; }

    /// <summary>
    /// The frame's widgets from its layout (<c>game</c> of <c>menuingame.xml</c>); nothing without one.
    /// </summary>
    /// <param name="build">the build mode (a statistics row's and a sacrifice bar button's building becomes its selection)</param>
    /// <param name="quests">the quest slots the quest log lists</param>
    public void AttachPanels(BuildMode.BuildController build, Hud.QuestBook quests)
    {
        var world = c.World;
        // the quest log's slots (the victory code's slot 0 is filled before the first record)
        if (world.View<IMapScriptView>() is { } script)
            foreach (var quest in script.Quests) quests.Note(quest, world.Tick);
        var match = c.Match;
        Frame.Paused = () => match.Paused;
        Frame.Shown = () => match.HudShown;
        Frame.Build(c, build, quests);
    }

    /// <summary>
    /// A record's event for the frame's widgets (the statistics' samples, the minimap's changes, the sacrifice effect).
    /// </summary>
    public void Note(SimEvent e, int tick) => Frame.Note(e, tick);

    /// <summary>
    /// After a frame's ticks: the widgets' noted changes drawn (the minimap's).
    /// </summary>
    public void Flush() => Frame.Flush();

    /// <summary>
    /// The frame's handlers lose their target (the match closes); the nodes go with the match's view.
    /// </summary>
    public void Dispose() => bound.Dispose();
}
