using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the military box (<c>InfoBoxTerritoryBuilding</c>, kind 3) and the barracks box (<c>InfoBoxCasern</c>, kind 2) show
/// (ingame-ui.md §3.6).
/// </summary>
public sealed record MilitaryBoxContent;

/// <summary>
/// The content of the military and barracks boxes from the world's views.
/// </summary>
public static class InfoBoxMilitary
{
    /// <summary>
    /// The box's content for the selected building.
    /// </summary>
    public static InfoBoxContent Content(IWorldView world, IBuildingView b, InfoBoxContent content) => content;
}

// the military and barracks boxes' members
public sealed partial class InfoBoxView
{
    static IReadOnlyList<BoxMember>? MilitaryMembers(int kind) => null;

    void RefreshMilitary(InfoBoxContent content)
    {
    }
}

// the military and barracks actions (13, 14, 15..20)
public sealed partial class MenuSelection
{
    (bool Available, int Code)? MilitaryAvailability(int action) => null;

    int ShownMilitaryAction(int action) => action;

    bool ExecuteMilitary(int action) => false;
}
