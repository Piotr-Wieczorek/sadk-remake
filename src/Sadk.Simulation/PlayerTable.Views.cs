using Sadk.Engine.Simulation;

namespace Core.Game;

/// <remarks>
/// <para>
/// The player table's view of the players' transport priorities and goods distribution for the in-game settings panel
/// (sim-boundary.md §4, §6.1): read-only interfaces over the players' lists, which only the settings commands change.
/// </para>
/// </remarks>
public sealed partial class PlayerTable : IPlayerSettingsView
{
    IReadOnlyList<(int Good, int Rank)> IPlayerSettingsView.PrioritiesOf(int player) =>
        IsSlot(player) ? players[player].Priorities.Entries : Array.Empty<(int, int)>();

    IReadOnlyList<IArrangementGroupView> IPlayerSettingsView.ArrangementOf(int player) =>
        IsSlot(player) ? players[player].Arrangement.Groups : Array.Empty<IArrangementGroupView>();
}
