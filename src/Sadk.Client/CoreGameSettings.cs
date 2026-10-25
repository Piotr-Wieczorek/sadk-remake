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
/// and the cursor in the section <c>input</c> (the original's <c>!INPUT</c>) on the engine's keys tab, the pause band and the
/// autosave in the section <c>game</c> (<c>!GAME</c>) on core.game's own tab <see cref="GameTab"/>, the original's controls among
/// them (<see cref="OriginalControls"/>). The defaults are the original's
/// (<c>UserProfile_ResetSettingsDefaults</c> S 00579c00) where it has the option.
/// <para>
/// Declared by the client entry point's settings stage; until a mod set with core.game's client code is loaded (headless runs,
/// tests) every value reads as its default.
/// </para>
/// </summary>
public sealed class CoreGameSettings : ISettingsStage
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
    /// <c>cAutosave</c> (<c>UserProfile +0x04</c>): the autosave interval in seconds, 0 off; 600 (S 00579c00). The autosave writes
    /// when more than this many seconds of real time have passed (<c>nGame::Autosave::Update</c> S 0078b040).
    /// </summary>
    public const string AutosaveName = "core.game.autosave";

    /// <summary>
    /// The original 3D lobby's options (<c>UserProfile +0x98</c> shadows 0..3, <c>+0x9c</c> mirror 0..1, <c>+0xa8</c> shader detail
    /// 0..1, <c>+0xa0</c> texture quality 0..1, <c>+0xa4</c> object details 0..2, <c>+0xac</c> invert mouse; all 0 / off, S 00579c00).
    /// Stored only: the remake has no lobby, so the panel shows them disabled, as the original does without one.
    /// </summary>
    public const string LobbyShadows = "core.game.lobby.shadows", LobbyMirror = "core.game.lobby.mirror", LobbyShaders = "core.game.lobby.shaders",
        LobbyTextures = "core.game.lobby.textures", LobbyObjects = "core.game.lobby.objects", LobbyInvertMouse = "core.game.lobby.invertMouse";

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
    /// core.game's options tab (<c>!GAME</c>, the original's group title): the game's own options; other mods insert their game
    /// sections here (refined's switches).
    /// </summary>
    public const string GameTab = "game";

    /// <summary>
    /// The settings the options do not show (<see cref="ModSettings.Unlisted"/>): the 3D lobby's six, which do nothing without the
    /// lobby (the remake has none); they stay stored (the maintainer, 2026-10-19: lobby options only when they do something).
    /// </summary>
    public static IReadOnlyList<string> NotShown { get; } = new[]
    {
        LobbyShadows, LobbyMirror, LobbyShaders, LobbyTextures, LobbyObjects, LobbyInvertMouse,
    };

    public void Declare(ModSettings s) => DeclareAll(s);

    /// <summary>
    /// Declares core.game's user settings into <paramref name="s"/>.
    /// </summary>
    public static void DeclareAll(ModSettings s)
    {
        var user = SettingScope.User;
        // the camera and the cursor: the original's !INPUT group, inserted into the engine's keys tab beside the key bindings
        s.Section("input", "!INPUT", tab: Sadk.Presentation.Settings.EngineOptions.KeysTab);
        s.Choice(CameraStyle, nameof(MatchCameraStyle.Original), Enum.GetNames<MatchCameraStyle>(), user, "The match camera");
        s.Choice(ZoomName, nameof(MatchCameraZoom.Unlocked), Enum.GetNames<MatchCameraZoom>(), user, "The original camera's zoom");
        s.Float(ScrollSpeedName, 0.25f, 0f, 1f, user, "Scroll speed");
        s.Bool(InvertScrollingName, false, user, "Invert scrolling");
        s.Bool(BorderScrollingName, true, user, "Border scrolling");
        s.Bool(InvertLookName, false, user, "Invert mouse");
        s.Bool(SmartCursorName, true, user, "Smart cursor");
        // the game's options: the original's !GAME group on a tab of core.game's own
        s.Tab(GameTab, "!GAME");
        s.Section("game", "!GAME", tab: GameTab);
        s.Choice(PauseBarName, nameof(PauseBar.FullWidth), Enum.GetNames<PauseBar>(), user, "Pause band");
        s.Int(AutosaveName, 600, user, "Autosave interval in seconds, 0 off");
        s.Unlisted();
        s.Int(LobbyShadows, 0, 0, 3, user, "Lobby shadows");
        s.Int(LobbyMirror, 0, 0, 1, user, "Lobby mirror");
        s.Int(LobbyShaders, 0, 0, 1, user, "Lobby shader detail");
        s.Int(LobbyTextures, 0, 0, 1, user, "Lobby texture quality");
        s.Int(LobbyObjects, 0, 0, 2, user, "Lobby object details");
        s.Bool(LobbyInvertMouse, false, user, "Lobby invert mouse");
    }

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
}
