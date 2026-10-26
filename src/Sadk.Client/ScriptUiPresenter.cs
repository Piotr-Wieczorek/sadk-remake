using Core.Game.MapScript;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// The presentation of a map script's requests (<see cref="ScriptUi"/>; docs/remake/lua.md §6.1, sim-boundary.md §5.1), as far
/// as it is built: the texts a script shows reach the local player's message list, and a cinematic is skipped.
/// <list type="bullet">
/// <item><description>A cinematic (<c>menu.startCinematic</c> and its <c>menu.addCinematicPage</c> pages) is not played: each page's
/// title key becomes a message at the page's cell, then the cinematic is ended at once with <see cref="CinematicFinished"/>,
/// as the original's cinematic screen does when it closes (<c>nMenu::Cinematic::OnHide</c> S 005faee0), so the quest machine goes
/// on.</description></item>
/// <item><description>A letter (<c>menu.createLetter</c>), a book page (<c>menu.openBookDialog</c>, <c>menu.addPage</c>) and a tutorial
/// page (<c>menu.addTutorialPage</c>, its title key) become messages.</description></item>
/// </list>
/// Not built, and ignored: the camera paths of the cinematic pages, the book and tutorial screens themselves, minimap
/// symbols, action overrides, the quest-list widgets (<c>ui.*</c>), the sacrifice effect, particles.
/// </summary>
public sealed class ScriptUiPresenter
{
    readonly Messages.MessageStore messages;
    readonly Func<IGameCommand, bool> submit;
    readonly int localPlayer;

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
    /// The message type pages are posted with: the type of the quest messages (7). A remake stand-in, not the original's
    /// behaviour: the original's pages are no messages.
    /// [TODO] S 005daa30: <c>menu.addTutorialPage</c> adds a page (key and key + "_desc") to the tutorial panel
    /// (<c>Tutorial::AddPage</c>, the screen's +0xb32c) and shows the newest page when the panel is hidden.
    /// [TODO] S 005dd5e0: <c>menu.openBookDialog</c> opens game screen 2 (the book) with the page.
    /// [TODO] the cinematic screen's pages.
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
    /// The cinematics skipped so far.
    /// </summary>
    public int CinematicsSkipped { get; private set; }

    /// <summary>
    /// One tick's events, in order: a cinematic started in the tick is ended after its pages are posted.
    /// </summary>
    public void Apply(ReadOnlySpan<SimEvent> events)
    {
        bool cinematic = false;
        foreach (var e in events)
        {
            if (e is not ScriptUi u || (u.Player >= 0 && u.Player != localPlayer)) continue;
            switch (u.Function)
            {
                case "menu.startCinematic":
                    cinematic = true;
                    break;
                case "menu.addCinematicPage":
                    Post(u.Text(1), PageMessageType, new MapPos(u.Int(3, -1), u.Int(4, -1)));
                    break;
                case "menu.createLetter":
                    Post(u.Text(0), LetterMessageType, MapPos.None);
                    break;
                case "menu.openBookDialog" or "menu.addPage":
                    Post(u.Text(0), PageMessageType, MapPos.None);
                    break;
                case "menu.addTutorialPage":
                    Post(u.Text(0), PageMessageType, MapPos.None);
                    break;
            }
        }
        if (cinematic && submit(new CinematicFinished())) CinematicsSkipped++;
    }

    void Post(string key, int type, MapPos cell)
    {
        if (key.Length == 0) return;
        // the map's text keys are bare (B1_0_title); the message list looks them up in the map's scope, then the game's
        messages.Post(new MessagePosted(localPlayer, key, type, cell));
    }
}
