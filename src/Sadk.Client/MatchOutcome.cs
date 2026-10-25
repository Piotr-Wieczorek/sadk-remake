using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

// The match's end as the HUD tells it to the local player: the original opens its victory or defeat screen from the victory
// state of its local player (nMenu::Game::Update S 005efea0; players-victory.md §5): the dialogs of menuGameEnd.xml
// (Hud.GameEndDialog), whose btEnd leaves the match. The debug panel also says it in one line.
public sealed partial class MatchView
{
    readonly Label outcome = new() { Visible = false };
    Hud.GameEndDialog? gameEnd;
    int localPlayer;

    /// <summary>
    /// <see cref="MatchDecided"/>: victory when the local player is on the winning side, else defeat;
    /// <see cref="PlayerDefeated"/> of the local player before that: its castle is gone.
    /// </summary>
    void ApplyOutcome(SimEvent e)
    {
        switch (e)
        {
            case MatchDecided d:
                bool won = d.Winners.Contains(localPlayer);
                outcome.Text = won ? "!core.game.match.victory" : "!core.game.match.defeat";
                if (!outcome.Visible || won) gameEnd?.Open(won);
                outcome.Visible = true;
                break;
            case PlayerDefeated { WasActive: true } d when d.Index == localPlayer && !outcome.Visible:
                outcome.Text = "!core.game.match.eliminated";
                outcome.Visible = true;
                gameEnd?.Open(false);
                break;
        }
    }
}
