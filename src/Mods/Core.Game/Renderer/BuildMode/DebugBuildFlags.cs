using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// DEBUG ONLY, off by default: construction flags made up from a simple rule over the grid states, for looking at the build
/// overlay and menu before the simulation fills its construction-flags grid. It is not the original's rule
/// (<c>ConstructionMap_ComputeCellFlags</c> S 00675610, village-buildings.md §3.1) and nothing but the presentation reads it;
/// the commands still go to the simulation, which decides. Switched on by the game's command-line option
/// <c>--debug-buildflags</c>.
/// <para>
/// The rule, per cell owned by the player (or owned by nobody within <see cref="StartRadius"/> of its start position): mining ground (0x10) gives a mine plot with a flag (0x28); ship-building
/// ground (0x20000) a harbour plot (0x10); buildable ground (0x200) that is not blocked, a building, a deposit or a street
/// a large plot with a flag (0x27), with the military bit added on every third diagonal (0x67) so all the icon kinds
/// show; other free land a flag only (0x20).
/// </para>
/// </summary>
public static class DebugBuildFlags
{
    /// <summary>
    /// The command-line option that switches the rule on.
    /// </summary>
    public const string Option = "--debug-buildflags";

    /// <summary>
    /// Whether the option was given.
    /// </summary>
    public static bool Requested => OS.GetCmdlineUserArgs().Contains(Option) || OS.GetCmdlineArgs().Contains(Option);

    /// <summary>
    /// Unowned cells this close to the player's start position count as the player's (a world without start buildings has
    /// no territory) [debug value].
    /// </summary>
    public const int StartRadius = 12;

    /// <summary>
    /// The rule's flags of a cell for a player whose start position is <paramref name="start"/>.
    /// </summary>
    public static uint Rule(IMapView map, MapPos c, int player, MapPos start)
    {
        if (!map.InMap(c)) return 0;
        int i = c.Y * map.Width + c.X;
        int owner = map.Territory[i];
        if (owner != player && !(owner < 0 && !start.IsNone && HexGrid.Distance(c, start) <= StartRadius)) return 0;
        uint g = map.GridStates[i];
        if ((g & (GridBits.Blocked | GridBits.Building | GridBits.Street)) != 0) return 0;
        if ((g & GridBits.ShipGround) != 0) return 0x10;
        if ((g & (GridBits.Water | GridBits.Deposit | GridBits.LogicObject)) != 0) return 0;
        if ((g & GridBits.Mining) != 0) return 0x28;
        if ((g & GridBits.Buildable) != 0) return (c.X + c.Y) % 3 == 0 ? 0x67u : 0x27u;
        return 0x20;
    }
}
