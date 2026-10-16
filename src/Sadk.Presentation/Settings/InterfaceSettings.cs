using Sadk.Engine.Settings;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The fonts the screens' text is drawn in (<see cref="Ui.UiFonts"/>): the Garamond roles and the plain roles.
/// </summary>
public enum InterfaceFont
{
    /// <summary>
    /// Instrument Serif (SIL Open Font License; the engine's <c>fonts/instrument-serif/</c>), a condensed vector serif
    /// close to the original's Garamond LightCondensed, drawn with multichannel signed distance fields so it stays sharp at
    /// every size, and given the original glyphs' look (emboss, outline, shadow) by <c>ui/text/garamond.gdshader</c>. The
    /// refined look and the default.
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
    /// The font of headings, menu entries and sublines.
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
}
