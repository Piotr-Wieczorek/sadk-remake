using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// The players' colours as the original's renderer reads them (<c>Player::GetColorEntry</c>: the colour table
/// <c>g_PlayerColors</c> S 0087ead8, filled from <c>menu.cfg</c>, at the player's colour index): each player index's colour
/// index from <see cref="PlayerAdded"/> (or set when the players are known before their events), the colour from the palette.
/// Flags (S 00682ca0) and territory borders (S 006d8d00) are tinted with it.
/// </summary>
public sealed class PlayerColours
{
    readonly Func<int, Color> palette;
    // a colour index per player slot, −1 unknown; grows with the slots the match's players use (no limit of its own)
    int[] colourIndex = { -1, -1, -1, -1, -1, -1, -1, -1 };

    /// <param name="palette">the colour of a colour index</param>
    public PlayerColours(Func<int, Color> palette) => this.palette = palette;

    /// <param name="palette">the players' colours (<see cref="PlayerPalette"/>), in the world</param>
    public PlayerColours(PlayerPalette palette) : this(palette.Of) => Palette = palette;

    /// <summary>
    /// The palette the colours come from, when made from one: the interface's colours (names, curves) are its too.
    /// </summary>
    public PlayerPalette? Palette { get; }

    /// <summary>
    /// Raised when a player's colour index changed.
    /// </summary>
    public event Action<int>? Changed;

    /// <summary>
    /// Sets a player's colour index.
    /// </summary>
    public void Set(int player, int colour)
    {
        if (player < 0) return;
        if (player >= colourIndex.Length)
        {
            int old = colourIndex.Length;
            Array.Resize(ref colourIndex, player + 1);
            Array.Fill(colourIndex, -1, old, colourIndex.Length - old);
        }
        if (colourIndex[player] == colour) return;
        colourIndex[player] = colour;
        Changed?.Invoke(player);
    }

    /// <summary>
    /// Takes a player's colour index from its event.
    /// </summary>
    public void Apply(PlayerAdded p) => Set(p.Index, p.Colour);

    /// <summary>
    /// A player's colour; white for no player or one whose colour is not known (<c>Render_GetPlayerColorOrWhite</c>
    /// S 006d8d00 gives white without players).
    /// </summary>
    public Color Of(int player) => player >= 0 && player < colourIndex.Length && colourIndex[player] >= 0 ? palette(colourIndex[player]) : Colors.White;

    /// <summary>
    /// A player's colour index (<c>Player +4</c>), −1 when it is not known.
    /// </summary>
    public int IndexOf(int player) => player >= 0 && player < colourIndex.Length ? colourIndex[player] : -1;
}
