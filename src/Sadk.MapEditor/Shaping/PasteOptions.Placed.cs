using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Objects;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <remarks>
/// The switches of the objects only the Remake format holds (docs/remake/map-editor.md §6).
/// </remarks>
public sealed partial class PasteOptions
{
    /// <summary><c>useBuilding</c>: the buildings.</summary>
    public bool Buildings { get => Uses(BuildingSection.SectionId); set => Use(BuildingSection.SectionId, value); }

    /// <summary>The ships (the remake's: the original's copy keeps none).</summary>
    public bool Ships { get => Uses(ShipSection.SectionId); set => Use(ShipSection.SectionId, value); }

    /// <summary>The chests with their goods (the remake's).</summary>
    public bool Chests { get => Uses(ChestSection.SectionId); set => Use(ChestSection.SectionId, value); }

    /// <summary>
    /// The value of <see cref="Owner"/> that gives each copied building and ship to the player whose start position is nearest.
    /// </summary>
    public const int NearestStart = -2;

    /// <summary>
    /// Who the copied buildings and ships belong to (the remake's; the original gives all to player entry 0, S 00601300): a player
    /// slot, <see cref="NearestStart"/>, or null: whoever the copied one belongs to.
    /// </summary>
    public int? Owner { get; set; }

    /// <summary>
    /// The player slot an object of <paramref name="slot"/> goes to when it lands on a cell.
    /// </summary>
    public int OwnerOf(MapEditing edit, int slot, MapPos cell)
    {
        if (Owner is null) return slot;
        if (Owner != NearestStart) return Owner.Value;
        int best = slot, nearest = int.MaxValue;
        for (int i = 0; i < edit.StartPositions.Count; i++)
            if (HexGrid.Distance(edit.StartPositions[i], cell) is var d && d < nearest) (best, nearest) = (i, d);
        return best;
    }
}
