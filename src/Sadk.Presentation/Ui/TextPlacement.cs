using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// Where the original puts a text in its widget (sadk-resurrected docs/sim/ui-toolkit.md §3.1, §3.4), in its own arithmetic,
/// so that the remake's texts stand on the same pixels in either interface font:
/// <list type="number">
/// <item><description>A text's place is relative to the screen: <c>pos</c> and <c>offset</c> are read in pixels and stored as
/// fractions of the screen (<c>Text::LoadFromXml</c> S 004b46d0 through <c>nUi_PixelsToRelativeY</c> S 004aab10: pixels ÷
/// the screen's height); a button's caption gets the centre of the button, 0.001 of the screen height higher, then a shift
/// per style (<c>Button::LayoutCaption</c> S 004afa10, <see cref="CaptionPoint"/>).</description></item>
/// <item><description><c>Text::Draw</c> S 004b43c0 turns the owner's place and the text's <c>offset + pos</c> (a float sum)
/// into pixels each on its own, <c>(int)(float)(screen × value + 0.5)</c> (<see cref="Pixels"/>), and gives the font the
/// sum with the alignment <c>| 1</c>: every text is centred vertically on its point.</description></item>
/// <item><description><c>BitmapFont::BuildGlyphQuads</c> S 004e2c60 starts the line at <c>y − lineHeight × 0.5</c> (stored as a
/// float) and puts each glyph at the truncated line top plus its <c>yOffset</c> (less half a pixel: Direct3D 9's pixel
/// centres, so the glyph's pixels land on whole rows); the line's baseline is the line top plus the font's
/// <c>base</c> (<see cref="LineTop"/>). The horizontal start is <c>x</c>, <c>x − width × 0.5</c> (centre) or
/// <c>x − width</c> (right), the glyphs at its truncated pen.</description></item>
/// </list>
/// A label of the remake draws its line from its top, the baseline one ascent below it: <see cref="LabelTop"/> gives the top
/// that puts the label's baseline on the original's. Every function here is pure, so the tests check it against the
/// original's numbers.
/// </summary>
public static class TextPlacement
{
    /// <summary>
    /// A fraction of the screen in pixels as <c>Text::Draw</c> S 004b43c0 converts a place: the screen's size times the value
    /// plus one half, stored as a float, truncated (<c>__ftol2_sse</c> S 006f2af0).
    /// </summary>
    public static int Pixels(float relative, int screen) => (int)(float)((double)screen * relative + 0.5);

    /// <summary>
    /// Pixels as a fraction of the screen (<c>nUi_PixelsToRelativeY</c> S 004aab10, and its twin for x): pixels ÷ the screen's
    /// size as floats.
    /// </summary>
    public static float Relative(float pixels, int screen) => pixels / (float)screen;

    /// <summary>
    /// The draw point of a text whose layout gives <c>pos</c> and <c>offset</c> in pixels (<c>Text::LoadFromXml</c>
    /// S 004b46d0), relative to its owner: <c>(int)(float)(screen × (offset + pos) + 0.5)</c> per axis (<c>Text::Draw</c>
    /// S 004b43c0, the offset first in the float sum).
    /// </summary>
    public static Vector2I Point(Vector2 pos, Vector2 offset, Vector2I screen) => new(
        Pixels(Relative(offset.X, screen.X) + Relative(pos.X, screen.X), screen.X),
        Pixels(Relative(offset.Y, screen.Y) + Relative(pos.Y, screen.Y), screen.Y));

    /// <summary>
    /// The draw point of a button's caption (<c>Button::LayoutCaption</c> S 004afa10, then <c>Text::Draw</c> S 004b43c0),
    /// relative to the button of size <paramref name="size"/> (pixels): its <c>pos</c> is half the button's size
    /// (<c>Deployment::GetHalfSize</c> S 004bbe50) with 0.001 of the screen height taken from y (a float constant widened
    /// to double, S 007df148), then by the style (the jump table at S 004afcf0, style − 1 indexing the bytes at S 004afd04):
    /// <list type="bullet">
    /// <item><description>1, 2, 3, 7 to 11: one pixel down (<c>nUi_PixelsToRelativeY(1)</c> added).</description></item>
    /// <item><description>4, 5: x is 32 pixels (<c>SetFromPixelsX</c>), four pixels down.</description></item>
    /// <item><description>12: no change.</description></item>
    /// <item><description>0, 6 and every other number: 0.002 of the screen height up (S 007dffa8).</description></item>
    /// </list>
    /// The text's <c>offset</c> (<paramref name="offset"/>, pixels) is added as in <see cref="Point"/>.
    /// </summary>
    public static Vector2I CaptionPoint(Vector2 size, int style, Vector2 offset, Vector2I screen) =>
        CaptionPoint(size, UiButtonStyles.Of(style), offset, screen);

    /// <summary>
    /// The draw point of a button's caption in a style (<see cref="UiButtonStyles"/>): half the button's size with 0.001 of the
    /// screen height taken from y, then the style's x in pixels (<see cref="UiButtonStyle.CaptionX"/>), its pixels down
    /// (<see cref="UiButtonStyle.CaptionDown"/>) and its fraction of the screen's height up (<see cref="UiButtonStyle.CaptionRaise"/>,
    /// widened to double as the original's constant is), then the text's offset (<see cref="CaptionPoint(Vector2, int, Vector2, Vector2I)"/>).
    /// </summary>
    public static Vector2I CaptionPoint(Vector2 size, UiButtonStyle style, Vector2 offset, Vector2I screen)
    {
        // GetHalfSize: the deployment's size (a fraction of the screen) times 0.5
        float x = Relative(size.X, screen.X) * 0.5f;
        float y = (float)(Relative(size.Y, screen.Y) * 0.5f - (double)0.001f);
        if (style.CaptionX is { } px) x = Relative(px, screen.X);
        if (style.CaptionDown != 0f) y = Relative(style.CaptionDown, screen.Y) + y;
        if (style.CaptionRaise != 0f) y = (float)(y - (double)style.CaptionRaise);
        return new(Pixels(Relative(offset.X, screen.X) + x, screen.X), Pixels(Relative(offset.Y, screen.Y) + y, screen.Y));
    }

    /// <summary>
    /// The top of the line of a text centred vertically on <paramref name="drawY"/> (<c>BuildGlyphQuads</c> S 004e2c60): the
    /// line's start <c>drawY − lineHeight × 0.5</c> stored as a float, truncated at each glyph. Its baseline lies
    /// <c>base</c> below it.
    /// </summary>
    public static int LineTop(int drawY, int lineHeight) => (int)(float)(drawY - lineHeight * 0.5);

    /// <summary>
    /// The left end of a single line <paramref name="width"/> pixels wide drawn at <paramref name="drawX"/> with the alignment
    /// <paramref name="align"/> (<c>left</c>, <c>center</c>, <c>right</c>; <c>BuildGlyphQuads</c> S 004e2c60: the start
    /// <c>x − width × 0.5</c> or <c>x − width</c>, stored as a float, the pen truncated at each glyph).
    /// </summary>
    public static int LineLeft(int drawX, float width, string align) => align switch
    {
        "center" => (int)(float)(drawX - width * 0.5),
        "right" => (int)(float)(drawX - (double)width),
        _ => drawX,
    };

    /// <summary>
    /// The line box of a font in whole pixels: its <c>base</c> (the ascent rounded) and its <c>lineHeight</c> (the ascent and
    /// the descent each rounded, summed). For the original's bitmap fonts these are the <c>.fnt</c>'s own values; for a vector
    /// font they are those of the bitmap font whose line box <c>UiFonts</c> gave it.
    /// </summary>
    public static (int Base, int LineHeight) LineBox(float ascent, float descent)
    {
        int b = (int)MathF.Round(ascent);
        return (b, b + (int)MathF.Round(descent));
    }

    /// <summary>
    /// The top of a label of the remake whose first line is to stand where the original draws a text centred on
    /// <paramref name="drawY"/>: the line top (<see cref="LineTop"/>) of the font's line box (<see cref="LineBox"/>). The label
    /// draws its baseline one ascent (<paramref name="ascent"/>) below its top, which for a bitmap font is the original's
    /// <c>base</c>; a vector font's ascent differs from its whole-pixel base by less than half a pixel, which the label
    /// cannot take (Godot snaps a control to whole pixels).
    /// </summary>
    public static int LabelTop(int drawY, float ascent, float descent) => LineTop(drawY, LineBox(ascent, descent).LineHeight);
}
