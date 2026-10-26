using Sadk.Engine.Simulation;

namespace Core.Game.Net;

public sealed partial class StreetPlanner
{
    /// <summary>
    /// The state and the street under construction read from a save (<see cref="StreetPlannerSystem.Load"/>); the search is
    /// not set up again: the post-load cancels an active planner.
    /// </summary>
    internal void Restore(int state, EntityId street)
    {
        State = state;
        StreetId = street;
    }
}
