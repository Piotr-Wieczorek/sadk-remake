namespace Sadk.Engine.Simulation;

/// <summary>
/// The map types of the original's game descriptor (<c>+0x00</c>, <see cref="MatchSetup.MapType"/>; the map info's
/// <c>+0x1d0</c>), kept as the original's numbers because a setup, a save and the checksum store them. The type picks the
/// map's folder and form (the path table, save-format.md §2.6), whether the world build makes new players
/// (<see cref="MatchSetup.IsNewGameType"/>) and where their slots come from. The start paths write only
/// <see cref="FreeGame"/>, <see cref="Campaign"/>, <see cref="CampaignA2m"/> and <see cref="Save"/> (app-shell.md §2.4);
/// the others are only tested.
/// </summary>
public static class MapTypes
{
    /// <summary>
    /// A free game: the free-game panel (<c>SetMap</c> S 005e8410), the <c>-map</c> start (<c>App_CmdLine_StartNewMap</c>
    /// S 00401350) and a lobby match (<c>SetupSession</c> S 004562d0), each through <c>SetMapNameAndType</c> S 005a9c50;
    /// also <c>GameLoadDescriptor::Reset</c> S 005a9bb0's default. The players come from the setup's slots [known].
    /// </summary>
    public const int FreeGame = 0;

    /// <summary>
    /// A campaign map of the <c>.s2m</c> form: <c>nMenu::Main::StartCampaignMap</c> S 005df2c0 for a map of kind 0
    /// (<c>type="map"</c>). The players come from the slots stored in the map [known].
    /// </summary>
    public const int Campaign = 1;

    /// <summary>
    /// A tutorial map (the path table's <c>tutorialMaps</c> folder, which the installation does not have): a new-game type
    /// for <c>MapType_IsDataDirS2mMap</c> S 0052c270, written by no start path [known]; the name from the path table
    /// [inferred].
    /// </summary>
    public const int Tutorial = 2;

    /// <summary>
    /// A map in the player's own map folder (<c>&lt;My Documents&gt;\SAdK\maps</c>): <c>GameFile_LoadMapInfo</c> S 005aaa30's
    /// fallback type for a file found there; <c>Game_CreatePlayersFromDescriptor</c> S 005abb60 copies the setup's slots for
    /// it [known]; not a new-game type, so that test is not reached by a new game [inferred]; the name from the path table
    /// [inferred].
    /// </summary>
    public const int UserMap = 3;

    /// <summary>
    /// The path table's second number for <see cref="FreeGame"/>'s folder: a new-game type (S 0052c270) whose players come
    /// from the setup's slots (S 005abb60), written by no start path [known]; the name [inferred].
    /// </summary>
    public const int FreeGameAlias = 100;

    /// <summary>
    /// A campaign map of the <c>.a2m</c> form (map part and logic part): <c>StartCampaignMap</c> S 005df2c0 for a map of
    /// any kind but 0. Not a new-game type, yet the players come from the map's slots (S 005abb60) and <c>onStarted</c>
    /// runs (<c>Game_LoadWorldFromDescriptor</c> S 005ac770) [known].
    /// </summary>
    public const int CampaignA2m = 0x65;

    /// <summary>
    /// The path table's second number for <see cref="Tutorial"/>'s folder: a new-game type (S 0052c270), written by no start
    /// path [known]; the name [inferred].
    /// </summary>
    public const int TutorialAlias = 0x66;

    /// <summary>
    /// The path table's second number for <see cref="UserMap"/>'s folder: <c>Game_CreatePlayersFromDescriptor</c>
    /// S 005abb60 copies the setup's slots for it, written by no start path [known]; the name [inferred].
    /// </summary>
    public const int UserMapAlias = 0x67;

    /// <summary>
    /// A save (<c>.aav</c>): <c>GameLoadDescriptor::SetMapName</c> S 005a9c10, from the load panel (<c>StartPendingMap</c>
    /// S 005d9fd0), <c>ContinueLastSavegame</c> S 005dfef0 and the <c>-start</c> option (<c>App_CmdLine_StartGameFile</c>
    /// S 00401420); every save is written with it. No new players, no <c>onStarted</c>, but <c>onLoaded</c>
    /// (save-format.md §3.8) [known].
    /// </summary>
    public const int Save = 0x6e;
}
