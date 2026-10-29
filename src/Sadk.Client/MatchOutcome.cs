using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <remarks>
/// <para>
/// The match's end as the HUD tells it to the local player: the original opens its victory or defeat screen from the victory
/// state of its local player (nMenu::Game::Update S 005efea0; players-victory.md §5): the dialogs of menuGameEnd.xml
/// (Hud.GameEndDialog), whose btEnd leaves the match. The debug panel also says it in one line.
/// </para>
/// </remarks>
public sealed partial class MatchView
{
    readonly Label outcome = new() { Visible = false };
    Hud.GameEndDialog? gameEnd;

    /// <summary>
    /// <see cref="MatchDecided"/>: victory when the local player is on the winning side, else defeat;
    /// <see cref="PlayerDefeated"/> of the local player before that: its castle is gone.
    /// </summary>
    bool completionShown;

    /// <summary>
    /// The typed cheat <c>DontWantToLose</c> (S 005ec340): the original records the map as completed in the user profile
    /// (<c>UserMapStates::RecordCurrentMapCompleted</c> S 0057b680, the same call as a real victory's in
    /// <c>VictoryConditions::DeclareWinner</c> S 00535990) and <c>Game::Update</c> S 005efea0 opens the end dialog for the
    /// pending completion once (map state 0 → 1), after the local player's defeat, which it tests first. Local only: the
    /// simulation goes on. [TODO] S 0057b680, S 00579430: the remake has no user profile with map states, so the completion
    /// is kept for this match only. [TODO] S 005efea0: the original opens the victory dialog (screen 3) on a map of type 1 or
    /// 0x65 and the report (screen 0) on any other; the remake's end dialog is the victory in both, as for a real victory.
    /// </summary>
    internal void CompleteMapLocally()
    {
        if (completionShown || outcome.Visible) return;
        completionShown = true;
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
    /// button's way. Bound as the target of <c>core.game.gameend…</c> until the returned undo.
    /// </summary>
    IDisposable InstallGameEnd(MatchContext c, Hud.StatisticsPanel? statistics)
    {
        var dialog = gameEnd = new Hud.GameEndDialog(c.PanelUi, c.Render.Document(Hud.GameEndDialog.LayoutFile), statistics);
        dialog.Leave += () => c.Intents.Emit(c.Back);
        c.Ui.AddChild(dialog);
        return c.Handlers.BindGameEnd(dialog);
    }

    void ApplyOutcome(SimEvent e)
    {
        switch (e)
        {
            case MatchDecided d:
                bool won = d.Winners.Contains(seat.Slot);
                outcome.Text = won ? "!core.game.match.victory" : "!core.game.match.defeat";
                // a map whose completion was shown already (DontWantToLose) is not shown again (RecordMapCompleted S 0057b330
                // keeps the map state 1)
                if ((!outcome.Visible || won) && !(won && completionShown)) OpenGameEnd(won);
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
