using Sadk.Engine.Simulation;
using Sadk.Presentation.Campaign;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The match's end as the HUD tells it to the local player (<see cref="MatchOutcome"/>), a service of the match
/// (<see cref="MatchContext.Services"/>) while the part <see cref="BaseMatchParts.GameEnd"/> stands.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IMatchOutcome
{
    /// <summary>
    /// Whether the match has ended for the local player: won, lost or eliminated (the end dialog opened).
    /// </summary>
    bool Ended { get; }

    /// <summary>
    /// The map recorded as completed for the local player and the victory dialog opened, without the simulation (the typed
    /// cheat <c>DontWantToLose</c>); nothing once the match has ended for the local player.
    /// </summary>
    void CompleteLocally();
}

/// <summary>
/// The match's end as the HUD tells it to the local player: the original opens its victory or defeat screen from the victory
/// state of its local player (nMenu::Game::Update S 005efea0; players-victory.md §5): the dialogs of menuGameEnd.xml
/// (<see cref="Hud.GameEndDialog"/>), whose btEnd leaves the match. The debug panel also says it in one line
/// (<see cref="MatchView.ShowOutcome"/>).
/// <para>
/// The profile's map state (<see cref="UserMapStates"/>, app-shell.md §3.8) carries the win: every world load marks the map
/// started (<c>UserMapStates_MarkCurrentMapStarted</c> S 0057b270), a win of the local player records it completed with the
/// local player's difficulty (<c>VictoryConditions::DeclareWinner</c> S 00535990 step 3 → <c>RecordCurrentMapCompleted</c>
/// S 0057b680 → <c>RecordMapCompleted</c> S 0057b330, the file written by <c>UserProfile_SaveMapStates</c> S 00579430), and the
/// victory dialog opens once for the pending completion (<c>IsCurrentMapCompletionPending</c> S 0057a510, then S 0057b450 sets
/// the state 1). The original opens the victory (screen 3) on a map of type 1 or 0x65 and the report (screen 0) on any other;
/// both load the same texts (<c>wonTitle</c>, <c>wonDesc</c>, S 00600c50), so the remake's one dialog is either. The main menu's
/// campaign panel reads the states for its unlock rule and badges.
/// </para>
/// </summary>
public sealed class MatchOutcome : IMatchOutcome
{
    readonly MatchContext c;
    readonly Hud.GameEndDialog dialog;

    /// <summary>
    /// The map's name (<c>MapInfo +0x24</c>), the key of its record in the profile; null when the world has none.
    /// </summary>
    readonly string? profileMap;

    /// <summary>
    /// The local player's difficulty (<c>Player +0xec</c>, the start descriptor's <c>+0x20</c>) and the match's win condition
    /// (<c>MapInfo +0x1c8</c>), which a win records.
    /// </summary>
    readonly Func<int> localDifficulty;
    readonly int winCondition;

    /// <summary>
    /// A completion shown without a map name to keep it under (the dialog opens once).
    /// </summary>
    bool completionShown;

    /// <summary>
    /// The end-of-game dialogs (<c>menuGameEnd.xml</c>) with the statistics panel they show over the HUD's root; leaving through
    /// them goes the back button's way. The match's map is marked started in the profile here (S 0057b270, at every world load:
    /// a new match's and a save's).
    /// </summary>
    public MatchOutcome(MatchContext c, Hud.StatisticsPanel? statistics)
    {
        this.c = c;
        dialog = new Hud.GameEndDialog(c.PanelUi, c.Render.Document(Hud.GameEndDialog.LayoutFile), statistics);
        dialog.Leave += () => c.Intents.Emit(c.Back);
        c.Ui.AddChild(dialog);
        profileMap = c.MapInfo.Name is { Length: > 0 } name ? name : null;
        localDifficulty = () => c.Players.IsActive(c.Local) ? c.Players.Of(c.Local).State : UserProfile.DefaultDifficulty;
        winCondition = c.Setup.WinCondition;
        if (profileMap is { } map) UserProfile.Current.MapStates.MarkStarted(map);
    }

    /// <summary>
    /// The end dialogs.
    /// </summary>
    public Hud.GameEndDialog Dialog => dialog;

    public bool Ended { get; private set; }

    /// <summary>
    /// The typed cheat <c>DontWantToLose</c> (S 005ec340): the original records the map as completed in the user profile
    /// (<c>UserMapStates::RecordCurrentMapCompleted</c> S 0057b680, the same call as a real victory's in
    /// <c>VictoryConditions::DeclareWinner</c> S 00535990) and <c>Game::Update</c> S 005efea0 opens the end dialog for the
    /// pending completion once (map state 0 → 1), after the local player's defeat, which it tests first. Local only: the
    /// simulation goes on; the profile keeps the completion, so the campaign's next maps unlock.
    /// </summary>
    public void CompleteLocally()
    {
        if (Ended) return;
        RecordCompletion();
        ShowPendingCompletion();
    }

    // RecordCurrentMapCompleted S 0057b680: the map's record completed with the local player's difficulty, the file written
    void RecordCompletion()
    {
        if (profileMap is { } map) UserProfile.Current.MapStates.RecordCompleted(map, localDifficulty(), winCondition);
    }

    // Game::Update S 005efea0: a pending completion's state set to 1 (S 0057b450) and the victory dialog opened; nothing when the
    // completion was shown already (RecordMapCompleted S 0057b330 keeps the state 1)
    void ShowPendingCompletion()
    {
        if (profileMap is { } map)
        {
            var states = UserProfile.Current.MapStates;
            if (!states.IsCompletionPending(map)) return;
            states.MarkCompletionShown(map);
        }
        else
        {
            if (completionShown) return;
            completionShown = true;
        }
        Show("!core.game.match.victory");
        Open(true);
    }

    // the end dialog over the HUD, shown again for it when it was hidden (MatchView.HideHud)
    void Open(bool won)
    {
        c.View.RevealHud();
        dialog.Open(won);
    }

    void Show(string key)
    {
        Ended = true;
        c.View.ShowOutcome(key);
    }

    /// <summary>
    /// A tick record's victory events (the record consumer <see cref="BaseRecordConsumers.Outcome"/>).
    /// </summary>
    public void Apply(TickRecord record)
    {
        foreach (var e in record.Events.Span) Apply(e);
    }

    void Apply(SimEvent e)
    {
        int local = c.Seat.Slot;
        switch (e)
        {
            case MatchDecided d:
                bool won = d.Winners.Contains(local);
                if (won)
                {
                    // DeclareWinner step 3 (won[local] == 1): the completion recorded, then the victory dialog for it
                    // (also after the local player's elimination, when its side wins)
                    RecordCompletion();
                    ShowPendingCompletion();
                    Show("!core.game.match.victory");
                    break;
                }
                bool ended = Ended;
                Show("!core.game.match.defeat");
                if (!ended) Open(false);
                break;
            case PlayerDefeated { WasActive: true } d when d.Index == local && !Ended:
                Show("!core.game.match.eliminated");
                Open(false);
                break;
        }
    }
}
