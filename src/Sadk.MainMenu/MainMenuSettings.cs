using Sadk.Engine.Mods;
using Sadk.Presentation.Settings;

namespace Core.MainMenu;

/// <summary>
/// core.mainmenu's user settings (docs/remake/mods.md §6.2), on the Game tab of the options after the interface: whether the 3D
/// village stands behind the menu. The remake's own: the original always draws it (<c>BG_3D</c>, S 0060cb80).
/// </summary>
public sealed class MainMenuSettings : ISettingsStage
{
    /// <summary>
    /// <c>core.mainmenu.backdrop</c>: the 3D village behind the menu (on, the original's look) or the plain colour
    /// (<see cref="MainMenuTheme.Background"/>, off: no cost for the lobby world's meshes and textures).
    /// </summary>
    public const string Backdrop = "core.mainmenu.backdrop";

    public void Declare(ModSettings s)
    {
        s.Section("menu", "!core.mainmenu.menu", tab: EngineOptions.GameTab);
        s.Bool(Backdrop, true, SettingScope.User, "3D menu background");
    }
}
