using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// Step 3: the eight street planners (<c>NLogic::System::streetPlanners[8]</c>, game-commands.md §2.6): each tick, right after
/// the commands, a planner whose street under construction is no longer valid (<see cref="StreetPlanner.IsPathValid"/>) is
/// cancelled (<c>StreetPlanner::CancelConstruction</c> S 00663740; S 00527070). The planners belong to the logic system in
/// the original and are not saved: [known] <c>NLogic::System::Save</c> S 005275c0 and <c>GameFile_SaveLogic</c> S 005a9ec0
/// store no planner state, and <c>NLogic::System::PostLoad</c> S 005273d0 cancels every planner with an active construction
/// (S 00663740), then <c>StreetPlanner::Stop</c> S 006638c0 (search freed, inactive) and <c>Start</c> S 00663790 (a fresh A*
/// search, the street constructor bound). The remake's load builds a new world, so its planners start with fresh searches
/// (the Stop/Start); <see cref="PostLoad"/> does the cancel.
/// </summary>
[SimSystem("core.game.streetplanners")]
public sealed partial class StreetPlannerSystem : SimSystem
{
    StreetPlanner[] planners = Array.Empty<StreetPlanner>();

    public override void Start(MatchSetup setup)
    {
        var net = World.System<StreetNetSystem>();
        planners = Enumerable.Range(0, PlayerTable.SlotCount).Select(p => new StreetPlanner(net, p)).ToArray();
    }

    /// <summary>
    /// A player's planner.
    /// </summary>
    public StreetPlanner this[int player] => planners[player];

    public override void Update()
    {
        foreach (var planner in planners)
            if (planner.IsActive && !planner.IsPathValid())
            {
                planner.Cancel();
                World.Emit(planner.Changed(0));
            }
    }

    /// <summary>
    /// <c>NLogic::System::BuildPlannedStreet(player)</c> S 005289b0: the type of the street under construction, its path taken
    /// out of the planner (<see cref="StreetPlanner.TakePath"/>, which cancels it), then <see cref="StreetNetSystem.BuildStreet"/>
    /// with that path and type. [deviation: crash] S 005289b0: nothing when there is no street under construction (the
    /// original would crash).
    /// </summary>
    public Street? BuildPlannedStreet(int player)
    {
        var planner = planners[player];
        if (planner.Street is not { } street) return null;
        var type = street.StreetType;
        var path = planner.TakePath();
        return World.System<StreetNetSystem>().BuildStreet(player, path, type);
    }

    /// <summary>
    /// The planners in the remake's canonical form (state, street under construction).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        foreach (var p in planners)
        {
            w.Int32(p.State);
            w.Int64(p.StreetId.Value);
        }
    }
}
