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
/// The interface's settings (<c>&lt;Interface&gt;</c> of the game folder's <c>settings.xml</c>). A new font rebuilds the UI theme,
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
    /// The interface's size in percent of the original's pixels, 0 for Auto (the default): the screen's own scale, 200 on a
    /// Retina screen, Windows' display scaling there (<see cref="Ui.UiScale"/>). The remake's: the original draws its
    /// layouts at their pixels.
    /// </summary>
    [Setting("size", Min = 0, Max = 300, Choices = new[] { 0, 75, 100, 125, 150, 175, 200, 250, 300 })]
    public int Size { get; set; }

    /// <summary>
    /// The fonts of the screens' texts (every font the original's layouts name).
    /// </summary>
    [Setting("font")]
    public InterfaceFont Font { get; set; } = InterfaceFont.Vector;

    /// <summary>
    /// The original's mouse cursors (<c>cursors.xml</c>, <see cref="Ui.UiCursor"/>), the default; off, the system's cursor (the
    /// remake's setting).
    /// </summary>
    [Setting("originalCursor")]
    public bool OriginalCursor { get; set; } = true;

    /// <summary>
    /// Whether the performance display shows over every screen (<see cref="Sadk.Presentation.Diagnostics.PerformanceHud"/>:
    /// the frame times as a graph, the main thread's, the renderer's and the graphics processor's time, the garbage and
    /// the memory); its key (F3, <c>engine.performance</c>) switches it.
    /// </summary>
    [Setting("performance")]
    public bool Performance { get; set; }
}
