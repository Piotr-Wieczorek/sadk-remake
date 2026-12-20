using Core.Game;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// Records what the world build asks of the systems for each new player and what the batch flushes.
/// </summary>
[SimSystem("starts.recorder", After = "core.game.mapscript")]
public sealed class StartRecorder : SimSystem, INewPlayerHandler, IMapBatchHandler
{
    public List<string> Calls { get; } = new();

    public void ActivateComputer(Player player, MapPos start, int profile) => Calls.Add($"ai {player.Index} {start} {profile}");

    public void PlaceStart(PlayerStart start) =>
        Calls.Add($"start {start.Player.Index} {start.Position} {start.StartBuilding?.Key} goods {start.InitialGoods.Count} bonus {start.Bonus.Count}");

    public void FlushConstruction(MapBatchFlush flush) => Calls.Add($"construction {(flush.AllConstruction ? "all" : flush.ConstructionCells.ToString())}");
}

