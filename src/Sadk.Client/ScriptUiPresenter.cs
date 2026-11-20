using Core.Game.MapScript;
using Core.Game.Rendering.Cinematics;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// The presentation of a map script's requests (<see cref="ScriptUi"/>; docs/remake/lua.md §6.1, sim-boundary.md §5.1).
/// <list type="bullet">
/// <item><description>A cinematic (<c>menu.startCinematic</c> S 005dd3c0, its pages <c>menu.addCinematicPage</c> S 005dd410 and
/// <c>menu.updateCinematic</c> S 005dd5c0) plays on the cinematic screen (<see cref="CinematicScreen"/>), which closes into the
/// match with <see cref="CinematicFinished"/>. Without a screen (<see cref="Install"/> not called) a cinematic is ended at once
/// with that command, its pages' captions posted as messages, as the headless world runner ends it.</description></item>
/// <item><description>A letter (<c>menu.createLetter</c>) becomes a message (type 8, the original's).</description></item>
/// <item><description>The book (<c>menu.openBookDialog</c>, <c>menu.addPage</c>, <c>menu.addPicture</c>) opens the briefing book
/// (<see cref="Hud.BookDialog"/>; its pages become messages without it); <c>menu.addDebriefing</c> and <c>menu.addExtro</c> do
/// nothing in the original (S 0072db80) and emit nothing. A tutorial page
/// (<c>menu.addTutorialPage</c>) goes to the HUD's tutorial panel (<see cref="Hud.TutorialPanel"/>), which takes it from the
/// records itself.</description></item>
/// <item><description>A minimap symbol (<c>menu.addMinimapSymbol(kind, x, y)</c> S 005dd990, <c>menu.removeMinimapSymbol</c>
/// S 005dd9e0; the quest machine's kind 2 at a quest's cell) goes to the HUD minimap's symbol list
/// (<see cref="Minimap.MinimapSymbols"/>). The list is not saved; the map script adds its symbols again after a load.</description></item>
/// </list>
/// Not built, and ignored: action overrides, the quest-list widgets (<c>ui.*</c>), particles. <c>menu.showSacrificeEffect</c> is
/// the HUD's (<see cref="Hud.Sacrifices.SacrificeStartedEffect"/>).
/// </summary>
public sealed class ScriptUiPresenter
{
    readonly Messages.MessageStore messages;
    readonly Func<IGameCommand, bool> submit;
    readonly int localPlayer;
    float tickSeconds;

    /// <param name="messages">the local player's message list</param>
    /// <param name="submit">sends a command for the local player; true when it was queued</param>
    /// <param name="localPlayer">the local player's slot</param>
    public ScriptUiPresenter(Messages.MessageStore messages, Func<IGameCommand, bool> submit, int localPlayer)
    {
        this.messages = messages;
        this.submit = submit;
        this.localPlayer = localPlayer;
    }

    /// <summary>
    /// The minimap's symbol list the scripts' symbols go to (the HUD's minimap), or null before it is built.
    /// </summary>
    public Func<Minimap.MinimapSymbols?>? MinimapSymbols { get; set; }

    /// <summary>
    /// The briefing book, once installed (<see cref="Install"/>).
    /// </summary>
    public Hud.BookDialog? Book { get; private set; }

    /// <summary>
    /// The cinematic screen, once installed (<see cref="Install"/>).
    /// </summary>
    public CinematicScreen? Cinematics { get; private set; }

    /// <summary>
    /// The screens the requests are shown on, in the match's view: the cinematic screen with the map's camera paths, the book.
    /// </summary>
    /// <param name="c">the match's shared parts</param>
    /// <param name="map">the map as loaded: its name and its package's cutscene files</param>
    /// <returns>what removes the screens again</returns>
    public Action Install(MatchContext c, LoadedMap map)
    {
        tickSeconds = c.TickSeconds;
        var name = map.Script is { } s ? Path.GetFileNameWithoutExtension(s.Name) : Path.GetFileNameWithoutExtension(map.Ref.Path);
        var screen = Cinematics = new CinematicScreen(c, new CutsceneFiles(name, map.ScriptFiles, c.Render.Vfs), name, submit);
        c.View.AddChild(screen);
        var book = Book = new Hud.BookDialog(c.PanelUi, () => name);
        c.Ui.AddChild(book);
        return () =>
        {
            Cinematics = null;
            Book = null;
            if (Godot.GodotObject.IsInstanceValid(screen)) screen.QueueFree();
            if (Godot.GodotObject.IsInstanceValid(book)) book.QueueFree();
        };
    }

    /// <summary>
    /// The message type pages are posted with when there is no screen for them: the type of the quest messages (7). A remake
    /// stand-in, not the original's behaviour: the original's pages are no messages.
    /// </summary>
    public static int PageMessageType => 7;

    /// <summary>
    /// The message type letters are posted with: [known] <c>menu.createLetter</c> S 005da720 →
    /// <c>PlayerMessages_SendLetterToPlayer</c> S 005c05b0 → <c>Messages::AddWithText2(8, text, "")</c>, type 8 with the script's
    /// text as given (the type of the original's other letter, <c>!DEFEAT</c>). Open: the original addresses the letter to the
    /// active screen's player (+0xfff4), not necessarily the local one (quests-sacrifices-stats.md open item 5).
    /// </summary>
    public static int LetterMessageType => 8;

    /// <summary>
    /// The cinematics ended at once for want of a screen.
    /// </summary>
    public int CinematicsSkipped { get; private set; }

    /// <summary>
    /// One tick's events, in order.
    /// </summary>
    /// <param name="events">the tick's events</param>
    /// <param name="tick">the tick (the simulation time the cinematic screen's start reads)</param>
    public void Apply(ReadOnlySpan<SimEvent> events, int tick = 0)
    {
        bool skip = false;
        foreach (var e in events)
        {
            if (e is not ScriptUi u || (u.Player >= 0 && u.Player != localPlayer)) continue;
            switch (u.Function)
            {
                case "menu.startCinematic":
                    if (Cinematics is { } screen) screen.Open(Math.Max(0, tick) * (double)tickSeconds);
                    else skip = true;
                    break;
                case "menu.addCinematicPage":
                    var page = new CinematicPage(u.Text(0), u.Text(1), u.Text(2), new MapPos(u.Int(3, -1), u.Int(4, -1)));
                    if (Cinematics is { Model.Open: true } open) open.Model.AddPage(page);
                    else Post(page.Caption, PageMessageType, page.Cell);
                    break;
                case "menu.updateCinematic":
                    Cinematics?.Model.Update(0f);
                    break;
                case "menu.addMinimapSymbol":
                    // S 005dd990 → MinimapSymbolList_Add S 005f5af0: the kind, x and y as floats (a negative cell is ignored)
                    MinimapSymbols?.Invoke()?.Add(u.Int(0), Float(u, 1), Float(u, 2));
                    break;
                case "menu.removeMinimapSymbol":
                    // S 005dd9e0: the symbols of that kind at that place
                    MinimapSymbols?.Invoke()?.Remove(u.Int(0), Float(u, 1), Float(u, 2));
                    break;
                case "menu.createLetter":
                    Post(u.Text(0), LetterMessageType, MapPos.None);
                    break;
                case "menu.openBookDialog":
                    if (Book is { } b) b.Show(u.Text(0));
                    else Post(u.Text(0), PageMessageType, MapPos.None);
                    break;
                case "menu.addPage":
                    if (Book is { } bp) bp.AddPage(u.Text(0));
                    else Post(u.Text(0), PageMessageType, MapPos.None);
                    break;
                case "menu.addPicture":
                    Book?.SetPicture(u.Text(0));
                    break;
            }
        }
        if (skip && submit(new CinematicFinished())) CinematicsSkipped++;
    }

    // a number argument as the original's lua_tonumber to float, −1 when it is none
    static float Float(ScriptUi u, int i) => i < u.Args.Count ? u.Args[i] switch
    {
        double d => (float)d,
        float f => f,
        int n => n,
        _ => -1f,
    } : -1f;

    void Post(string key, int type, MapPos cell)
    {
        if (key.Length == 0) return;
        // the map's text keys are bare (B1_0_title); the message list looks them up in the map's scope, then the game's
        messages.Post(new MessagePosted(localPlayer, key, type, cell));
    }
}
