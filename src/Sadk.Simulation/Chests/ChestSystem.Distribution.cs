using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Chests;

/// <summary>
/// A network match's chests (<c>Game_DistributeChestsForNetworkMatch</c> S 00775dd0, players-victory.md §3.4).
/// </summary>
public sealed partial class ChestSystem
{
    /// <summary>
    /// <c>Game_DistributeChestsForNetworkMatch</c> S 00775dd0, which <c>Game_LoadWorldFromDescriptor</c> S 005ac770 calls for a
    /// new game after the players and their start buildings (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60) when the lobby's
    /// game seed is set (<see cref="MatchSetup.GameSeed"/>). Its own generator, not the logic's: an
    /// <c>ai::math::RandomGenerator</c> constructed with 0x5432ace0 and then given the game seed (<c>SetSeed</c> S 006ec2a0;
    /// <see cref="SimRandom"/> with the game seed is the same state). The number of chests is the active players times the map's
    /// chest positions per start position (unsigned division); the player positions are taken once, in slot order, each active
    /// slot's first building (<c>FindFirstBuildingOfPlayer</c> S 00557d40: the village's building vector, any type or state) or
    /// (−1, −1) without one (S 00775d60). Then, round by round until the number is placed, each active slot in order places a
    /// chest of kind 0 at the candidate farthest from the players (<see cref="PickFarthest"/>), draws one value for its chest
    /// number (<c>+0x28</c>, S 00539200) and takes the candidate out of the list, its order kept.
    /// <para>
    /// The original also distributes with a game seed of 0 when the lobby's game id is set (then <c>SetSeed(0)</c>); the setup
    /// has no game id: [TODO] S 005ac770 (the session's game id). A map without start positions divides by zero in the original
    /// and runs out of candidates when the active players outnumber the start positions: here both are reported and stop the
    /// distribution [deviation: crash].
    /// </para>
    /// </summary>
    [ModApi]
    public void DistributeForNetworkMatch(WorldBuild build)
    {
        if (build.Setup.GameSeed == 0) return;
        var info = World.System<MapSystem>().Info;
        var players = World.System<PlayerTable>();
        uint nChest = (uint)info.ChestPositions.Count, nStart = (uint)info.StartPositions.Count;
        if (nStart == 0)
        {
            if (nChest > 0) build.Warn("the map has chest positions but no start positions: its network chests are not distributed (the original divides by zero)");
            return;
        }
        int active = 0;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (players[i].Active) active++;
        int total = active * (int)(nChest / nStart);
        if (total == 0) return;

        var rng = new SimRandom(build.Setup.GameSeed);
        var playerPositions = PlayerPositions(players);
        // a chest of the map's own (MapChests) has its cell already
        var candidates = info.ChestPositions.Where(c => FindAt(c) is null).ToList();
        while (total != 0)
            for (int slot = 0; slot < PlayerTable.SlotCount; slot++)
            {
                if (!players[slot].Active) continue;
                if (candidates.Count == 0)
                {
                    build.Warn($"the map's chest positions ran out with {total} network chests left to place (the original reads past its list)");
                    return;
                }
                int at = PickFarthest(candidates, playerPositions);
                var chest = AddChest(Chest.RefereeContent, candidates[at]);
                chest.ChestId = rng.Next();
                candidates.RemoveAt(at);
                total--;
            }
    }

    /// <summary>
    /// <c>ChestPlacement_CollectPlayerPositions</c> S 00775d60: for each active slot in order, the cell of its first building in
    /// the village's building vector (<c>FindFirstBuildingOfPlayer</c> S 00557d40, <c>building+0x20</c>), else (−1, −1)
    /// (<c>Cursor_GetInvalidStatic_B</c> S 006754d0).
    /// </summary>
    List<MapPos> PlayerPositions(PlayerTable players)
    {
        var positions = new List<MapPos>();
        World.TryGetSystem<Village.VillageSystem>(out var village);
        for (int slot = 0; slot < PlayerTable.SlotCount; slot++)
        {
            if (!players[slot].Active) continue;
            var pos = MapPos.None;
            if (village is not null)
                foreach (var b in village.Buildings)
                    if (b.Owner == slot) { pos = b.Cell; break; }
            positions.Add(pos);
        }
        return positions;
    }

    /// <summary>
    /// <c>PickFarthestFromPlayers</c> S 00775ca0: the index of the first candidate whose distance to its nearest player position
    /// (<c>FindNearest</c> S 00775c10: the first minimum, starting from 0x7fffffff) is strictly greater than every earlier one's,
    /// starting from 0; the first candidate when all are 0 (<c>MapPos::HexDistance</c> S 00675040).
    /// </summary>
    static int PickFarthest(List<MapPos> candidates, List<MapPos> playerPositions)
    {
        int best = 0, result = 0;
        for (int i = 0; i < candidates.Count; i++)
        {
            int nearest = int.MaxValue;
            foreach (var p in playerPositions)
            {
                int d = HexGrid.Distance(candidates[i], p);
                if (d < nearest) nearest = d;
            }
            if (best < nearest) { best = nearest; result = i; }
        }
        return result;
    }
}
