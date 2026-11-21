using System.Globalization;
using Godot;

namespace Core.MainMenu;

/// <summary>
/// The main menu's rules without its widgets (<c>nMenu::Main</c>, frontend-screens.md §3.2–§3.8), so tests reach them without
/// Godot running.
/// </summary>
public static class MainMenuRules
{
    /// <summary>
    /// <c>activePanel</c> (<c>Main +0x1f0</c>): 0 <c>PanelMain</c>, 1 <c>PanelSinglePlayer</c>, 2 <c>PanelCampaign</c>, 3 none (the
    /// constructor's value).
    /// </summary>
    public const int PanelMain = 0, PanelSinglePlayer = 1, PanelCampaign = 2, NoPanel = 3;

    /// <summary>
    /// The remake's own fourth panel, <c>PanelMods</c>: the mods' entries, when more than one has no button of the layout.
    /// </summary>
    public const int PanelMods = 4;

    /// <summary>
    /// The panels' element names below <c>Banner</c>, by panel number (none for 3).
    /// </summary>
    public static readonly string[] PanelNames = { "PanelMain", "PanelSinglePlayer", "PanelCampaign", "", "PanelMods" };

    /// <summary>
    /// The most mods' entries <c>PanelMain</c> takes as buttons of their own above <c>BtExitGame</c>; with more, one button there
    /// opens <see cref="PanelMods"/> with all of them (the banner's logo stands below <c>BtExitGame</c>'s row, so the main panel
    /// has room for one more row).
    /// </summary>
    public const int InlineEntries = 1;

    /// <summary>
    /// The buttons <c>OnInitLoadXml</c> S 005e0bb0 registers, by key (<c>HandleButtonClicks</c> S 005e27c0 polls the active
    /// panel's in this order); keys 0x0b..0x15 are the tiles <c>Campaign0..10</c>, 0x16 <c>CampaignBack1</c> (not in the layout).
    /// <c>BtMultiplayer</c> is not registered.
    /// </summary>
    public static readonly (int Panel, int Key, string Name)[] Buttons =
    {
        (0, 0, "BtSinglePlayer"), (0, 1, "BtLobby"), (0, 2, "BtSettings"), (0, 3, "BtCredits"), (0, 4, "BtExitGame"),
        (1, 5, "BtCampaign"), (1, 6, "BtFreegame"), (1, 7, "BtLoad"), (1, 8, "BtContinue"), (1, 9, "BtBack"),
        (2, 10, "CampaignBack0"), (2, 0x16, "CampaignBack1"),
    };

    /// <summary>
    /// The grey of a locked tile's texts and a disabled <c>BtContinue</c> (S 005df440, S 005e1dfd).
    /// </summary>
    public static readonly Color LockedColour = new(0.5f, 0.5f, 0.5f, 1f);

    /// <summary>
    /// The writes of <c>nMenu::System.worldActive</c> (<c>+0xb5</c>, <c>SetWorldActive</c> S 005d98f0, <c>ClearWorldActive</c>
    /// S 005d9900) that the main menu makes (lobby-rendering.md §3.9). While the flag is set the frame is drawn by
    /// <c>CLobby::Update</c>: the 3D world, the menu on top.
    /// </summary>
    public enum WorldWrite
    {
        /// <summary>
        /// A layout loaded through <c>nMenu::Object::LoadFromXml</c> S 0060cb80: the flag becomes its <c>BG_3D</c>
        /// (<see cref="LayoutWorldActive"/>); the menu's own load (<c>Main</c> S 005e0bff), and a dialog's (<c>Overlapped</c>
        /// S 0062e11f: the requester, the message box) clears it.
        /// </summary>
        LayoutLoaded,

        /// <summary>
        /// "Exit to desktop" (<c>BtExitGame</c>, S 005e27c0 key 4): the requester's load clears the flag, then the menu sets it again.
        /// </summary>
        ExitRequesterOpened,

        /// <summary>
        /// "Free game" (S 005e27c0 key 6): the free-game panel is made or shown and the flag set.
        /// </summary>
        FreeGameOpened,

        /// <summary>
        /// The free-game panel's <c>BindWidgets</c> sets the flag too.
        /// </summary>
        FreeGameBound,

        /// <summary>
        /// "Continue" (<c>BtContinue</c>, S 005e27c0 key 8, <c>ContinueLastSavegame</c> S 005dfef0): the flag is cleared before
        /// the save loads. The original clears it before it looks for the file (S 005e2bab), also when the file is missing and a
        /// message box opens instead; the remake clears it only when the save loads (a UI bug of the original, fixed outright).
        /// </summary>
        ContinueClicked,

        /// <summary>
        /// A mission tile (<c>StartCampaignMap</c> S 005df2c0).
        /// </summary>
        CampaignMapStarted,

        /// <summary>
        /// <c>FreeGamePanel::StartFreeGame</c> S 005e7350.
        /// </summary>
        FreeGameStarted,

        /// <summary>
        /// <c>CLobby::ProcessModeTransition</c> leaving the online lobby for the main screen: set. [TODO] S 004f5950: the remake has
        /// no online lobby.
        /// </summary>
        LobbyToMain,

        /// <summary>
        /// <c>CLobby::ProcessModeTransition</c> leaving the online lobby for the game screen: cleared. [TODO] S 004f5950.
        /// </summary>
        LobbyToGame,

        /// <summary>
        /// <c>Main</c>'s destructor: cleared.
        /// </summary>
        MenuDestroyed,
    }

    /// <summary>
    /// The flag after a write of the kind <paramref name="write"/>; <paramref name="bg3d"/> is the loaded layout's <c>BG_3D</c>
    /// for <see cref="WorldWrite.LayoutLoaded"/>. The options and the load panel are no <c>nMenu::Object</c> layouts (they do
    /// not call S 0060cb80) and write nothing [inferred].
    /// </summary>
    public static bool WorldActiveAfter(WorldWrite write, string? bg3d = null) => write switch
    {
        WorldWrite.LayoutLoaded => LayoutWorldActive(bg3d),
        WorldWrite.ExitRequesterOpened or WorldWrite.FreeGameOpened or WorldWrite.FreeGameBound or WorldWrite.LobbyToMain => true,
        _ => false,
    };

    /// <summary>
    /// A layout's <c>BG_3D</c> (<c>nMenu::Object::LoadFromXml</c> S 0060cb80): true or 1, case-insensitive; false when the
    /// attribute is missing (the install's <c>menumain.xml</c> and <c>menucampaign.xml</c> have <c>true</c>, the splash screens
    /// <c>false</c>, every other layout none).
    /// </summary>
    public static bool LayoutWorldActive(string? bg3d) => bg3d is not null && (bg3d.Equals("true", StringComparison.OrdinalIgnoreCase) || bg3d == "1");

    /// <summary>
    /// The camera preset <c>SwitchPanel</c> S 005df8b0 sets for a panel (<c>CLobbyCamera::SetPresetIndex</c> S 004f54b0, a cut):
    /// panel 0 preset 0, panel 1 preset 1; the campaign panel (and the remake's mods panel) makes no call (null), so the camera
    /// stays where it was.
    /// </summary>
    public static int? PresetOfPanel(int panel) => panel switch
    {
        PanelMain => 0,
        PanelSinglePlayer => 1,
        _ => null,
    };

    /// <summary>
    /// Whether the 3D village stands behind the menu: the flag is set and the user setting "3D menu background" is on
    /// (<see cref="MainMenuSettings.Backdrop"/>; the plain colour otherwise).
    /// </summary>
    public static bool BackdropShown(bool worldActive, bool setting) => worldActive && setting;

    /// <summary>
    /// <c>GoBackPanel</c> S 005dfc00: from the campaign panel to the single-player panel, from any other to the main panel.
    /// </summary>
    public static int BackFrom(int panel) => panel == PanelCampaign ? PanelSinglePlayer : PanelMain;

    /// <summary>
    /// The layout of <see cref="PanelMods"/>: <paramref name="count"/> entries from <paramref name="first"/> at
    /// <paramref name="spacing"/> (the original's panels' 80) and the back button below them. When the back button would pass
    /// <paramref name="last"/> (the row of <c>BtExitGame</c> with one more row, the lowest a main panel button stands), it takes
    /// that row and the entries scroll in the rows above it [the remake's own: the original's panels have a fixed set of buttons].
    /// </summary>
    public static ModsPanelLayout ModsPanel(int count, float first, float spacing, float last)
    {
        var entries = new float[count];
        for (int i = 0; i < count; i++) entries[i] = first + i * spacing;
        float back = first + count * spacing;
        if (back <= last + 0.5f || spacing <= 0) return new ModsPanelLayout(entries, back, count);
        int visible = Math.Clamp((int)Math.Floor((last - first) / spacing + 1e-3), 1, count);
        return new ModsPanelLayout(entries, last, visible);
    }

    /// <summary>
    /// A layout <c>hotkey</c> as <c>nUi::Object::LoadFromXml</c> S 004a76c0 reads it: one character is its character code
    /// (case-sensitive: <c>"s"</c> is 115), two digits a decimal code (<c>"27"</c> Esc, <c>"13"</c> Enter), anything else none
    /// (−1).
    /// </summary>
    public static int ParseHotkey(string? text) => text switch
    {
        { Length: 1 } => text[0],
        { Length: 2 } when char.IsAsciiDigit(text[0]) && char.IsAsciiDigit(text[1]) => (text[0] - '0') * 10 + (text[1] - '0'),
        _ => -1,
    };

    /// <summary>
    /// The character code a key press gives (the original dispatches hotkeys from <c>WM_CHAR</c>, <c>nUi::Root::HandleInputEvent</c>
    /// S 004913f0): the typed character, Esc 27, Enter 13, else −1.
    /// </summary>
    public static int CharCode(long unicode, Key key) => key switch
    {
        Key.Escape => 27,
        Key.Enter or Key.KpEnter => 13,
        _ => unicode > 0 ? (int)unicode : -1,
    };

    /// <summary>
    /// A float attribute as the original's <c>atof</c> reads it: a trailing <c>f</c> (<c>smoothing="0.05f"</c>) is ignored;
    /// <paramref name="fallback"/> without a number.
    /// </summary>
    public static float ParseFloat(string? text, float fallback)
    {
        if (text is null) return fallback;
        var t = text.Trim().TrimEnd('f', 'F');
        return float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    /// <summary>
    /// <c>MainMenuButton::Update</c> S 00630e80: the normal look's opacity moved towards 0 by <c>dt / fadeIn</c> while hovered and
    /// towards 1 by <c>dt / fadeOut</c> otherwise (a time of 0 or less moves nothing), clamped to 0..1.
    /// </summary>
    public static float Blend(float normalBlend, bool hovered, float dt, float fadeIn, float fadeOut)
    {
        if (hovered && fadeIn > 0) normalBlend -= dt / fadeIn;
        else if (!hovered && fadeOut > 0) normalBlend += dt / fadeOut;
        return Math.Clamp(normalBlend, 0f, 1f);
    }

    /// <summary>
    /// <c>nUi::Scroller::UpdateTargetFromCursor</c> S 004c9f00: the scroll target is the cursor's place over the frame as a
    /// fraction per axis, clamped to 0..1 (also with the cursor outside the frame).
    /// </summary>
    public static Vector2 ScrollTarget(Vector2 cursor, Rect2 frame) => new(
        frame.Size.X > 0 ? Math.Clamp((cursor.X - frame.Position.X) / frame.Size.X, 0f, 1f) : 0f,
        frame.Size.Y > 0 ? Math.Clamp((cursor.Y - frame.Position.Y) / frame.Size.Y, 0f, 1f) : 0f);

    /// <summary>
    /// The step of <c>nUi::Scroller::UpdateScrollPosition</c> S 004ca0a0.
    /// </summary>
    public const double ScrollStep = 0.01;

    /// <summary>
    /// <c>nUi::Scroller::UpdateScrollPosition</c> S 004ca0a0: after more than 0.5 s without an update the scroll only resyncs;
    /// otherwise, in fixed 0.01 s steps, <c>scroll += (target − scroll) · smoothing</c>. <paramref name="carry"/> keeps the time not
    /// yet stepped.
    /// </summary>
    public static Vector2 Scroll(Vector2 scroll, Vector2 target, float smoothing, double dt, ref double carry)
    {
        if (dt > 0.5)
        {
            carry = 0;
            return scroll;
        }
        carry += dt;
        while (carry >= ScrollStep)
        {
            scroll += (target - scroll) * smoothing;
            carry -= ScrollStep;
        }
        return scroll;
    }

    /// <summary>
    /// The scroller's <c>bigchild</c> offset in its frame (S 004ca0a0): <c>scroll · (frame − child)</c> per axis.
    /// </summary>
    public static Vector2 BigChildOffset(Vector2 scroll, Vector2 frame, Vector2 child) => scroll * (frame - child);

    /// <summary>
    /// A credits line's style (<c>nUi::TextScroller::AddLine</c> S 004cacb0): its first character picks the font role and the
    /// spacing (<c>%</c> the "percent" style, upper-cased; <c>#</c> the "gatter" style; any other the default) and is removed
    /// for the first two.
    /// </summary>
    public static (CreditsStyle Style, string Text) CreditsLine(string line) => line switch
    {
        ['%', .. var rest] => (CreditsStyle.Percent, rest.ToUpperInvariant()),
        ['#', .. var rest] => (CreditsStyle.Gatter, rest),
        _ => (CreditsStyle.Default, line),
    };

    /// <summary>
    /// The credits' text keys (<c>FillCreditsText</c> S 005e2550): <c>cr</c> and three digits from <c>cr000</c>, until one is
    /// missing.
    /// </summary>
    public static string CreditsKey(int i) => $"cr{i:000}";

    /// <summary>
    /// <c>nUi::TextScroller</c> S 004ca8f0: a line's opacity near the frame's edges, <paramref name="y"/> its place from the top
    /// and <paramref name="height"/> the frame's, faded over <paramref name="border"/> pixels at the top and the bottom.
    /// [TODO] S 004b3ce0: the original does not test <c>y &gt; height − border</c>, so its factor rises above 1 between the
    /// borders; whether the text draw clamps it is open (frontend-screens.md open question 3): clamped here.
    /// </summary>
    public static float CreditsAlpha(float y, float height, float border, float alpha)
    {
        if (border <= 0) return alpha;
        float a = y < border ? alpha * y / border : y > border ? alpha * (height - y) / border : alpha;
        return Math.Clamp(a, 0f, 1f);
    }

    /// <summary>
    /// The rows of mods' entries on <c>PanelMain</c>: from the place of the button they go above (<c>BtExitGame</c>), each one
    /// <paramref name="spacing"/> lower; that button moves below the last.
    /// </summary>
    public static (float[] Rows, float Moved) ExtraRows(float before, float spacing, int count)
    {
        var rows = new float[count];
        for (int i = 0; i < count; i++) rows[i] = before + i * spacing;
        return (rows, before + count * spacing);
    }
}

/// <summary>
/// The layout of the mods' panel (<see cref="MainMenuRules.ModsPanel"/>): the entries' rows (each at its place in the scrolled
/// list), the back button's row, and how many entries show at a time.
/// </summary>
/// <param name="Entries">the rows of the entries, the first at the panel's first row</param>
/// <param name="Back">the row of the back button</param>
/// <param name="Visible">the entries shown at a time; fewer than <see cref="Entries"/> when the list scrolls</param>
public readonly record struct ModsPanelLayout(float[] Entries, float Back, int Visible)
{
    /// <summary>
    /// The entries do not all fit: they scroll in the rows above the back button.
    /// </summary>
    public bool Scrolls => Visible < Entries.Length;

    /// <summary>
    /// The scroll positions: the first entry shown is one of 0 .. <c>Positions − 1</c>.
    /// </summary>
    public int Positions => Entries.Length - Visible + 1;
}

/// <summary>
/// The three line styles of the credits (<c>creditsText</c>'s <c>fontPercent</c>, <c>fontGatter</c>, <c>fontDefault</c> and their
/// spacings).
/// </summary>
public enum CreditsStyle
{
    Default,
    Percent,
    Gatter,
}
