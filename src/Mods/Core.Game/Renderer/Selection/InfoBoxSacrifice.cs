using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the sacrifice boxes (<c>InfoBoxSacrificeSelect</c>, kind 8, and <c>InfoBoxSacrificeRunning</c>, kind 9) show
/// (ingame-ui.md §3.6).
/// </summary>
public sealed record SacrificeBoxContent;

/// <summary>
/// The content of the sacrifice boxes from the world's views.
/// </summary>
public static class InfoBoxSacrifice
{
    /// <summary>
    /// The box's content for the selected sacrifice building.
    /// </summary>
    public static InfoBoxContent Content(IWorldView world, IBuildingView b, InfoBoxContent content) => content;
}

// the sacrifice boxes' members
public sealed partial class InfoBoxView
{
    static IReadOnlyList<BoxMember>? SacrificeMembers(int kind) => null;

    void RefreshSacrifice(InfoBoxContent content)
    {
    }
}

// the sacrifice actions (21, 22, 23)
public sealed partial class MenuSelection
{
    (bool Available, int Code)? SacrificeAvailability(int action) => null;

    void ExecuteSacrifice(int action)
    {
    }
}
