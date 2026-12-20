using Sadk.Engine.Mods;
using Sadk.Presentation.Settings;

namespace Core.MainMenu;

/// <summary>
/// core.mainmenu's user settings (docs/remake/mods.md §6.2), declared by their attributes, on the Game tab of the options after
/// the interface: whether the 3D village stands behind the menu. The remake's own: the original always draws it (<c>BG_3D</c>,
/// S 0060cb80).
/// </summary>
[OptionsSection("menu", Title = "!core.mainmenu.menu", Tab = EngineOptions.GameTab)]
[UserSetting(Backdrop, Default = true, Section = "menu", Description = "3D menu background")]
public static class MainMenuSettings
{
    /// <summary>
    /// <c>core.mainmenu.backdrop</c>: the 3D village behind the menu (on, the original's look) or the plain colour
    /// (<see cref="MainMenuTheme.Background"/>, off: no cost for the lobby world's meshes and textures).
    /// </summary>
    public const string Backdrop = "core.mainmenu.backdrop";
}
