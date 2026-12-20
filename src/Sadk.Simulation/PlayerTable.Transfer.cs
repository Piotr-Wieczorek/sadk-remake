using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Everything of one player went to another (<see cref="PlayerTable.TransferAssets"/>, <c>NLogic::System::TransferPlayerAssets</c>
/// S 00529040): buildings, flags, streets and ships are <c>To</c>'s, <c>From</c>'s settlers are gone.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record PlayerAssetsTransferred(int From, int To) : SimEvent;

public sealed partial class PlayerTable
{
    /// <summary>
    /// Everything of one player handed to another (<c>NLogic::System::TransferPlayerAssets</c> S 00529040; the map script's
    /// <c>logic.pl_changePlayer</c> S 005ad4e0 and the C# scripts' <c>GiveEverything</c>), inside one map-update batch: the cells of
    /// <paramref name="from"/>'s flags without a building or whose building is under construction, and the paths of its streets
    /// that are not on water (<see cref="IStreetKind.OnWater"/>), are remembered; the buildings transferred
    /// (<see cref="VillageSystem.TransferAllBuildingsOfPlayer"/>); the settlers removed (<c>RemoveSettlersOfPlayer</c> S 00654bd0:
    /// the six kind vectors in order, each in vector order); the flags removed, last to first; the remembered flags placed for
    /// <paramref name="to"/> (<c>Logic_PlaceFlag</c>) and the remembered streets built for it as land streets, each with a carrier
    /// on it (<see cref="StreetNetSystem.SpawnCarrier"/>); the ships transferred (<see cref="NavySystem.TransferShipsOfPlayer"/>);
    /// then <see cref="PlayerAssetsTransferred"/>. Nothing unless both players are active; the same player twice runs the
    /// original's path as well (its settlers are removed and its streets get new carriers).
    /// </summary>
    [ModApi(Since = "0.4")]
    public void TransferAssets(int from, int to)
    {
        if (!IsActive(from) || !IsActive(to)) return;
        var village = World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        var net = World.TryGetSystem<StreetNetSystem>(out var n) ? n : null;
        var settlers = World.TryGetSystem<SettlerSystem>(out var s) ? s : null;
        World.MapBatch.Begin();
        var flagCells = new List<MapPos>();
        var streetPaths = new List<List<MapPos>>();
        if (net is not null)
        {
            foreach (var f in net.FlagsOf(from))
                if (!f.Building.IsValid || village?.ById(f.Building) is not { } fb || fb.UnderConstruction) flagCells.Add(f.Cell);
            foreach (var street in net.Streets(from))
                if (!street.StreetKind.OnWater) streetPaths.Add(street.Path.ToList());
        }
        village?.TransferAllBuildingsOfPlayer(from, to);
        if (settlers is not null)
            for (var kind = SettlerType.Worker; kind <= SettlerType.Npc; kind++)
                foreach (var settler in settlers.Of(kind).Where(x => x.Owner == from).ToArray())
                    settlers.RemoveSettler(settler);
        if (net is not null)
        {
            while (net.FlagsOf(from) is { Count: > 0 } flags)
                if (net.RemoveFlag(flags[^1].Id) < 0) break;
            foreach (var cell in flagCells) net.LogicPlaceFlag(to, cell);
            foreach (var path in streetPaths)
                if (net.BuildStreet(to, path, StreetType.Land) is { } street) net.SpawnCarrier(street);
        }
        if (World.TryGetSystem<NavySystem>(out var navy)) navy.TransferShipsOfPlayer(from, to);
        World.MapBatch.End();
        World.Emit(new PlayerAssetsTransferred(from, to));
    }
}
