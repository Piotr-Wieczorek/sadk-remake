using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <remarks>
/// <para>
/// The players' operations a mod calls (the map scripts' <c>logic.pl_changeTeam</c> and <c>logic.pl_setName</c> run the same
/// code paths), each the original's whole path with its address.
/// </para>
/// </remarks>
public sealed partial class PlayerTable
{
    /// <summary>
    /// <c>NLogic::System::SetPlayerTeam</c> S 00527b30 (players-victory.md §3.12; the map script's <c>logic.pl_changeTeam</c>):
    /// the active player's team written and, when it changed, announced (<see cref="PlayerTeamChanged"/>, the remake's event);
    /// for every building of the player in the village's territory-building list whose territory updater is active,
    /// <c>ExploreArea(anchor, explore radius, player)</c>, so the new allies share the view; then the player has spotted every
    /// active slot that is not its enemy (that shares its sight, <see cref="Player.SharesSightWith"/>). The reverse direction is
    /// not set. Nothing for a slot that is not active.
    /// </summary>
    [ModApi]
    public void ChangeTeam(int player, int team)
    {
        if (!IsActive(player)) return;
        var p = players[player];
        int before = p.Team;
        p.SetTeam(team);
        if (before != team) World.Emit(new PlayerTeamChanged(player, before, team));
        if (World.TryGetSystem<VillageSystem>(out var village) && World.TryGetSystem<MapSystem>(out var map))
            foreach (var b in village.TerritoryBuildings.ToArray())
                if (b.Owner == p.Index && b.TerritoryActive) map.ExploreArea(b.Cell, b.Definition.Military.ExploreRadius, p.Index);
        for (int j = 0; j < SlotCount; j++)
            if (players[j].Active && p.SharesSightWith(players[j])) p.SetSpotted(j);
    }

    /// <summary>
    /// <c>Player::SetName</c> (the map script's <c>logic.pl_setName</c>): the active player's name, shown as it is
    /// (<paramref name="isKey"/> false) or as a text key, announced (<see cref="PlayerRenamed"/>). Nothing for a slot that is not
    /// active.
    /// </summary>
    [ModApi]
    public void Rename(int player, string name, bool isKey = false)
    {
        if (!IsActive(player)) return;
        players[player].Rename(name, isKey);
        World.Emit(new PlayerRenamed(player, name, isKey));
    }
}
