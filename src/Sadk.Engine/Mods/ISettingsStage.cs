namespace Sadk.Engine.Mods;

/// <summary>
/// A mod's settings declarations (mods.md §6.2), made in the settings stage, before the data stage, and where the options show
/// them: a section of the mod's own (<see cref="ModSettings.Section"/>) in a tab it names, an engine's or any mod's, or a tab of
/// its own (<see cref="ModSettings.Tab"/>); without either, its settings get a tab of its own under its title.
/// <code><![CDATA[
/// public void Declare(ModSettings s)
/// {
///     s.Section("vikings", "!vikings.options", tab: "game");   // onto the Game tab, beside the base game's rules
///     s.Bool("richFisheries", true, SettingScope.Startup);
///     s.Section("vikingsCamera", "!vikings.camera", tab: "keys");
///     s.Float("shakeOnRaid", 0.5f, 0f, 1f, SettingScope.User);
/// }
/// ]]></code>
/// </summary>
[ModApi]
public interface ISettingsStage
{
    void Declare(ModSettings settings);
}
