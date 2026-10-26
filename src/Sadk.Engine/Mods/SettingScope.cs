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
}
