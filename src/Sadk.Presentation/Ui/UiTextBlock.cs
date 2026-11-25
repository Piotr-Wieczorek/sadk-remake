using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// A text block (<c>nUi::TextBlock</c>, <c>TextBlock::Create</c> S 004b7b80): a text with inline tags laid out in the block's
/// rectangle by its rich-text layout (<c>RichTextLayout</c>), as the cinematic's <c>textMissionBlock</c> shows the map's name and
/// subtitle (<c>&lt;vcenter&gt;</c> + name + <c>"  &lt;_sub&gt;"</c> + subtitle, <c>PanelCinematic::Update</c> S 0062df00).
/// <list type="bullet">
/// <item><description><c>TextBlock::LoadFromXml</c> S 004b7e90: the element's <c>font</c> is the block's first font, registered under
/// <c>sys</c>; <c>TextBlock::SetFont</c> S 004b7aa0 registers more under a tag (<see cref="SetFont"/>).</description></item>
/// <item><description><c>TextBlock::SyncLayoutRect</c> S 004b7c50 on every <c>SetText</c> and <c>Update</c>: the layout's place is the
/// block's top left, its maximum width and height the block's size, in whole pixels.</description></item>
/// <item><description><c>RichTextLayout::SetText</c> S 004e4270: the text starts at the block's top; a line breaks at its last space
/// when it grows past the maximum width; lines stop once the next would pass the maximum height.</description></item>
/// <item><description><c>ApplyTag</c> S 004e3fa0: a tag naming a registered font switches the font for the segments after it;
/// <c>&lt;vcenter&gt;</c> sets the segments' vertical-centre bit, which the following segments keep; <c>&lt;top&gt;</c> and
/// <c>&lt;bottom&gt;</c> set or clear bits that the drawing does not read.</description></item>
/// <item><description><c>RichTextLayout::Render</c> S 004e3d20: a segment stands lower than its line's top by the difference of the
/// line's largest font base and its own font base (the baselines aligned), or by half that difference when its
/// vertical-centre bit is set.</description></item>
/// </list>
/// An unregistered tag is skipped: the original reads a null font for it and crashes (a harmful UI bug, fixed outright).
/// </summary>
[Sadk.Engine.ModApi]
public sealed partial class UiTextBlock : Control, IUiWidget
{
    /// <summary>
    /// The widget kind (<c>controltype="textblock"</c>).
    /// </summary>
    public const string Kind = "textblock";

    /// <summary>
    /// The tag of the block's first font.
    /// </summary>
    public const string SystemFont = "sys";

    readonly Dictionary<string, string?> fonts = new(StringComparer.Ordinal) { [SystemFont] = null };
    string text = "";
    bool dirty;

    /// <summary>
    /// The block's text, tags included (<c>TextBlock::SetText</c> S 004b7dc0 with <c>localize = false</c>).
    /// </summary>
    public string Text
    {
        get => text;
        set
        {
            if (text == value) return;
            text = value;
            Relayout();
        }
    }

    /// <summary>
    /// The layout's segments as the last layout placed them (one label each).
    /// </summary>
    public IReadOnlyList<Label> Segments => segments;

    readonly List<Label> segments = new();

    /// <inheritdoc/>
    public void Setup(UiBuilder ui, UiElement e)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        fonts[SystemFont] = e.Attr("font") ?? e.Child("text").Attr("font");
    }

    /// <summary>
    /// <c>TextBlock::SetFont</c> S 004b7aa0: a layout font (<c>Chapter_Garamond</c>) the tag <c>&lt;<paramref name="tag"/>&gt;</c>
    /// switches to.
    /// </summary>
    public void SetFont(string tag, string? layoutFont)
    {
        fonts[tag] = layoutFont;
        Relayout();
    }

    /// <summary>
    /// A piece of text in one font, with the vertical-centre bit of its tags.
    /// </summary>
    public readonly record struct Segment(string Text, string Font, bool VCenter);

    /// <summary>
    /// Splits a tagged text into its segments (<c>ApplyTag</c> S 004e3fa0): a tag between <c>&lt;</c> and <c>&gt;</c> that names
    /// a font in <paramref name="fonts"/> switches the font; <c>vcenter</c> sets the vertical-centre bit for what follows;
    /// <c>top</c> and <c>bottom</c> clear it [inferred: the drawing tests only the vertical-centre bit]; any other tag is
    /// skipped.
    /// </summary>
    public static List<Segment> Parse(string text, ICollection<string> fonts)
    {
        var list = new List<Segment>();
        string font = SystemFont;
        bool vcenter = false;
        var run = new System.Text.StringBuilder();
        void Cut()
        {
            if (run.Length > 0) list.Add(new Segment(run.ToString(), font, vcenter));
            run.Clear();
        }
        for (int i = 0; i < text.Length; i++)
        {
            int close = text[i] == '<' ? text.IndexOf('>', i + 1) : -1;
            if (close < 0)
            {
                run.Append(text[i]);
                continue;
            }
            string tag = text.Substring(i + 1, close - i - 1);
            Cut();
            if (tag == "vcenter") vcenter = true;
            else if (tag is "top" or "bottom") vcenter = false;
            else if (fonts.Contains(tag)) font = tag;
            i = close;
        }
        Cut();
        return list;
    }

    /// <summary>
    /// How far below its line's top a segment stands (<c>RichTextLayout::Render</c> S 004e3d20): the line's largest base less
    /// its own, halved when its vertical-centre bit is set.
    /// </summary>
    public static int SegmentDrop(int lineBase, int segmentBase, bool vcenter) =>
        vcenter ? (lineBase - segmentBase) / 2 : lineBase - segmentBase;

    void Relayout()
    {
        if (dirty) return;
        dirty = true;
        Callable.From(Layout).CallDeferred();
    }

    public override void _Notification(int what)
    {
        if (what is (int)NotificationResized or (int)NotificationThemeChanged or (int)NotificationEnterTree) Relayout();
    }

    void Layout()
    {
        dirty = false;
        if (!IsInsideTree()) return;
        foreach (var l in segments) l.QueueFree();
        segments.Clear();
        // words (with their spaces) per segment, so a line can break at its last space
        var words = new List<(string Text, string Font, bool VCenter)>();
        var styles = new Dictionary<string, Label>();
        foreach (var s in Parse(text, fonts.Keys))
        {
            if (!styles.TryGetValue(s.Font, out var style))
            {
                style = UiFonts.StyleLayout(new Label(), fonts[s.Font]);
                style.Visible = false;
                AddChild(style);
                styles[s.Font] = style;
            }
            int start = 0;
            for (int i = 0; i <= s.Text.Length; i++)
            {
                if (i < s.Text.Length && !(s.Text[i] == ' ' && (i + 1 == s.Text.Length || s.Text[i + 1] != ' '))) continue;
                int end = Math.Min(i + 1, s.Text.Length);
                if (end > start) words.Add((s.Text[start..end], s.Font, s.VCenter));
                start = end;
            }
        }
        float maxWidth = Size.X, maxHeight = Size.Y, top = 0;
        int w = 0;
        while (w < words.Count)
        {
            // one line: as many words as fit the width (at least one)
            float x = 0;
            int first = w;
            var line = new List<(string Text, string Font, bool VCenter, float X)>();
            while (w < words.Count)
            {
                var (t, key, vc) = words[w];
                var style = styles[key];
                float width = Measure(style, t);
                if (w > first && x + Measure(style, t.TrimEnd()) > maxWidth) break;
                line.Add((t, key, vc, x));
                x += width;
                w++;
            }
            int lineBase = 0, lineHeight = 0;
            foreach (var part in line)
            {
                var (b, h) = Box(styles[part.Font]);
                lineBase = Math.Max(lineBase, b);
                lineHeight = Math.Max(lineHeight, h);
            }
            if (top > 0 && top + lineHeight > maxHeight) break;
            // the line's words as runs of one font and bit
            for (int i = 0; i < line.Count;)
            {
                int j = i;
                var run = new System.Text.StringBuilder();
                while (j < line.Count && line[j].Font == line[i].Font && line[j].VCenter == line[i].VCenter) run.Append(line[j++].Text);
                var style = styles[line[i].Font];
                var label = UiFonts.StyleLayout(new Label { Text = run.ToString(), MouseFilter = MouseFilterEnum.Ignore }, fonts[line[i].Font]);
                AddChild(label);
                var (b, _) = Box(style);
                float margin = style.GetThemeStylebox("normal")?.GetMargin(Side.Top) ?? 0f;
                label.Position = new Vector2(line[i].X, top + SegmentDrop(lineBase, b, line[i].VCenter) - margin);
                segments.Add(label);
                i = j;
            }
            top += lineHeight;
        }
        foreach (var style in styles.Values) style.QueueFree();
    }

    static float Measure(Label style, string t)
    {
        var font = style.GetThemeFont("font");
        int size = style.GetThemeFontSize("font_size");
        return font?.GetStringSize(t, HorizontalAlignment.Left, -1, size).X ?? 0f;
    }

    static (int Base, int LineHeight) Box(Label style)
    {
        var font = style.GetThemeFont("font");
        int size = style.GetThemeFontSize("font_size");
        return TextPlacement.LineBox(font?.GetAscent(size) ?? 0f, font?.GetDescent(size) ?? 0f);
    }
}
