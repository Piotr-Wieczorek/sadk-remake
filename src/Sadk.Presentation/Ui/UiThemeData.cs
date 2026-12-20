using System.Globalization;
using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// How a button style draws its caption (<c>type</c> of a layout's button; <c>Button::LayoutCaption</c> S 004afa10 places it,
/// <c>Button::Draw</c> S 004afd10 draws it; ui-toolkit.md §3.4): its font, its colours idle and while the cursor is over the
/// button or presses it, its alignment and where it stands (<see cref="TextPlacement.CaptionPoint(Vector2, UiButtonStyle, Vector2, Vector2I)"/>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record UiButtonStyle
{
    /// <summary>
    /// The caption's font in both states (a font the layouts name, <see cref="UiLayoutFonts"/>); null: the button's own,
    /// <c>font</c> idle and <c>font_cursorover</c> while lit (the idle one when it names none), else its text's font
    /// (style 12).
    /// </summary>
    public string? Font { get; init; }

    /// <summary>
    /// The caption's colour idle; null: its text's own colour (style 12, which keeps what code sets later too).
    /// </summary>
    public Color? Colour { get; init; }

    /// <summary>
    /// The caption's colour while the cursor is over the button or presses it; null: no change.
    /// </summary>
    public Color? ColourActive { get; init; }

    /// <summary>
    /// The caption's alignment on its point (<c>left</c>, <c>center</c>, <c>right</c>); null: its text's.
    /// </summary>
    public string? Align { get; init; }

    /// <summary>
    /// The caption point's x in pixels from the button's left (<c>SetFromPixelsX</c>); null: the button's middle.
    /// </summary>
    public float? CaptionX { get; init; }

    /// <summary>
    /// Pixels the caption point moves down (<c>nUi_PixelsToRelativeY</c> added; 0: none).
    /// </summary>
    public float CaptionDown { get; init; }

    /// <summary>
    /// The fraction of the screen's height the caption point moves up, in the original's double arithmetic (0: none).
    /// </summary>
    public float CaptionRaise { get; init; }

    /// <summary>
    /// No caption is drawn (style 6).
    /// </summary>
    public bool CaptionHidden { get; init; }
}

/// <summary>
/// The button styles by number (a layout button's <c>type</c>, <see cref="UiButton.Style"/>), as theme data the layouts name: the
/// registry in the current scope first (a mod's style of a number of its own, or one of the original's numbers replaced in every
/// layout), then the original's (<see cref="Base"/>), else <see cref="Default"/>.
/// <code><![CDATA[
/// ctx.Register(UiButtonStyles.Registry, "40", UiButtonStyles.Default with { Font = "Chapter_Garamond", Colour = Colors.Gold });
/// // in a layout: <btGo controltype="picturebutton" type="40" …/>
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class UiButtonStyles
{
    /// <summary>
    /// The styles by their number as text (<c>"12"</c>).
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<UiButtonStyle> Registry = new("engine.buttonStyles");

    /// <summary>
    /// The caption's colour idle of every style but 4 and 12: (229, 209, 196) (<c>Button::Draw</c> S 004afd10).
    /// </summary>
    public static Color Standard => new(229 / 255f, 209 / 255f, 196 / 255f);

    /// <summary>
    /// A number's style that neither the registry nor the original names (0, and every number above 12 but the mods'):
    /// <c>Body_Arial</c>, standard and white, 0.002 of the screen's height up (S 007dffa8).
    /// </summary>
    public static UiButtonStyle Default { get; } = new()
    {
        Font = UiFonts.DefaultLayoutFont, Colour = Standard, ColourActive = Colors.White, CaptionRaise = 0.002f,
    };

    static readonly UiButtonStyle sublines = new() { Font = "Subline_Garamond", Colour = Standard, ColourActive = Colors.White, CaptionDown = 1f };

    static UiButtonStyle Left(Color idle) => new()
    {
        // SetAlignment(4) on the caption; x 32 pixels, four down
        Font = "Subline_Garamond", Colour = idle, ColourActive = Colors.White, Align = "left", CaptionX = 32f, CaptionDown = 4f,
    };

    /// <summary>
    /// The original's styles (the jump table of <c>LayoutCaption</c> at S 004afcf0, style − 1 indexing the bytes at S 004afd04,
    /// and <c>Draw</c> S 004afd10): 1, 2, 3 and 7 to 11 <c>Subline_Garamond</c>, one pixel down; 4 and 5 <c>Subline_Garamond</c>
    /// left-aligned at x 32, four pixels down, 4 grey 0.75 idle; 6 the default without a caption; 12 the button's own font and
    /// its text's colour, in place. Every other number is <see cref="Default"/>.
    /// </summary>
    public static IReadOnlyDictionary<int, UiButtonStyle> Base { get; } = new Dictionary<int, UiButtonStyle>
    {
        [1] = sublines, [2] = sublines, [3] = sublines,
        [4] = Left(new Color(0.75f, 0.75f, 0.75f)),
        [5] = Left(Standard),
        [6] = Default with { CaptionHidden = true },
        [7] = sublines, [8] = sublines, [9] = sublines, [10] = sublines, [11] = sublines,
        [12] = new UiButtonStyle(),
    };

    /// <summary>
    /// The style of a number: the registry's entry in the current scope, else the original's, else <see cref="Default"/>. Asked
    /// when a button is set up, not per frame.
    /// </summary>
    public static UiButtonStyle Of(int style)
    {
        var registry = Registry.Current;
        if (registry.Entries.Count > 0 && registry.TryGet(style.ToString(CultureInfo.InvariantCulture), out var own)) return own;
        return Base.TryGetValue(style, out var original) ? original : Default;
    }
}

/// <summary>
/// A font the layouts name (<c>font="Subline_Garamond"</c>): the theme's type variation a text in it takes, and the Garamond
/// role whose material draws it (null for a plain font).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record UiLayoutFont(string Variation, GaramondRole? Role = null);

/// <summary>
/// The fonts the layouts name, as theme data: a font's name (matched without case, as the original's
/// <c>UiResourceManager::GetFont</c> does) to the theme variation of the UI theme that draws it (<see cref="UiTheme"/>: a mod's
/// <c>ui/theme.tres</c> defines its own variations). The registry in the current scope is asked first, then the original's six
/// (<see cref="Base"/>). A mod's font that has a bitmap font of that name in a layer (<c>fonts/&lt;name&gt;.fnt</c>) is set up
/// at that font's size as the original's plain fonts are (<see cref="UiFonts.Apply"/>).
/// <code><![CDATA[
/// ctx.Register(UiLayoutFonts.Registry, "Runes_Big", new UiLayoutFont("MyModRunes"));
/// // in a layout: <text content="!mymod.title" font="Runes_Big"/>
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class UiLayoutFonts
{
    /// <summary>
    /// The fonts by the name the layouts give them, compared without case.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<UiLayoutFont> Registry = new("engine.layoutFonts", comparer: StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The original's fonts (ingame-ui.md §3.10): the three Garamond roles and the three plain fonts.
    /// </summary>
    public static IReadOnlyDictionary<string, UiLayoutFont> Base { get; } = new Dictionary<string, UiLayoutFont>(StringComparer.OrdinalIgnoreCase)
    {
        ["Head_Garamond"] = new(ThemeVariations.GaramondHead, GaramondRole.Head),
        ["Chapter_Garamond"] = new(ThemeVariations.GaramondChapter, GaramondRole.Chapter),
        ["Subline_Garamond"] = new(ThemeVariations.GaramondSubline, GaramondRole.Subline),
        ["Body_Arial"] = new(ThemeVariations.BodyArial),
        ["Mini_Silk"] = new(ThemeVariations.MiniSilk),
        ["small_no_alias_white"] = new(ThemeVariations.SmallNoAliasWhite),
    };

    /// <summary>
    /// The font of a name: the registry's entry in the current scope, else the original's; null for a name neither knows.
    /// </summary>
    public static UiLayoutFont? Find(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        var registry = Registry.Current;
        if (registry.Entries.Count > 0 && registry.TryGet(name, out var own)) return own;
        return Base.TryGetValue(name, out var original) ? original : null;
    }

    /// <summary>
    /// Every font by name: the original's, then the registry's in the current scope (a registered name replaces the original's
    /// of that name), the original's six in their order.
    /// </summary>
    public static IReadOnlyList<(string Name, UiLayoutFont Font)> All()
    {
        var registry = Registry.Current;
        var all = new List<(string, UiLayoutFont)>();
        foreach (var (name, font) in Base) all.Add((name, registry.TryGet(name, out var own) ? own : font));
        foreach (var e in registry.Entries)
            if (!Base.ContainsKey(e.Name)) all.Add((e.Name, e.Value));
        return all;
    }
}
