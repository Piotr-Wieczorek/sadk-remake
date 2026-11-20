using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Campaign;

namespace Core.Game.Rendering;

/// <remarks>
/// <para>
/// The match's end as the HUD tells it to the local player: the original opens its victory or defeat screen from the victory
/// state of its local player (nMenu::Game::Update S 005efea0; players-victory.md §5): the dialogs of menuGameEnd.xml
/// (Hud.GameEndDialog), whose btEnd leaves the match. The debug panel also says it in one line.
/// </para>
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
/// </remarks>
public sealed partial class MatchView
{
    readonly Label outcome = new() { Visible = false };
    Hud.GameEndDialog? gameEnd;

    /// <summary>
    /// The map's name (<c>MapInfo +0x24</c>), the key of its record in the profile; null when the world has none.
    /// </summary>
    string? profileMap;

    /// <summary>
    /// The local player's difficulty (<c>Player +0xec</c>, the start descriptor's <c>+0x20</c>) and the match's win condition
    /// (<c>MapInfo +0x1c8</c>), which a win records.
    /// </summary>
    Func<int> localDifficulty = () => UserProfile.DefaultDifficulty;
    int winCondition = 4;

    /// <summary>
    /// A completion shown without a map name to keep it under (the dialog opens once).
    /// </summary>
    bool completionShown;

    /// <summary>
    /// The typed cheat <c>DontWantToLose</c> (S 005ec340): the original records the map as completed in the user profile
    /// (<c>UserMapStates::RecordCurrentMapCompleted</c> S 0057b680, the same call as a real victory's in
    /// <c>VictoryConditions::DeclareWinner</c> S 00535990) and <c>Game::Update</c> S 005efea0 opens the end dialog for the
    /// pending completion once (map state 0 → 1), after the local player's defeat, which it tests first. Local only: the
    /// simulation goes on; the profile keeps the completion, so the campaign's next maps unlock.
    /// </summary>
    internal void CompleteMapLocally()
    {
        if (outcome.Visible) return;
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
        outcome.Text = "!core.game.match.victory";
        outcome.Visible = true;
        OpenGameEnd(true);
    }

    // the end dialog over the HUD, shown again for it when it was hidden (MatchView.HideHud)
    void OpenGameEnd(bool won)
    {
        RevealHud();
        gameEnd?.Open(won);
    }

    /// <summary>
    /// The end-of-game dialogs (<c>menuGameEnd.xml</c>) with the statistics panel they show; leaving through them goes the back
    /// button's way. Bound as the target of <c>core.game.gameend…</c> until the returned undo. The match's map is marked started
    /// in the profile here (S 0057b270, at every world load: a new match's and a save's).
    /// </summary>
    IDisposable InstallGameEnd(MatchContext c, Hud.StatisticsPanel? statistics)
    {
        var dialog = gameEnd = new Hud.GameEndDialog(c.PanelUi, c.Render.Document(Hud.GameEndDialog.LayoutFile), statistics);
        dialog.Leave += () => c.Intents.Emit(c.Back);
        c.Ui.AddChild(dialog);
        profileMap = c.World.View<IMapInfoView>()?.Name is { Length: > 0 } name ? name : null;
        localDifficulty = () => c.World.View<IPlayersView>() is { } players && players.IsActive(c.Local)
            ? players.PlayerOf(c.Local).State : UserProfile.DefaultDifficulty;
        winCondition = c.Setup.WinCondition;
        if (profileMap is { } map) UserProfile.Current.MapStates.MarkStarted(map);
        return c.Handlers.BindGameEnd(dialog);
    }

    void ApplyOutcome(SimEvent e)
    {
        switch (e)
        {
            case MatchDecided d:
                bool won = d.Winners.Contains(seat.Slot);
                if (won)
                {
                    // DeclareWinner step 3 (won[local] == 1): the completion recorded, then the victory dialog for it
                    // (also after the local player's elimination, when its side wins)
                    RecordCompletion();
                    ShowPendingCompletion();
                    outcome.Text = "!core.game.match.victory";
                    outcome.Visible = true;
                    break;
                }
                outcome.Text = "!core.game.match.defeat";
                if (!outcome.Visible) OpenGameEnd(false);
                outcome.Visible = true;
                break;
            case PlayerDefeated { WasActive: true } d when d.Index == seat.Slot && !outcome.Visible:
                outcome.Text = "!core.game.match.eliminated";
                outcome.Visible = true;
                OpenGameEnd(false);
                break;
        }
    }
}
