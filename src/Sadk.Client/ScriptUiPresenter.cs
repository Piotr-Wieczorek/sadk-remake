using Core.Game.MapScript;
using Core.Game.Rendering.Cinematics;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// The presentation of a map script's requests (<see cref="ScriptUi"/>; docs/remake/lua.md §6.1, sim-boundary.md §5.1): each
/// request of the local player (or of every player) goes to the handler registered under its function's name
/// (<see cref="ScriptUiHandlers"/>); a request nobody handles is left alone. The base game's handlers, core.game's entries:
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
/// [TODO] Not built, and so without a handler: action overrides, the quest-list widgets (<c>ui.*</c>), particles.
/// <c>menu.showSacrificeEffect</c> is the HUD's (<see cref="Hud.Sacrifices.SacrificeStartedEffect"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ScriptUiPresenter
{
    readonly Action<MessagePosted> post;
    readonly Func<IGameCommand, bool> submit;
    readonly int localPlayer;
    float tickSeconds;
    // a request of this record asked for the cinematic to end at once (EndCinematicAtOnce)
    bool endCinematic;

    /// <param name="post">posts a message to the local player's message list (the match's <c>MessageStore.Post</c>)</param>
    /// <param name="submit">sends a command for the local player; true when it was queued</param>
    /// <param name="localPlayer">the local player's slot</param>
    public ScriptUiPresenter(Action<MessagePosted> post, Func<IGameCommand, bool> submit, int localPlayer)
    {
        this.post = post;
        this.submit = submit;
        this.localPlayer = localPlayer;
    }

    /// <summary>
    /// The minimap's symbol list the scripts' symbols go to (the HUD's minimap), or null before it is built.
    /// </summary>
    public Func<Minimap.MinimapSymbols?>? MinimapSymbols { get; set; }

    /// <summary>
    /// The local player's slot: the requests of this player and of every player (−1) are handled.
    /// </summary>
    public int LocalPlayer => localPlayer;

    /// <summary>
    /// The seconds of one tick (<see cref="MatchContext.TickSeconds"/>; 0 before <see cref="Install"/>).
    /// </summary>
    public float TickSeconds => tickSeconds;

    /// <summary>
    /// Sends a command for the local player; true when it was queued.
    /// </summary>
    public bool Submit(IGameCommand command) => submit(command);

    /// <summary>
    /// Ends the running cinematic at once with <see cref="CinematicFinished"/>, sent once after the record's requests, for want
    /// of a screen to play it on.
    /// </summary>
    public void EndCinematicAtOnce() => endCinematic = true;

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
    /// One tick's events, in order: each request of the local player (or of every player) to the handler of its function
    /// (<see cref="ScriptUiHandlers.Registry"/> in the current scope).
    /// </summary>
    /// <param name="events">the tick's events</param>
    /// <param name="tick">the tick (the simulation time the cinematic screen's start reads)</param>
    public void Apply(ReadOnlySpan<SimEvent> events, int tick = 0)
    {
        Registry<ScriptUiHandler>? handlers = null;
        foreach (var e in events)
        {
            if (e is not ScriptUi u || (u.Player >= 0 && u.Player != localPlayer)) continue;
            handlers ??= RegistrySet.Current.Get(ScriptUiHandlers.Registry);
            if (handlers.Find(u.Function) is { } handler) handler.Value(this, u, tick);
        }
        if (endCinematic)
        {
            endCinematic = false;
            if (submit(new CinematicFinished())) CinematicsSkipped++;
        }
    }

    /// <summary>
    /// A number argument as the original's <c>lua_tonumber</c> to a float, −1 when it is none.
    /// </summary>
    public static float Float(ScriptUi u, int i) => i < u.Args.Count ? u.Args[i] switch
    {
        double d => (float)d,
        float f => f,
        int n => n,
        _ => -1f,
    } : -1f;

    /// <summary>
    /// Posts a message for the local player (a page, a letter); an empty key posts nothing. The map's text keys are bare
    /// (<c>B1_0_title</c>): the message list looks them up in the map's scope, then the game's.
    /// </summary>
    public void Post(string key, int type, MapPos cell)

    {
        if (key.Length == 0) return;
        post(new MessagePosted(localPlayer, key, type, cell));
    }
}

/// <summary>
/// What handles a map script's request to the interface (<see cref="ScriptUi"/>), an entry of
/// <see cref="ScriptUiHandlers.Registry"/> under the request's function name; called on the main thread with the record that
/// carries the request, in the record's order.
/// </summary>
/// <param name="ui">the match's presenter: the local player, the screens, the messages, the minimap's symbols</param>
/// <param name="request">the request: its player (−1 every player), function and arguments</param>
/// <param name="tick">the record's tick</param>
[ModApi(Since = "0.4")]
public delegate void ScriptUiHandler(ScriptUiPresenter ui, ScriptUi request, int tick);

/// <summary>
/// The handlers of the map scripts' requests to the interface by function name (docs/remake/mods.md §14.5): core.game registers
/// the original's (<see cref="Register"/>, <see cref="ScriptUiPresenter"/>); a mod handles a function the base game leaves
/// alone (a request its own map script binding emits, or one of the original's without a handler: <c>ui.*</c>) or replaces
/// one by its name:
/// <code><![CDATA[
/// ctx.Register(ScriptUiHandlers.Registry, "menu.createLetter", (ui, r, tick) => ui.Post(r.Text(0), 7, MapPos.None));
/// ctx.Wrap(ScriptUiHandlers.Registry, "menu.openBookDialog", below => (ui, r, tick) => { Log(r); below(ui, r, tick); });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class ScriptUiHandlers
{
    /// <summary>
    /// The handlers by the request's function name (ordinal).
    /// </summary>
    public static readonly RegistryKey<ScriptUiHandler> Registry = new("core.game.scriptUiHandlers");

    /// <summary>
    /// Registers the base game's handlers for <paramref name="to"/> (core.game's client entry point; a test or a tool without a
    /// client mod set for an owner of its choice).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(Registry, "menu.startCinematic", StartCinematic);
        to.Register(Registry, "menu.addCinematicPage", AddCinematicPage);
        to.Register(Registry, "menu.updateCinematic", UpdateCinematic);
        to.Register(Registry, "menu.addMinimapSymbol", AddMinimapSymbol);
        to.Register(Registry, "menu.removeMinimapSymbol", RemoveMinimapSymbol);
        to.Register(Registry, "menu.createLetter", CreateLetter);
        to.Register(Registry, "menu.openBookDialog", OpenBookDialog);
        to.Register(Registry, "menu.addPage", AddPage);
        to.Register(Registry, "menu.addPicture", AddPicture);
    }

    /// <summary>
    /// <c>menu.startCinematic</c> S 005dd3c0: the cinematic screen opens at the record's simulation time; without a screen the
    /// cinematic ends at once.
    /// </summary>
    public static void StartCinematic(ScriptUiPresenter ui, ScriptUi r, int tick)
    {
        if (ui.Cinematics is { } screen) screen.Open(Math.Max(0, tick) * (double)ui.TickSeconds);
        else ui.EndCinematicAtOnce();
    }

    /// <summary>
    /// <c>menu.addCinematicPage</c> S 005dd410 (key, caption, voice, cell x, cell y): a page of the open cinematic; without one its
    /// caption is posted as a message at its cell.
    /// </summary>
    public static void AddCinematicPage(ScriptUiPresenter ui, ScriptUi r, int tick)
    {
        var page = new CinematicPage(r.Text(0), r.Text(1), r.Text(2), new MapPos(r.Int(3, -1), r.Int(4, -1)));
        if (ui.Cinematics is { Model.Open: true } open) open.Model.AddPage(page);
        else ui.Post(page.Caption, ScriptUiPresenter.PageMessageType, page.Cell);
    }

    /// <summary>
    /// <c>menu.updateCinematic</c> S 005dd5c0: the open cinematic's model updated.
    /// </summary>
    public static void UpdateCinematic(ScriptUiPresenter ui, ScriptUi r, int tick) => ui.Cinematics?.Model.Update(0f);

    /// <summary>
    /// <c>menu.addMinimapSymbol</c> S 005dd990 → <c>MinimapSymbolList_Add</c> S 005f5af0: the kind, x and y as floats (a negative
    /// cell is ignored).
    /// </summary>
    public static void AddMinimapSymbol(ScriptUiPresenter ui, ScriptUi r, int tick) =>
        ui.MinimapSymbols?.Invoke()?.Add(r.Int(0), ScriptUiPresenter.Float(r, 1), ScriptUiPresenter.Float(r, 2));

    /// <summary>
    /// <c>menu.removeMinimapSymbol</c> S 005dd9e0: the symbols of that kind at that place.
    /// </summary>
    public static void RemoveMinimapSymbol(ScriptUiPresenter ui, ScriptUi r, int tick) =>
        ui.MinimapSymbols?.Invoke()?.Remove(r.Int(0), ScriptUiPresenter.Float(r, 1), ScriptUiPresenter.Float(r, 2));

    /// <summary>
    /// <c>menu.createLetter</c>: a letter (<see cref="ScriptUiPresenter.LetterMessageType"/>) without a cell.
    /// </summary>
    public static void CreateLetter(ScriptUiPresenter ui, ScriptUi r, int tick) =>
        ui.Post(r.Text(0), ScriptUiPresenter.LetterMessageType, MapPos.None);

    /// <summary>
    /// <c>menu.openBookDialog</c>: the book opens on the page; without a book the text is posted as a message.
    /// </summary>
    public static void OpenBookDialog(ScriptUiPresenter ui, ScriptUi r, int tick)
    {
        if (ui.Book is { } b) b.Show(r.Text(0));
        else ui.Post(r.Text(0), ScriptUiPresenter.PageMessageType, MapPos.None);
    }

    /// <summary>
    /// <c>menu.addPage</c>: a page of the book; without a book the text is posted as a message.
    /// </summary>
    public static void AddPage(ScriptUiPresenter ui, ScriptUi r, int tick)
    {
        if (ui.Book is { } b) b.AddPage(r.Text(0));
        else ui.Post(r.Text(0), ScriptUiPresenter.PageMessageType, MapPos.None);
    }

    /// <summary>
    /// <c>menu.addPicture</c>: the book's picture.
    /// </summary>
    public static void AddPicture(ScriptUiPresenter ui, ScriptUi r, int tick) => ui.Book?.SetPicture(r.Text(0));
}
