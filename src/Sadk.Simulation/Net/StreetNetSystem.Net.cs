using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// Lookups and configuration the street net's own parts share.
/// </summary>
public sealed partial class StreetNetSystem
{
    /// <summary>
    /// <c>GetFlagAtPos</c>: the flag in object layer 0 of the cell, whoever owns it.
    /// </summary>
    public Flag? FlagAt(MapPos cell) =>
        Map.InMap(cell) && Map.ObjectAt(cell, CellLayer.Flag) is { IsValid: true } id ? FlagById(id) : null;

    /// <summary>
    /// <c>cfg_setFlagPackageLimit</c> (<c>GameConfig+0x20</c>): the capacity of each of a flag's six stacks.
    /// </summary>
    public int FlagPackageLimit => Config.FlagPackageLimit;

    GameConfigDef Config =>
        World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.GameConfigKey, out var e) && e.Definition is GameConfigDef c
            ? c : DefaultConfig;

    static readonly GameConfigDef DefaultConfig = new();
}
