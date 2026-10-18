using System.Globalization;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The look of a quest line (<c>nMenu::QuestInfo</c>, template <c>l_quest</c> of <c>templates.xml</c>), as
/// <c>QuestInfo::LoadFromXml</c> S 00627400 reads it: the text colour <c>color</c> (+0x33c), <c>finishedColor</c> (+0x34c),
/// <c>unfinishedColor</c> (+0x35c), <c>inactiveOpacity</c> (+0x36c, a float) and <c>inactiveDelay</c> (+0x370, whole seconds).
/// What the layout leaves out keeps the constructor's value (<c>QuestInfo::ctor</c> S 00627ab0: opacity 0.4, delay 300; the
/// colours are not set there [inferred: zero]).
/// </summary>
public sealed record QuestLineStyle(Color Colour, Color Finished, Color Unfinished, float InactiveOpacity, int InactiveDelay)
{
    /// <summary>
    /// The style of a <c>quest</c> element (its template included).
    /// </summary>
    public static QuestLineStyle Read(UiElement e) => new(
        BuildMode.BuildMenuLayout.Colour(e.Attr("color")) ?? new Color(0, 0, 0, 0),
        BuildMode.BuildMenuLayout.Colour(e.Attr("finishedColor")) ?? new Color(0, 0, 0, 0),
        BuildMode.BuildMenuLayout.Colour(e.Attr("unfinishedColor")) ?? new Color(0, 0, 0, 0),
        LeadingFloat(e.Attr("inactiveOpacity")) ?? 0.4f,
        LeadingFloat(e.Attr("inactiveDelay")) is { } d ? (int)d : 300);

    // the original's XML numbers are read as the C runtime reads them: the leading number of the text ("0.4f" is 0.4)
    // [inferred: ai::xml::XmlDoc::GetAttrFloat's conversion was not read]
    static float? LeadingFloat(string? text)
    {
        if (text is null) return null;
        int n = 0;
        while (n < text.Length && (char.IsDigit(text[n]) || text[n] is '.' or '-' or '+')) n++;
        return float.TryParse(text.AsSpan(0, n), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>
    /// <c>inactiveDelay</c> as the timer takes it: the integer converted as an unsigned one (S 006274b0).
    /// </summary>
    public float Delay => (uint)InactiveDelay;
}

/// <summary>
/// One quest line's state (<c>nMenu::QuestInfo</c>, 0x380 bytes): the bound slot (+0x338, −1 none), the inactivity timer in
/// seconds (+0x374), the line's own alpha (+0x37c, faded between 1 and <c>inactiveOpacity</c>) and the widget's opacity (+0x140,
/// faded in when the line is bound). The text's alpha is the product of the two (<c>AppendColorTag</c> S 00627e30). Pure
/// presentation: nothing of it reaches the simulation.
/// </summary>
public sealed class QuestLineState
{
    // an owned animation of the line: a value faded linearly from one value to another over a time
    sealed class Fade
    {
        public required bool Alpha;
        public required float From, To, Duration;
        public float Time;
    }

    readonly List<Fade> fades = new();

    /// <summary>
    /// The bound slot, −1 none.
    /// </summary>
    public int Slot { get; private set; } = -1;

    /// <summary>
    /// The line is shown.
    /// </summary>
    public bool Visible { get; private set; }

    public float Timer { get; private set; }

    public float Alpha { get; private set; } = 1f;

    public float Opacity { get; private set; } = 1f;

    /// <summary>
    /// The alpha the text is drawn with.
    /// </summary>
    public float TextAlpha => Alpha * Opacity;

    /// <summary>
    /// <c>QuestInfo::SetQuestIndex</c> S 00627510: an unbound line that gets a slot is faded in (<c>nUi_FadeInObject</c>
    /// S 004c3d50: shown, its opacity from 0, or from the current one while a fade-in runs, to 1 over 1 s) and its timer
    /// restarted; a bound line only takes the new slot.
    /// </summary>
    public void Bind(int slot, QuestLineStyle style)
    {
        if (Slot == -1 && slot != -1)
        {
            var running = fades.Find(f => !f.Alpha);
            float from = running is not null ? Opacity : 0f;
            fades.RemoveAll(f => !f.Alpha);
            Visible = true;
            Opacity = from;
            fades.Add(new Fade { Alpha = false, From = from, To = 1f, Duration = 1f });
            Timer = style.Delay;
        }
        Slot = slot;
    }

    /// <summary>
    /// <c>QuestInfoPanel::Update</c> S 00627650 for a line left over: hidden and unbound (the slot set to −1 directly, without
    /// <see cref="Bind"/>).
    /// </summary>
    public void Unbind()
    {
        Visible = false;
        Slot = -1;
    }

    /// <summary>
    /// <c>QuestInfo::Update</c> S 00627ee0 after the text is set: the cursor over the line restarts the timer; a text changed
    /// within the last 10 ticks restarts it once it has run out (<c>ResetInactiveTimer</c> S 006274b0); without a running
    /// animation the timer falls by the frame's time, and when it is above 0 an alpha below 1 is faded back from
    /// <c>inactiveOpacity</c> to 1, else an alpha of 1 is faded to <c>inactiveOpacity</c>, each over 1 s. Then the line's
    /// animations advance (<c>Object::Update</c>).
    /// </summary>
    public void Update(float delta, bool hovered, bool textRecent, QuestLineStyle style)
    {
        if (Slot == -1) return;
        if (hovered) Timer = style.Delay;
        if (textRecent && Timer <= 0f) Timer = style.Delay;
        if (fades.Count == 0)
        {
            Timer -= delta;
            if (Timer > 0f)
            {
                if (Alpha != 1f) fades.Add(new Fade { Alpha = true, From = style.InactiveOpacity, To = 1f, Duration = 1f });
            }
            else if (Alpha == 1f) fades.Add(new Fade { Alpha = true, From = 1f, To = style.InactiveOpacity, Duration = 1f });
        }
        Advance(delta);
    }

    // the owned animations step (linear [inferred: the easing of AnimationAlphaFade was not read]); a finished one is removed
    void Advance(float delta)
    {
        for (int i = fades.Count - 1; i >= 0; i--)
        {
            var f = fades[i];
            f.Time += delta;
            float t = f.Duration > 0f ? Math.Clamp(f.Time / f.Duration, 0f, 1f) : 1f;
            float v = f.From + (f.To - f.From) * t;
            if (f.Alpha) Alpha = v;
            else Opacity = v;
            if (t >= 1f) fades.RemoveAt(i);
        }
    }
}

/// <summary>
/// The text of a quest line (<c>QuestInfo::Update</c> S 00627ee0) as coloured runs: the localised title in <c>color</c>; for a
/// quest with a progress text, <c>" ("</c>, then a text with a <c>/</c> as its part before the slash in <c>finishedColor</c>
/// when the quest is finished, else <c>unfinishedColor</c>, the slash in <c>color</c> and the rest in <c>finishedColor</c>
/// (both parts as they are), or a text without one localised in the finished or unfinished colour, and <c>")"</c> in
/// <c>color</c>. Every run's alpha is the line's <see cref="QuestLineState.TextAlpha"/> (the colours' own alpha is not used).
/// The original right-aligns the whole (<c>&lt;right&gt;</c>, <c>RichTextLayout::ApplyTag</c> S 004e3fa0).
/// </summary>
public static class QuestLineText
{
    public static IReadOnlyList<(string Text, Color Colour)> Runs(QuestChanged q, QuestLineStyle style, float alpha, Func<string, string> fetch)
    {
        Color A(Color c) => new(c.R, c.G, c.B, alpha);
        var runs = new List<(string, Color)> { (fetch(q.Id), A(style.Colour)) };
        if (q.Text.Length == 0) return runs;
        runs.Add((" (", A(style.Colour)));
        var state = A(q.Finished ? style.Finished : style.Unfinished);
        int slash = q.Text.IndexOf('/');
        if (slash < 0) runs.Add((fetch(q.Text), state));
        else
        {
            runs.Add((q.Text[..slash], state));
            runs.Add(("/", A(style.Colour)));
            runs.Add((q.Text[(slash + 1)..], A(style.Finished)));
        }
        runs.Add((")", A(style.Colour)));
        return runs;
    }
}

/// <summary>
/// The quest lines at the right edge (<c>nMenu::QuestInfoPanel</c>, <c>menuingame.xml &lt;questInfo&gt;</c>: 400 × 180 at the
/// bottom right, offset 0 −300; seven <c>quest</c> lines of template <c>l_quest</c>, 380 × 16, 16 pixels apart;
/// <c>QuestInfoPanel::LoadFromXml</c> S 00627c30 makes one line per <c>quest</c> child in order). While the game is not
/// paused (<c>QuestInfoPanel::Update</c> S 00627650) the lines are bound to the quests in use, visible and filled more than
/// 10 ticks ago, by the tick they were filled, then by slot (<see cref="QuestBook.Lines"/>); the lines left over are hidden.
/// Each line (<see cref="QuestLineState"/>, <see cref="QuestLineText"/>) shows its quest's title and progress in
/// <c>Body_Arial</c>, right-aligned in the line, and fades to <c>inactiveOpacity</c> after <c>inactiveDelay</c> seconds
/// without the cursor over it.
/// <para>
/// The original binds an eighth quest to a line that does not exist (the line vector's checked index,
/// <c>_invalid_parameter_noinfo</c>, ends the program); the remake leaves such quests out [the remake's own: presentation
/// only].
/// </para>
/// </summary>
public sealed partial class QuestInfoPanel : Control
{
    readonly QuestBook book = null!;
    readonly Func<bool> paused = null!;
    readonly List<(Control Line, HBoxContainer Runs, QuestLineState State, QuestLineStyle Style)> lines = new();

    public QuestInfoPanel() { }

    /// <param name="ui">builds the lines</param>
    /// <param name="panel">the built <c>questInfo</c></param>
    /// <param name="e">its element</param>
    /// <param name="book">the quest slots</param>
    /// <param name="paused">the game is paused (the panel stands still)</param>
    public QuestInfoPanel(UiBuilder ui, Control panel, UiElement e, QuestBook book, Func<bool> paused)
    {
        Name = "questLines";
        this.book = book;
        this.paused = paused;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        panel.AddChild(this);
        int n = 0;
        foreach (var layer in e.Layers)
            foreach (var x in layer.Elements("quest"))
            {
                var q = ui.Templates.Element(x);
                var r = q.Rect(panel.Size, ui.Screen);
                var line = new Control { Name = $"quest{n++}", Position = r.Position, Size = r.Size, MouseFilter = MouseFilterEnum.Ignore, Visible = false };
                // the text block (the member text, 380 x 16): the runs right-aligned in it, the line's top at the block's top
                // (RichTextLayout, ui-toolkit.md §3.2: the first line starts at the rectangle's y, a segment's top is the
                // line's plus the difference of the line's and its font's base, 0 for the one font of a quest line)
                var runs = new HBoxContainer { Name = "Text", Alignment = BoxContainer.AlignmentMode.End, MouseFilter = MouseFilterEnum.Ignore };
                runs.AddThemeConstantOverride("separation", 0);
                var text = q.Child("text");
                var tr = text.Exists ? text.Rect(r.Size, ui.Screen) : new Rect2(Vector2.Zero, r.Size);
                runs.Position = tr.Position;
                runs.Size = tr.Size;
                line.AddChild(runs);
                AddChild(line);
                lines.Add((line, runs, new QuestLineState(), QuestLineStyle.Read(q)));
                line.SetMeta("font", text.Attr("font") ?? q.Attr("font") ?? UiFonts.DefaultLayoutFont);
            }
    }

    /// <summary>
    /// The lines' states, in the layout's order.
    /// </summary>
    public IReadOnlyList<QuestLineState> Lines => lines.Select(l => l.State).ToList();

    /// <summary>
    /// The text a line shows (its runs joined).
    /// </summary>
    public string TextOf(int line) => line >= 0 && line < lines.Count
        ? string.Concat(lines[line].Runs.GetChildren().OfType<Label>().Select(l => l.Text)) : "";

    public override void _Process(double delta)
    {
        if (paused() || !IsVisibleInTree()) return;
        // QuestInfoPanel::Update S 00627650: bind in start order, hide the rest
        var bound = book.Lines();
        for (int i = 0; i < lines.Count; i++)
        {
            var (line, runs, state, style) = lines[i];
            if (i < bound.Count) state.Bind(bound[i].Slot, style);
            else if (state.Slot != -1 || line.Visible) state.Unbind();
        }
        var mouse = GetGlobalMousePosition();
        for (int i = 0; i < lines.Count; i++)
        {
            var (line, runs, state, style) = lines[i];
            if (state.Slot == -1 || book.Slot(state.Slot) is not { Kind: not 2 } q)
            {
                line.Visible = state.Visible;
                continue;
            }
            bool hovered = line.GetGlobalRect().HasPoint(mouse);
            bool recent = (uint)(book.Now - 10) <= (uint)q.TextTick;
            Fill(runs, QuestLineText.Runs(q, style, state.TextAlpha, Locale.FetchMap), (string)line.GetMeta("font"));
            state.Update((float)delta, hovered, recent, style);
            line.Visible = state.Visible;
        }
    }

    // the runs as labels in the line's font, reused while their number stays
    static void Fill(HBoxContainer box, IReadOnlyList<(string Text, Color Colour)> runs, string font)
    {
        var labels = box.GetChildren().OfType<Label>().ToList();
        for (int i = labels.Count; i < runs.Count; i++)
        {
            var l = new Label
            {
                Name = $"run{i}", MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                VerticalAlignment = VerticalAlignment.Top, SizeFlagsVertical = SizeFlags.ShrinkBegin,
            };
            UiFonts.StyleLayout(l, font);
            box.AddChild(l);
            labels.Add(l);
        }
        for (int i = 0; i < labels.Count; i++)
        {
            labels[i].Visible = i < runs.Count;
            if (i >= runs.Count) continue;
            if (labels[i].Text != runs[i].Text) labels[i].Text = runs[i].Text;
            labels[i].SelfModulate = runs[i].Colour;
        }
    }
}
