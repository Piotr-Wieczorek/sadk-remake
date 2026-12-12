using Core.Game.Sacrifices;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// One page of a cinematic (<see cref="MapScript.PlayCinematic"/>).
/// </summary>
/// <param name="Text">what the page says: a text key of the map or the text itself</param>
/// <param name="Title">its title, likewise</param>
/// <param name="Camera">the camera's path: the name of a cutscene of the map (<c>"1intro"</c> for <c>&lt;map&gt;_1intro.lua</c>) or
/// its path in the game's data; empty for a camera that stands</param>
/// <param name="At">the place the page shows, in place of a path</param>
[ModApi(Since = "0.3")]
public sealed record Scene(string Text, string Title = "", string Camera = "", MapPos? At = null);

/// <remarks>
/// <para>
/// What the players are shown: cinematics, the book, letters, the tutorial's pages, marks on the minimap. These are requests to each
/// machine's screen and change nothing in the match (a cinematic pauses the computer players, the chests and the sacrifices, as in the original).
/// </para>
/// </remarks>
public abstract partial class MapScript
{
    /// <summary>
    /// A cinematic that shows no pictures, its pages being messages, ends at the next tick.
    /// </summary>
    [Saved(Name = "core.cinematicDone")]
    int cinematicDone;

    /// <summary>
    /// The match gives way to a cinematic with these pages; <see cref="OnCinematicDone"/> follows when the player has seen or skipped
    /// them. In a match of several people nobody is interrupted: the pages come as messages, and <see cref="OnCinematicDone"/> follows
    /// with the next tick.
    /// </summary>
    public void PlayCinematic(params Scene[] scenes)
    {
        if (HumanPlayers.Count > 1)
        {
            foreach (var s in scenes) TellAll(s.Text, s.At);
            cinematicDone++;
            return;
        }
        if (System<SacrificeSystem>() is { CinematicActive: false }) GameCinematic.Begin(World);
        Show("menu.startCinematic");
        foreach (var s in scenes)
            Show("menu.addCinematicPage", s.Text, s.Title, s.Camera, (double)(s.At?.X ?? -1), (double)(s.At?.Y ?? -1));
        Show("menu.updateCinematic");
    }

    internal void RunCinematicDone()
    {
        // one that OnCinematicDone plays in turn ends at the tick after
        int done = cinematicDone;
        cinematicDone = 0;
        for (; done > 0; done--) Script.Guard(nameof(OnCinematicDone), OnCinematicDone);
    }

    /// <summary>
    /// Opens the book with these pages, each a text key of the map or the text itself.
    /// </summary>
    public void ShowBook(params string[] pages) => ShowBookWith("", pages);

    /// <summary>
    /// <see cref="ShowBook"/> with a picture, by its name in the game's data.
    /// </summary>
    public void ShowBookWith(string picture, params string[] pages)
    {
        if (pages.Length == 0) throw new ArgumentException("a book needs a page");
        Show("menu.openBookDialog", pages[0]);
        foreach (string page in pages.Skip(1)) Show("menu.addPage", page);
        if (picture.Length > 0) Show("menu.addPicture", picture);
    }

    /// <summary>
    /// A letter in the player's message list, which shows its whole text when it is opened.
    /// </summary>
    public void SendLetter(int player, string text)
    {
        if (PlayerOf(player) is not null) World.Emit(new ScriptUi(player, "menu.createLetter", new object?[] { text }));
    }

    /// <summary>
    /// A page of the tutorial's panel for a player: the text key's own text as its title, that of <c>&lt;key&gt;_desc</c> below it.
    /// </summary>
    public void ShowTutorial(int player, string key)
    {
        if (PlayerOf(player) is not null) World.Emit(new ScriptUi(player, "menu.addTutorialPage", new object?[] { key }));
    }

    /// <summary>
    /// Marks a place on the minimap with the sign of a quest. The marks are not saved: set them in <see cref="OnLoaded"/>, which runs
    /// in a new match too.
    /// </summary>
    public void MarkOnMinimap(MapPos at) => Show("menu.addMinimapSymbol", (double)QuestSymbol, (double)at.X, (double)at.Y);

    /// <summary>
    /// Takes the mark at the place away.
    /// </summary>
    public void UnmarkOnMinimap(MapPos at) => Show("menu.removeMinimapSymbol", (double)QuestSymbol, (double)at.X, (double)at.Y);

    // the minimap symbol the original's quest machine sets at a quest's cell (scripts/mapTools/quests.lua)
    const int QuestSymbol = 2;

    void Show(string function, params object?[] args) => World.Emit(new ScriptUi(-1, function, args));
}
