namespace Sadk.Engine.Mods;

/// <summary>
/// Who a setting belongs to (docs/remake/mods.md §6.2, after Factorio).
/// </summary>
[ModApi]
public enum SettingScope
{
    /// <summary>
    /// Read during the data stage; changes the registry; part of the mod set's identity; the host's values win.
    /// </summary>
    Startup,
    /// <summary>
    /// Read by simulation code at run time; stored in the match and its saves; set by the host.
    /// </summary>
    Match,
    /// <summary>
    /// Presentation and input only; local; never read by simulation code.
    /// </summary>
    User,
    /// <summary>
    /// A value per player slot of a match (mod-surface.md P18): read by simulation code at run time like a match setting, its
    /// values the match set-up's (<c>MatchSlot.Values</c>), saved with the set-up and carried from the host to every peer; a slot
    /// without a value of its own has the declared default. Not in the options: the set-up chooses it slot by slot.
    /// </summary>
    Slot,
}
