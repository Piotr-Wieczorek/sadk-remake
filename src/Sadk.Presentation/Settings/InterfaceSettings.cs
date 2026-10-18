using Sadk.Engine.Settings;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The fonts the screens' text is drawn in (<see cref="Ui.UiFonts"/>): the Garamond roles and the plain roles.
/// </summary>
public enum InterfaceFont
{
    /// <summary>
    /// Vector fonts, one style per font of the original (the UI theme's variations, <see cref="Ui.UiFonts"/>), drawn with
    /// multichannel signed distance fields so they stay sharp at every size: Instrument Serif (the engine's
    /// <c>fonts/instrument-serif/</c>) for the original's Garamond LightCondensed roles, given the original glyphs' look
    /// (emboss, outline, shadow) by <c>ui/text/garamond.gdshader</c>; Liberation Sans (<c>fonts/liberation/</c>, metric
    /// compatible with the original's Arial) for <c>Body_Arial</c> and <c>small_no_alias_white</c>; Liberation Mono Bold for
    /// the pixel font <c>Mini_Silk</c>; each with the original glyphs' size, advance, colours, outline and shadow (all SIL
    /// Open Font License). The refined look and the default.
    /// </summary>
    Vector,

    /// <summary>
    /// The original's bitmap fonts from the language folder (<c>fonts/Head_Garamond.fnt</c>, <c>Chapter_Garamond.fnt</c>,
    /// <c>Subline_Garamond.fnt</c>, and for the plain roles <c>Body_Arial.fnt</c>, <c>Mini_Silk.fnt</c>,
    /// <c>small_no_alias_white.fnt</c>), at the sizes they were drawn for, with their look baked into the glyphs.
    /// </summary>
    Original,
}

/// <summary>
/// How wide the pause panel's band is drawn (<c>pause/bar</c> of <c>menuingame.xml</c>).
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
/// The interface's settings (<c>&lt;Interface&gt;</c> of the game folder's <c>settings.xml</c>). A change rebuilds the UI theme,
/// so every screen follows at once.
/// </summary>
[SettingsSection("Interface", "!engine.interface")]
public sealed class InterfaceSettings : SettingsSection
{
    /// <summary>
    /// The game's interface settings (bound to the game folder's <c>settings.xml</c> at the start).
    /// </summary>
    public static InterfaceSettings Current { get; } = new();

    /// <summary>
    /// The fonts of the screens' texts (every font the original's layouts name).
    /// </summary>
    [Setting("font")]
    public InterfaceFont Font { get; set; } = InterfaceFont.Vector;

    /// <summary>
    /// The original's "smart cursor" (<c>menuoptions.xml cSmartCursor</c>, <c>UserProfile +0x31</c>): a menu that opens puts
    /// the mouse on its button (the action panel on its box's <c>focusedActionButton</c>, <c>PositionAtCursor</c> S 005f0880; a
    /// message box on its first button, <c>MessageBox2::Show</c> S 0062c0d0). On by default
    /// (<c>UserProfile_ResetSettingsDefaults</c> S 00579c00).
    /// </summary>
    [Setting("smartCursor")]
    public bool SmartCursor { get; set; } = true;

    /// <summary>
    /// The pause panel's band: across the whole screen (default) or at the layout's size as in the original.
    /// </summary>
    [Setting("pauseBar")]
    public PauseBar PauseBar { get; set; } = PauseBar.FullWidth;
}
