namespace Sadk.Engine.Simulation;

/// <summary>
/// What the in-game settings panel reads of a player's transport priorities and goods distribution (<c>NPlayer::GoodPriorities</c>,
/// <c>NPlayer::GoodArrangement</c>; players-victory.md §2.6, hud-panels.md §3.3). The panel changes them only with commands
/// (<c>0x20021</c>, <c>0x2001F</c>, <c>0x20020</c>).
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IPlayerSettingsView
{
    /// <summary>
    /// The player's transport priority list (<c>GoodPriorities</c>): <c>{good id, rank}</c> in list order; empty for a player
    /// outside the table.
    /// </summary>
    IReadOnlyList<(int Good, int Rank)> PrioritiesOf(int player);

    /// <summary>
    /// The player's distribution groups (<c>GoodArrangement</c>) in group order; empty for a player outside the table.
    /// </summary>
    IReadOnlyList<IArrangementGroupView> ArrangementOf(int player);
}

/// <summary>
/// What the presentation reads of a goods-distribution group (<c>NPlayer::GoodArrangementGroup</c>).
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IArrangementGroupView
{
    /// <summary>
    /// The group id: the input good's id (<c>gp_setArrangementGoodId</c>).
    /// </summary>
    int GroupId { get; }

    /// <summary>
    /// The building types that consume the good, in entry order (the entry index is what <c>0x2001F</c> sends).
    /// </summary>
    IReadOnlyList<IArrangementEntryView> Entries { get; }
}

/// <summary>
/// What the presentation reads of one consumer of a distribution group (<c>NPlayer::ArrangementObject</c>).
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IArrangementEntryView
{
    /// <summary>
    /// The building type's id.
    /// </summary>
    int BuildingType { get; }

    /// <summary>
    /// The entry's weight (at least 0.001, <c>ArrangementObject::SetWeight</c> S 005c2df0).
    /// </summary>
    float Weight { get; }
}
