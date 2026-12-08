using Core.Game.Navy;
using Sadk.Engine;

namespace Core.Game.Settlers;

/// <summary>
/// The soldier's part in a ship's military mission, as mods write it (the SDK guide's "Friendly forms").
/// </summary>
public sealed partial class Soldier
{
    /// <summary>
    /// <see cref="NavySystem.BoardMission"/>: linked to the ship's mission, it walks to the ship's harbour and waits there to
    /// board (state 0x21).
    /// </summary>
    [ModApi]
    public void BoardMission(Ship ship) =>
        (ship.Navy ?? throw new InvalidOperationException($"the ship {ship.Id} belongs to no navy")).BoardMission(this, ship);
}
