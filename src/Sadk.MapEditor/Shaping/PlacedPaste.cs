using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// How a paste puts the buildings, ships and chests of a copy down (<see cref="Objects.BuildingSection"/>, <see cref="Objects.ShipSection"/>,
/// <see cref="Objects.ChestSection"/>), and what it left out.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PlacedPaste
{
    /// <summary>
    /// Off in the Original format, whose map file holds none of them.
    /// </summary>
    public bool Allowed { get; init; } = true;

    /// <summary>
    /// The player slot an object of a slot goes to, by the cell it lands on; null: <see cref="PasteOptions.Owner"/> decides.
    /// </summary>
    public Func<int, MapPos, int>? Owner { get; init; }

    /// <summary>
    /// What was left out: a text key (taking the cell's x and y) and the cell.
    /// </summary>
    public List<(string Text, MapPos Cell)> LeftOut { get; } = new();
}
