using Sadk.Engine.Settings;

namespace Sadk.Presentation.Settings;

/// <summary>
/// What a released game does about a newer release (docs/development.md "Releases").
/// </summary>
public enum UpdateMode
{
    /// <summary>
    /// At the start it asks GitHub for the latest release and, when that is newer, asks in the main menu whether to update
    /// (then downloads, installs and starts the new game) or to skip that version. The default.
    /// </summary>
    Ask,

    /// <summary>
    /// At the start it downloads a newer release without asking and installs it when the game ends; the next start is the new
    /// game.
    /// </summary>
    Automatic,

    /// <summary>
    /// It never asks GitHub.
    /// </summary>
    Off,
}

/// <summary>
/// The update settings (<c>&lt;Update&gt;</c> of the game folder's <c>settings.xml</c>): the engine's, since a release updates
/// the whole game folder. Only a release from the release workflow (a game folder with <c>build.json</c>) looks for updates.
/// </summary>
[SettingsSection("Update", "!engine.update")]
public sealed class UpdateSettings : SettingsSection
{
    /// <summary>
    /// The game's update settings (bound to the game folder's <c>settings.xml</c> at the start).
    /// </summary>
    public static UpdateSettings Current { get; } = new();

    /// <summary>
    /// What the game does about a newer release.
    /// </summary>
    [Setting("mode")]
    public UpdateMode Mode { get; set; } = UpdateMode.Ask;

    /// <summary>
    /// The release the player chose to skip (its tag): the question comes again only for a newer one. Not on the options.
    /// </summary>
    [Setting("skipped")]
    public string Skipped { get; set; } = "";
}
