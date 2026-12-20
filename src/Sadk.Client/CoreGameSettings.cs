using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// Which camera a match is seen through (the user setting <see cref="CoreGameSettings.CameraStyle"/>).
/// </summary>
public enum MatchCameraStyle
{
    /// <summary>
    /// The original's match camera (<c>nGame::Camera</c>, camera-input-cutscenes.md §3.1 to §3.5; <see cref="Camera.MatchCamera"/>):
    /// five zoom steps, the tilt set by the zoom step, three turns (Insert, Delete), scrolling by the arrow keys, the window's
    /// edges and the middle button, looking around while the right button is held. The default.
    /// </summary>
    Original,

    /// <summary>
    /// The remake's free orbit camera (<c>Sadk.Presentation.Rendering.OrbitCamera</c>): any distance, turn and tilt.
    /// </summary>
    Free,
}

/// <summary>
/// How the original's match camera zooms (the user setting <see cref="CoreGameSettings.ZoomName"/>; the maintainer, 2026-10-19:
/// "in original mode, camera zoom levels should be fully unlocked").
/// </summary>
public enum MatchCameraZoom
{
    /// <summary>
    /// The remake's: the wheel zooms in small steps from the original's nearest view out to the free camera's farthest, the
    /// tilt following the original's tilt by zoom continuously (<see cref="Camera.CameraRules.TiltOf"/>). The default.
    /// </summary>
    Unlocked,

    /// <summary>
    /// The original's five zoom steps 0 to 4, the tilt set by the step (<c>OnWheelUp</c> S 00786960, <c>OnWheelDown</c>
    /// S 00786a10, <c>UpdateStandardView</c> S 00785c10).
    /// </summary>
    Steps,
}

/// <summary>
/// The map's weather (docs/remake/map-editor.md §3.3; <see cref="CoreGameSettings.WeatherName"/>): integrated graphics are a
/// target, so it has a cheap setting and an off switch.
/// </summary>
public enum MapWeather
{
    /// <summary>
    /// The weather's particles as the weather table gives them, and its sound.
    /// </summary>
    Full,

    /// <summary>
    /// A quarter of the particles (integrated graphics), and the sound.
    /// </summary>
    Low,

    /// <summary>
    /// No weather: no particles, no sound.
    /// </summary>
    Off,
}

/// <summary>
/// How wide the pause panel's band is drawn (<c>pause/bar</c> of <c>menuingame.xml</c>; the user setting
/// <see cref="CoreGameSettings.PauseBarName"/>).
/// </summary>
public enum PauseBar
{
    /// <summary>
    /// Across the whole screen, at the layout's height: the band reaches both edges on any screen. The default (the
    /// maintainer's choice).
    /// </summary>
    FullWidth,

    /// <summary>
    /// The layout's size (<c>2048 43</c> in pixels), centred: on a screen wider than that the band stops short of the
    /// edges, as in the original.
    /// </summary>
    Original,
}

/// <summary>
/// core.game's user settings (docs/remake/mods.md §6.2; <see cref="SettingScope.User"/>, kept in the mod profile): the options of
/// the original's options panel that belong to this game's screens and rules rather than to the engine (the maintainer,
/// 2026-10-18: what is not game specific stays an engine setting, what belongs to the base game is core.game's) and the remake's own
/// options of core.game. The camera options apply to the original's camera. Where the options show them (mods.md §6.2): the camera
/// and the cursor in the section <c>input</c> (the original's <c>!INPUT</c>) on the engine's keys tab above the key bindings, the
/// pause band and the autosave in the section <c>game</c> (<c>!GAME</c>) on the engine's game tab <see cref="GameTab"/>, the
/// network games' settings on core.game's own tab <see cref="MultiplayerTab"/>, the original's controls among them
/// (<see cref="OriginalControls"/>). The defaults are the original's
/// (<c>UserProfile_ResetSettingsDefaults</c> S 00579c00) where it has the option.
/// <para>
/// Declared by the attributes on this class (<see cref="UserSettingAttribute"/>, <see cref="OptionsTabAttribute"/>,
/// <see cref="OptionsSectionAttribute"/>), which the mod set reads from core.game's code as any mod's; until a mod set with
/// core.game's client code is loaded (headless runs, tests) every value reads as its default.
/// </para>
/// </summary>
[OptionsTab(MultiplayerTab, Title = "!MULTIPLAYER")]
// the camera and the cursor: the original's !INPUT group, inserted into the engine's keys tab above the key bindings
[OptionsSection("input", Title = "!INPUT", Tab = Sadk.Presentation.Settings.EngineOptions.KeysTab)]
// the game's options: the original's !GAME group on the engine's game tab, after the interface
[OptionsSection("game", Title = "!GAME", Tab = GameTab)]
// the network games: a tab of core.game's own, after the engine's tabs
[OptionsSection(MultiplayerTab, Title = "!MULTIPLAYER", Tab = MultiplayerTab)]
[UserSetting(CameraStyle, Default = nameof(MatchCameraStyle.Original), Choices = new[] { nameof(MatchCameraStyle.Original), nameof(MatchCameraStyle.Free) },
    Section = "input", Order = 1, Description = "The match camera")]
[UserSetting(ZoomName, Default = nameof(MatchCameraZoom.Unlocked), Choices = new[] { nameof(MatchCameraZoom.Unlocked), nameof(MatchCameraZoom.Steps) },
    Section = "input", Order = 2, Description = "The original camera's zoom")]
[UserSetting(ScrollSpeedName, Default = 0.25f, Min = 0, Max = 1, Section = "input", Order = 3, Description = "Scroll speed")]
[UserSetting(InvertScrollingName, Default = false, Section = "input", Order = 4, Description = "Invert scrolling")]
[UserSetting(BorderScrollingName, Default = true, Section = "input", Order = 5, Description = "Border scrolling")]
[UserSetting(InvertLookName, Default = false, Section = "input", Order = 6, Description = "Invert mouse")]
[UserSetting(SmartCursorName, Default = true, Section = "input", Order = 7, Description = "Smart cursor")]
[UserSetting(PauseBarName, Default = nameof(PauseBar.FullWidth), Choices = new[] { nameof(PauseBar.FullWidth), nameof(PauseBar.Original) },
    Section = "game", Order = 8, Description = "Pause band")]
[UserSetting(AutosaveName, Default = 600, Section = "game", Order = 9, Description = "Autosave interval in seconds, 0 off")]
[UserSetting(PauseMinimisedName, Default = true, Section = "game", Order = 10, Description = "Pause while minimised")]
// the maps' weather and day (the remake's own additions of a map's environment)
[UserSetting(WeatherName, Default = nameof(MapWeather.Full), Choices = new[] { nameof(MapWeather.Full), nameof(MapWeather.Low), nameof(MapWeather.Off) },
    Section = "game", Order = 11, Description = "The maps' weather")]
[UserSetting(DayName, Default = true, Section = "game", Order = 12, Description = "The maps' time of day runs")]
[UserSetting(Callsign, Default = DefaultCallsign, Section = MultiplayerTab, Order = 13, Description = "Callsign")]
[UserSetting(HostPort, Default = Sadk.Net.TinCat.TinCatConstants.DefaultGamePort, Section = MultiplayerTab, Order = 14, Description = "Host port")]
[UserSetting(PublicLanGame, Default = false, Section = MultiplayerTab, Order = 15, Description = "Make LAN game public")]
// stored only (NotShown)
[UserSetting(LobbyInvertMouse, Default = false, Unlisted = true, Order = 16, Description = "Lobby invert mouse")]
[UserSetting(LobbySaveUsername, Default = false, Unlisted = true, Order = 17, Description = "Remember lobby login")]
[UserSetting(LobbySavedUsername, Default = "", Unlisted = true, Order = 18, Description = "Saved lobby username")]
[UserSetting(LobbySavedCdKey, Default = "", Unlisted = true, Order = 19, Description = "Saved lobby CD key")]
[UserSetting(LobbyServerHost, Default = "", Unlisted = true, Order = 20, Description = "Optional lobby server host override")]
[UserSetting(LobbyServerPort, Default = 0, Unlisted = true, Order = 21, Description = "Optional lobby server port override")]
[UserSetting(LanLastAddress, Default = "", Unlisted = true, Order = 22, Description = "Address last joined with IP")]
public sealed class CoreGameSettings
{
    /// <summary>
    /// The match camera: <c>Original</c> or <c>Free</c> (the remake's own).
    /// </summary>
    public const string CameraStyle = "core.game.camera.style";

    /// <summary>
    /// The original camera's zoom: <c>Unlocked</c> (default) or <c>Steps</c> (<see cref="MatchCameraZoom"/>).
    /// </summary>
    public const string ZoomName = "core.game.camera.zoom";

    /// <summary>
    /// <c>sScrollSpeed</c> (<c>UserProfile +0x2c</c>, 0.25): the scroll step <c>(5 s)² · min(25 dt, 1)</c> per frame, the middle-button
    /// drag's factor <c>(10 s)²</c> (<c>UpdateStandardMode</c> S 00786e70).
    /// </summary>
    public const string ScrollSpeedName = "core.game.camera.scrollSpeed";

    /// <summary>
    /// <c>cInvertScrolling</c> (<c>UserProfile +0x28</c>, off): the middle-button drag moves the other way (S 00786e70).
    /// </summary>
    public const string InvertScrollingName = "core.game.camera.invertScrolling";

    /// <summary>
    /// <c>cBorderScrolling</c> (<c>UserProfile +0x30</c>, on): the mouse within a pixel of the window's edge scrolls (S 00786e70).
    /// </summary>
    public const string BorderScrollingName = "core.game.camera.borderScrolling";

    /// <summary>
    /// <c>cFreeCamera</c> (<c>UserProfile +0x33</c>, off; labelled <c>!INVERT MOUSE</c>): the look-around mode's vertical mouse axis
    /// is inverted (<c>UpdateLookAroundMode</c> S 00787310).
    /// </summary>
    public const string InvertLookName = "core.game.camera.invertLook";

    /// <summary>
    /// <c>cSmartCursor</c> (<c>UserProfile +0x31</c>, on): a menu that opens puts the mouse on its button (the action panel on its
    /// box's <c>focusedActionButton</c>, <c>PositionAtCursor</c> S 005f0880; a message box on its first button,
    /// <c>MessageBox2::Show</c> S 0062c0d0).
    /// </summary>
    public const string SmartCursorName = "core.game.smartCursor";

    /// <summary>
    /// The pause panel's band: <c>FullWidth</c> (default) or <c>Original</c> (the remake's own).
    /// </summary>
    public const string PauseBarName = "core.game.pauseBar";

    /// <summary>
    /// A match without other machines pauses while the window is minimised (the remake's own, on: the simulation runs on its
    /// own clock and would go on unseen; docs/remake/sim-boundary.md §4.3). The pause is the driver's
    /// (<see cref="Sadk.Presentation.Simulation.SimDriver.PauseWhenMinimised"/>), not the player's: the match goes on when the
    /// window is back.
    /// </summary>
    public const string PauseMinimisedName = "core.game.pauseMinimised";

    /// <summary>
    /// <c>cAutosave</c> (<c>UserProfile +0x04</c>): the autosave interval in seconds, 0 off; 600 (S 00579c00). The autosave writes
    /// when more than this many seconds of real time have passed (<c>nGame::Autosave::Update</c> S 0078b040).
    /// </summary>
    public const string AutosaveName = "core.game.autosave";

    /// <summary>
    /// The maps' weather (the remake's own, docs/remake/map-editor.md §3.3): <c>Full</c> (default), <c>Low</c> or <c>Off</c>
    /// (<see cref="MapWeather"/>).
    /// </summary>
    public const string WeatherName = "core.game.environment.weather";

    /// <summary>
    /// The maps' time of day runs (the remake's own, docs/remake/map-editor.md §3.3; on by default); off keeps every map at its own
    /// values, its day.
    /// </summary>
    public const string DayName = "core.game.environment.day";

    /// <summary>
    /// The original 3D lobby's mouse option (<c>UserProfile +0xac</c> invert mouse; off, S 00579c00). Stored only: the remake has
    /// no walkable lobby yet. The lobby's graphics options (<c>+0x98</c> .. <c>+0xa8</c>) are not settings of their own: the lobby
    /// is drawn with the game's (<c>Sadk.Presentation.Lobby.LobbyGraphics</c>; the maintainer, 2026-11-21).
    /// </summary>
    public const string LobbyInvertMouse = "core.game.lobby.invertMouse";

    /// <summary>Whether the lobby login dialog remembers the username and CD key (<c>SaveUsername</c> checkbox).</summary>
    public const string LobbySaveUsername = "core.game.lobby.saveUsername";

    /// <summary>Saved lobby account username (when <see cref="LobbySaveUsername"/> is enabled).</summary>
    public const string LobbySavedUsername = "core.game.lobby.username";

    /// <summary>Saved lobby CD key (when <see cref="LobbySaveUsername"/> is enabled).</summary>
    public const string LobbySavedCdKey = "core.game.lobby.cdKey";

    /// <summary>Optional override for the lobby server host (empty = use <c>lobby/config/LobbySettings.ini</c>).</summary>
    public const string LobbyServerHost = "core.game.lobby.host";

    /// <summary>Optional override for the lobby server port (0 = use <c>lobby/config/LobbySettings.ini</c>).</summary>
    public const string LobbyServerPort = "core.game.lobby.port";

    /// <summary>
    /// core.game's options tab <c>multiplayer</c> (<c>!MULTIPLAYER</c>): the settings of the network games, the LAN's now and the
    /// online lobby's to come (the maintainer, 2026-11-26).
    /// </summary>
    public const string MultiplayerTab = "multiplayer";

    /// <summary>
    /// The player's callsign in a network game (the name the session carries, <c>NComm_GetLocalPlayerName</c> S 0041f4e0); default
    /// <see cref="DefaultCallsign"/>, which an empty callsign also plays as. The original takes the profile's name
    /// (<c>UserProfile +0x40</c>, <c>default</c> when empty), which the remake's profile does not have [the remake's own].
    /// </summary>
    public const string Callsign = "core.game.multiplayer.callsign";

    /// <summary>
    /// The callsign a player has before choosing one (the maintainer, 2026-11-26).
    /// </summary>
    public const string DefaultCallsign = "Player";

    /// <summary>
    /// The TCP port a hosted game listens on; default the exe's <c>gamePort</c> 5479 (<c>NComm_NetworkConfig_LoadFromIni</c>
    /// S 0041ede0, also the install's effective value, network-session.md §6). A value outside 1..65535 hosts on
    /// <c>network.ini</c>'s <c>gamePort</c>.
    /// </summary>
    public const string HostPort = "core.game.multiplayer.port";

    /// <summary>
    /// Whether a LAN game this player hosts is public: on, it takes players from outside its local network too (they join with
    /// its IP and port; the port must reach the host); off, only the peers of the host's own networks
    /// (<c>Sadk.Session.Net.LanNetworks</c>) [the remake's own].
    /// </summary>
    public const string PublicLanGame = "core.game.multiplayer.public";

    /// <summary>The address last typed into "Join with IP" (<c>&lt;ip&gt;:&lt;port&gt;</c>).</summary>
    public const string LanLastAddress = "core.game.lan.address";

    /// <summary>
    /// The options panel's controls of the original (<c>menuoptions.xml</c>) that show core.game's settings, by setting: they keep
    /// their look, label and value mapping (<see cref="Options.OriginalOptions"/>) in core.game's sections.
    /// </summary>
    public static IReadOnlyDictionary<string, string> OriginalControls { get; } = new Dictionary<string, string>
    {
        [ScrollSpeedName] = "sScrollSpeed", [InvertScrollingName] = "cInvertScrolling", [BorderScrollingName] = "cBorderScrolling",
        [SmartCursorName] = "cSmartCursor", [InvertLookName] = "cFreeCamera", [AutosaveName] = "cAutosave",
    };

    /// <summary>
    /// The engine's options tab <c>game</c> (<see cref="Sadk.Presentation.Settings.EngineOptions.GameTab"/>), where core.game's
    /// section <c>!GAME</c> (the original's group title) stands after the interface; other mods insert their game sections
    /// there too.
    /// </summary>
    public const string GameTab = Sadk.Presentation.Settings.EngineOptions.GameTab;

    /// <summary>
    /// The settings the options do not show (<see cref="ModSettings.Unlisted"/>): the 3D lobby's invert mouse, which does nothing
    /// without a walkable lobby (the remake has none); it stays stored (the maintainer, 2026-10-19: lobby options only when they
    /// do something).
    /// </summary>
    public static IReadOnlyList<string> NotShown { get; } = new[]
    {
        LobbyInvertMouse, LobbySaveUsername, LobbySavedUsername, LobbySavedCdKey, LobbyServerHost, LobbyServerPort,
        LanLastAddress,
    };

    /// <summary>
    /// Declares core.game's user settings into <paramref name="s"/> as the mod set does from core.game's code (owner
    /// <c>core.game</c>): for a tool or a test that has no mod set.
    /// </summary>
    public static void DeclareAll(ModSettings s) => s.DeclareMod("core.game", new[] { typeof(CoreGameSettings) });

    /// <summary>
    /// The loaded set's settings (core.game's client entry point sets them at its load and takes them back at its unload);
    /// null without one.
    /// </summary>
    public static ModSettings? Current { get; internal set; }

    static readonly Lazy<ModSettings> defaults = new(() =>
    {
        var s = new ModSettings();
        DeclareAll(s);
        return s;
    });

    /// <summary>
    /// The settings read: the loaded set's when it declares core.game's, else the defaults.
    /// </summary>
    public static ModSettings Values => Current is { } c && c.Has(CameraStyle) ? c : defaults.Value;

    public static MatchCameraStyle Camera => Enum.Parse<MatchCameraStyle>(Values.Get<string>(CameraStyle));
    public static MatchCameraZoom Zoom => Enum.Parse<MatchCameraZoom>(Values.Get<string>(ZoomName));
    public static float ScrollSpeed => Values.Get<float>(ScrollSpeedName);
    public static bool InvertScrolling => Values.Get<bool>(InvertScrollingName);
    public static bool BorderScrolling => Values.Get<bool>(BorderScrollingName);
    public static bool InvertLook => Values.Get<bool>(InvertLookName);
    public static bool SmartCursor => Values.Get<bool>(SmartCursorName);
    public static PauseBar PauseBand => Enum.Parse<PauseBar>(Values.Get<string>(PauseBarName));
    public static int AutosaveSeconds => Values.Get<int>(AutosaveName);
    public static bool PauseMinimised => Values.Get<bool>(PauseMinimisedName);
    public static MapWeather Weather => Enum.Parse<MapWeather>(Values.Get<string>(WeatherName));
    public static bool DayRuns => Values.Get<bool>(DayName);
}
