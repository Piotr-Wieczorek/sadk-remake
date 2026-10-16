using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

// The match's end as the HUD tells it to the local player: the original opens its victory or defeat screen from the victory
// state of its local player (nMenu::Game::Update S 005efea0; players-victory.md §5). Until those screens exist, one line under
// the back button says it, from the simulation's outcome events.
public sealed partial class MatchView
{
    readonly Label outcome = new() { Visible = false };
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
                outcome.Text = d.Winners.Contains(localPlayer) ? "!core.game.match.victory" : "!core.game.match.defeat";
                outcome.Visible = true;
                break;
            case PlayerDefeated { WasActive: true } d when d.Index == localPlayer && !outcome.Visible:
                outcome.Text = "!core.game.match.eliminated";
                outcome.Visible = true;
                break;
        }
    }
}
