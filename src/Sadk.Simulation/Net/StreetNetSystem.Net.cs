using System.Runtime.CompilerServices;
using Core.Game.Transport;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Net;

/// <summary>
/// Lookups and configuration the street net's own parts share.
/// </summary>
public sealed partial class StreetNetSystem
{
    /// <summary>
    /// <c>GetFlagAtPos</c>: the flag in object layer 0 of the cell, whoever owns it.
    /// </summary>
    [ModApi]
    public Flag? FlagAt(MapPos cell) =>
        Map.InMap(cell) && Map.ObjectAt(cell, EntityKind.Flag) is { IsValid: true } id ? FlagById(id) : null;

    /// <summary>
    /// <c>cfg_setFlagPackageLimit</c> (<c>GameConfig+0x20</c>): the capacity of each of a flag's six stacks.
    /// </summary>
    [ModApi]
    public int FlagPackageLimit => Config.FlagPackageLimit;

    IFlagOverflowRule? flagOverflow;

    /// <summary>
    /// The match's <c>transport.flagOverflow</c> (<see cref="IFlagOverflowRule"/>), asked for every flag when it is made.
    /// </summary>
    [ModApi]
    public IFlagOverflowRule FlagOverflow => flagOverflow ??= World.Rules.TryGet<IFlagOverflowRule>(out var r) ? r : new OriginalFlagOverflow();

    GameConfigDef? config;

    // resolved once (the registry's definitions are read-only after the data stage): the computer players' street plans
    // read the water depth through it for every cell they search; the first read out of line, so the getter inlines
    GameConfigDef Config => config ?? ResolveConfig();

    [MethodImpl(MethodImplOptions.NoInlining)]
    GameConfigDef ResolveConfig() => config = World.Config<GameConfigDef>(BaseKinds.GameConfigKey) ?? DefaultConfig;

    static readonly GameConfigDef DefaultConfig = new();
}
