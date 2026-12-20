namespace Sadk.Convert.Jobs;

/// <summary>
/// Files the base game does not convert on purpose, with the reason (docs/remake/assets.md §6.1; formats-inventory.md §3.14):
/// the engine's ignore rules (<see cref="ConversionKinds.BaseIgnored"/>). They are taken out before the engine's kinds
/// claim, so none of its jobs sees them; a mod's kind may still convert them (<see cref="ConversionRegistry"/>).
/// </summary>
static class IgnoreList
{
    public static readonly IReadOnlyList<IgnoreRule> Rules = new IgnoreRule[]
    {
        // whole kinds
        new("*.fx", "D3D9 effect; the remake's shaders are its own (renderer.md §7.5)"),
        new("*.inc", "D3D9 effect include"),
        new("*.psd", "artist's source picture"),
        new("*.lep", "logical-editor preset of the development tools"),
        new("*.ico", "window icon"),
        new("*.html", "web page of the dead lobby"),
        new("*.sav", "stray save file the client never reads"),
        // single files
        new("uninstall/*", "installer pictures"),
        new("s2008_devnews.txt", "developer news"),
        new("lobby/web/*", "web page of the dead lobby"),
        new("game/language/*/info.txt", "text table no code loads"),
        new("game/language/*/dialogs.txt", "text table no code loads"),
        new("game/language/crashmsg.ini", "crash dialog text of the original"),
        new("game/settings/properties_filterlist.ini", "unused"),
        new("game/settings/network - Copy.ini", "stray copy"),
        new("lobby/config/LobbySettings - Copy.ini", "stray copy"),
        new("game/language/*/fonts/Kopie von system_00.tga", "stray copy of system_00.tga"),
        new("game/map/Presentation.s2m", "prototype map in the old layout (map-format.md §9; tools/s2m_upgrade.py)"),
        new("game/map/X_MediterranDemo.s2m", "prototype map in the old layout (map-format.md §9; tools/s2m_upgrade.py)"),
    };
}
