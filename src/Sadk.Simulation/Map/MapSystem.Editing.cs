using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <remarks>
/// The map under the objects of the map's own sections (docs/remake/map-editor.md §6): remake additions.
/// </remarks>
public sealed partial class MapSystem
{
    /// <summary>
    /// While set, nothing levels the ground (<see cref="LevelCellToAverageHeight"/>, <see cref="LevelCellToCellHeight"/>,
    /// <see cref="FlattenAroundCell"/>): the map's own buildings are placed on it at a match's start and when the editor opens the
    /// map, and the map file holds the ground as their first placement levelled it. The original's levelling is not repeatable
    /// (it takes the mean of the ground around, S 006744f0), so a second one would move it.
    /// </summary>
    internal bool KeepsGround { get; set; }

    /// <summary>
    /// The world is the map editor's (<see cref="Editing.EditorWorlds.Build"/>): nothing is played on it, and what its sections
    /// hold leaves no mark in its map part.
    /// </summary>
    internal bool IsSetUp { get; private set; }

    /// <summary>
    /// Whether the world is the map editor's: its map systems hold the map's objects and nothing is played on it.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool IsForEditing => IsSetUp;

    /// <summary>
    /// Makes the world the map editor's and takes off what a world marks on its map while it is played: the players' land and its
    /// border (0x20), the buildings' cells (0x100) and the ships' (0x10000). The original's editor clears the same before it saves
    /// (<c>GameFile_ResetWorldForMapExport</c> S 005aa150); every shipped map is free of them.
    /// </summary>
    internal void BeginSetUp()
    {
        IsSetUp = true;
        Array.Fill(territory, -1);
        for (int i = 0; i < gridStates.Length; i++) gridStates[i] &= ~PlayedBits;
        statesDirty.Mark(All);
    }

    /// <summary>
    /// The grid bits a map file never holds: a player's border, a building's cells, a ship's cell.
    /// </summary>
    internal static uint PlayedBits => GridBits.Border | GridBits.Building | GridBits.ShipTile;
}
