using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Victory;

public sealed partial class VictorySystem
{
    /// <summary>
    /// A player has lost by the word of the map's script or of a mod, while the others play on: state 2, as an enemy of a declared
    /// winner gets it (<see cref="DeclareWinner"/>), and the event of an elimination, which the presentation shows as the player's
    /// defeat. The remake's own: the original's scripts lose a match only through a failed main quest.
    /// </summary>
    [ModApi(Since = "0.3")]
    public void DeclareLoser(int player)
    {
        if (!PlayerTable.IsSlot(player) || !World.System<PlayerTable>()[player].Active || Conditions.State[player] != VictoryConditions.Playing || Conditions.Won[player]) return;
        Conditions.State[player] = VictoryConditions.Lost;
        Conditions.StateTime[player] = World.Tick;
        World.Emit(new PlayerDefeated(player, World.Tick, true));
    }
}
