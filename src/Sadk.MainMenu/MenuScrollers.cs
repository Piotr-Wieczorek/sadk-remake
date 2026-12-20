using Godot;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Core.MainMenu;

/// <summary>
/// <c>controltype="Scroller"</c> (<c>nUi::Scroller</c>, kind 0x1f, 0x400 bytes, ctor S 004c9d20, vtable 007e1e3c): a clipping
/// frame over a larger <c>bigchild</c> that pans with the cursor, without wheel or drag. <c>LoadFromXml</c> S 004c9ca0 reads the
/// <c>bigchild</c> member (its children are the scroller's content), <c>smoothing</c> (default 0.02) and <c>clipping</c>
/// (default true). <c>Update</c> S 004ca2e0 sets the target from the cursor (<see cref="MainMenuRules.ScrollTarget"/>, also with
/// the cursor outside the frame), eases towards it (<see cref="MainMenuRules.Scroll"/>) and places the big child at
/// <see cref="MainMenuRules.BigChildOffset"/>. [known]
/// </summary>
public partial class MenuScroller : Control
{
    /// <summary>
    /// The widget kind (<c>controltype="Scroller"</c>, lower case). The builder makes the scroller; its content is built by
    /// <see cref="Setup"/>, which the screen that shows it calls (the main menu's campaign panel).
    /// </summary>
    public const string Kind = "scroller";

    Vector2 scroll, target;
    double carry;
    float smoothing = 0.02f;

    /// <summary>
    /// The <c>bigchild</c>, whose children the layout's content is built into.
    /// </summary>
    public Control BigChild { get; private set; } = null!;

    /// <summary>
    /// Builds the big child and its content (the base builder does not, as <c>bigchild</c> has no <c>controltype</c>).
    /// </summary>
    public void Setup(UiBuilder ui, UiElement e)
    {
        smoothing = MainMenuRules.ParseFloat(e.Attr("smoothing"), 0.02f);
        ClipContents = e.Bool("clipping", true);
        var big = e.Child("bigchild");
        var r = big.Rect(Size, ui.Screen);
        BigChild = new Control { Name = "bigchild", Size = r.Size, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(BigChild);
        foreach (var child in big.Created()) ui.Build(child, BigChild, r.Size);
        Place();
    }

    /// <summary>
    /// S 004ca060 (from <c>SwitchPanel</c> on leaving the campaign panel): the scroll snapped to the cursor's target.
    /// </summary>
    public void Reset()
    {
        target = MainMenuRules.ScrollTarget(GetGlobalMousePosition(), GetGlobalRect());
        scroll = target;
        carry = 0;
        Place();
    }

    public override void _Process(double delta)
    {
        if (BigChild is null || !IsVisibleInTree()) return;
        target = MainMenuRules.ScrollTarget(GetGlobalMousePosition(), GetGlobalRect());
        scroll = MainMenuRules.Scroll(scroll, target, smoothing, delta, ref carry);
        Place();
    }

    void Place()
    {
        if (BigChild is null) return;
        var offset = MainMenuRules.BigChildOffset(scroll, Size, BigChild.Size);
        // a big child smaller than the frame stays where it is
        BigChild.Position = new Vector2(Size.X < BigChild.Size.X ? offset.X : 0, Size.Y < BigChild.Size.Y ? offset.Y : 0);
    }
}

/// <summary>
/// The credits (<c>creditsText</c>, a <c>nUi::TextScroller</c>, ctor S 004cab50): lines that rise over the screen and fade near its
/// edges (frontend-screens.md §3.8). <see cref="Fill"/> is <c>FillCreditsText</c> S 005e2550 with <c>AddLine</c> S 004cacb0; the
/// movement is <c>ScrollLine</c> S 004ca740 / <c>Update</c> S 004ca8f0. [known] except where marked.
/// </summary>
public partial class CreditsScroller : Control
{
    float speed = 0.05f, border = 100f, cursor;
    readonly Dictionary<CreditsStyle, (string Font, float Before, float After)> styles = new()
    {
        // the constructor's spacings (S 004cab50), the fonts' roles as the install's layout names them
        [CreditsStyle.Percent] = ("Chapter_Garamond", 35, 35),
        [CreditsStyle.Gatter] = ("Head_Garamond", 45, 45),
        [CreditsStyle.Default] = ("Subline_Garamond", 21, 21),
    };

    /// <summary>
    /// Reads the element's attributes: <c>scrollSpeed</c> (default 0.05, relative screen units per second), <c>fadeBorder</c>
    /// (default 100 px), and per style its font (<c>fontPercent</c>, <c>fontGatter</c>, <c>fontDefault</c>) and its spacings
    /// before and after a line (<c>spacingPercentBefore</c> …). [inferred] the six spacing attributes' fields, from their names.
    /// </summary>
    public void Setup(UiElement e)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        speed = MainMenuRules.ParseFloat(e.Attr("scrollSpeed"), speed);
        border = MainMenuRules.ParseFloat(e.Attr("fadeBorder"), border);
        foreach (var (style, name) in new[] { (CreditsStyle.Percent, "Percent"), (CreditsStyle.Gatter, "Gatter"), (CreditsStyle.Default, "Default") })
        {
            var s = styles[style];
            styles[style] = (e.Attr("font" + name) ?? s.Font, MainMenuRules.ParseFloat(e.Attr($"spacing{name}Before"), s.Before),
                MainMenuRules.ParseFloat(e.Attr($"spacing{name}After"), s.After));
        }
    }

    /// <summary>
    /// <c>FillCreditsText</c> S 005e2550: the lines cleared, then <c>cr000</c>, <c>cr001</c>, … added until a key is missing from
    /// the text tables. [inferred] the first line starts at the frame's bottom edge (the doc does not give the cursor's start).
    /// The remake's own credits (<see cref="MainMenuRules.RemakeCreditsKey"/>) come first, then the original's.
    /// </summary>
    public void Fill(TextService? texts)
    {
        foreach (var c in GetChildren()) { RemoveChild(c); c.QueueFree(); }
        cursor = Size.Y;
        if (texts is null) return;
        for (int i = 0; texts.TryFetch(MainMenuRules.RemakeCreditsKey(i), out var line); i++) AddLine(texts, line);
        for (int i = 0; texts.TryFetch(MainMenuRules.CreditsKey(i), out var line); i++) AddLine(texts, line);
    }

    // AddLine S 004cacb0: the style from the first character, the spacing before, one label at x = 100, the spacing after; a
    // remaining text that starts with '!' is a text key
    void AddLine(TextService texts, string line)
    {
        var (style, text) = MainMenuRules.CreditsLine(line);
        var (font, before, after) = styles[style];
        if (before != 0) cursor += before;
        var label = new Label { Text = texts.Localize(text), MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        UiFonts.StyleLayout(label, font);
        AddChild(label);
        label.Position = new Vector2(100, cursor);
        // the spacings alone advance the cursor (the label's own height does not)
        cursor += after;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        float step = (float)delta * speed * GetViewportRect().Size.Y;
        foreach (var node in GetChildren())
        {
            if (node is not Label line) continue;
            float y = line.Position.Y;
            if (y < 0)
            {
                RemoveChild(line);
                line.QueueFree();
                continue;
            }
            line.Position = new Vector2(line.Position.X, y - step);
            line.Modulate = new Color(1, 1, 1, MainMenuRules.CreditsAlpha(y, Size.Y, border, 1f));
        }
    }
}
