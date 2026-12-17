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
/// What the layout leaves out keeps the constructor's value (<c>QuestInfo::ctor</c> S 00627ab0: opacity 0.4, delay 300).
/// The colours have no such value: [known] S 00627ab0 leaves +0x33c/+0x34c/+0x35c unset and
/// <c>QuestInfoPanel::LoadFromXml</c> S 00627c30 allocates the line through <c>operator new</c> S 006f2524 (malloc, not zeroed),
/// so the original's default is undefined heap memory (runtime-only). The remake's transparent zero is its own choice; the
/// shipped <c>l_quest</c> sets all three colours.
/// </summary>
public sealed record QuestLineStyle(Color Colour, Color Finished, Color Unfinished, float InactiveOpacity, int InactiveDelay)
{
    /// <summary>
    /// The style of a <c>quest</c> element (its template included).
    /// </summary>
    public static QuestLineStyle Read(UiElement e) => new(
        UiLayout.Colour(e.Attr("color")) ?? new Color(0, 0, 0, 0),
        UiLayout.Colour(e.Attr("finishedColor")) ?? new Color(0, 0, 0, 0),
        UiLayout.Colour(e.Attr("unfinishedColor")) ?? new Color(0, 0, 0, 0),
        e.Attr("inactiveOpacity") is { } o ? (float)CrtNumbers.Atof(o) : 0.4f,
        e.Attr("inactiveDelay") is { } d ? CrtNumbers.Atol(d) : 300);
    // [known] inactiveOpacity through GetAttrFloat S 006e7bd0 (_atof S 006f5820, stored as a float), inactiveDelay through
    // GetAttrInt S 006e7b20 (_atol): converted whenever the attribute is present, so a text that does not parse gives 0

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
    // an owned animation of the line (nUi::Animation, both kinds with kind tag 0): started by the first Object::Update after it
    // was added (Animation::Update S 004d1fc0 → Start S 004d2110: startTime = the frame clock), stopped (finished) once
    // elapsed >= duration, deleted by the next Object::Update
    sealed class Fade
    {
        public required bool Alpha;
        public required float From, To, Duration;
        public bool Running, Finished;
        public float Start;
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
    /// The line's owned animations (running, waiting for their start or finished and not yet deleted).
    /// </summary>
    public int Animations => fades.Count;

    /// <summary>
    /// <c>QuestInfo::SetQuestIndex</c> S 00627510: an unbound line that gets a slot is faded in (<c>Object::FadeIn</c> S 0049fea0
    /// with smooth = false → <c>nUi_FadeInObject</c> S 004c3d50) and its timer restarted; a bound line only takes the new slot.
    /// The fade-in looks up the line's first owned animation (<c>FindOwnedAnimation</c> S 004a1490 with kind 0, which both fade
    /// classes have): when that one has started and not finished it is stopped and the fade starts at the line's opacity,
    /// else at 0. The line is shown, its opacity set to the start, and a linear fade to 1 over 1 s appended.
    /// </summary>
    public void Bind(int slot, QuestLineStyle style)
    {
        if (Slot == -1 && slot != -1)
        {
            float from = 0f;
            if (fades.Count > 0 && fades[0] is { Finished: false, Running: true } first)
            {
                from = Opacity;
                first.Running = false;
                first.Finished = true;
            }
            Visible = true;
            Opacity = from;
            fades.Add(new Fade { Alpha = false, From = from, To = 1f, Duration = 1f });
            Timer = style.Delay;
        }
        Slot = slot;
    }

    /// <summary>
    /// <c>QuestInfoPanel::Update</c> S 00627650 for a line left over: hidden (vtbl+0x28) and unbound (the slot set to −1
    /// directly, without <see cref="Bind"/>).
    /// </summary>
    public void Unbind()
    {
        Visible = false;
        Slot = -1;
    }

    /// <summary>
    /// <c>nUi::Object::Update</c> S 004a3920, which <c>QuestInfo::Update</c> runs first on every frame the line is updated (bound
    /// or not): every finished animation is deleted, every other one steps (started on its first step, so its progress is 0
    /// there). <paramref name="now"/> is the frame clock in seconds (<c>Timer_GetTotalSeconds</c>).
    /// </summary>
    public void Step(float now)
    {
        for (int i = 0; i < fades.Count; i++)
        {
            var f = fades[i];
            if (f.Finished)
            {
                fades.RemoveAt(i--);
                continue;
            }
            // Animation::Update S 004d1fc0
            if (!f.Running && f.Duration > 0f)
            {
                f.Running = true;
                f.Start = now;
            }
            float elapsed = now - f.Start;
            if (f.Duration != 0f && f.Duration <= elapsed)
            {
                f.Running = false;
                f.Finished = true;
            }
            float t = Progress(f, now);
            // nMenu::AnimationAlphaFade::Update S 006278f0 (the line's alpha +0x37c) and nUi::AnimationAlphaFade::Update S 004d2220
            // with easing 0 (the opacity +0x140)
            float v = Lerp(f.From, f.To, t);
            if (f.Alpha) Alpha = Smootherstep(v);
            else Opacity = v;
        }
    }

    // Animation::GetProgress S 004d2020: (now - start) / duration, 1 once elapsed >= duration, 0 for no duration
    static float Progress(Fade f, float now)
    {
        if (f.Duration == 0f) return 0f;
        float elapsed = now - f.Start;
        if (f.Duration <= elapsed) return 1f;
        return elapsed / f.Duration;
    }

    /// <summary>
    /// The fades' step (S 006278f0 at 00627904: <c>(to − from) · t + from</c> on the x87, stored as a float).
    /// </summary>
    public static float Lerp(float from, float to, float t) => (float)(((double)to - from) * t + from);

    /// <summary>
    /// <c>nMenu::AnimationAlphaFade::Update</c> S 006278f0 (00627921-00627943): the stored, lerped value v becomes
    /// <c>((v·6 − 15)·v + 10)·v³</c> (doubles 6.0 @007e2ab0, 15.0 @007e2aa8, 10.0 @007e2508), stored as a float. So the line's
    /// fade to <c>inactiveOpacity</c> 0.4 ends at 0.31744, not at 0.4.
    /// </summary>
    public static float Smootherstep(float v)
    {
        double x = v;
        double a = (x * 6.0 - 15.0) * x + 10.0;
        return (float)(a * (x * x * x));
    }

    /// <summary>
    /// <see cref="Step"/> and then the body of <c>QuestInfo::Update</c> S 00627ee0 for a bound line whose quest is not idle
    /// (kind 2), after the text is set: the cursor over the line restarts the timer; a text changed within the last 10 ticks
    /// restarts it once it has run out (<c>ResetInactiveTimer</c> S 006274b0); without an owned animation the timer falls by
    /// the frame's time (<c>Timer_GetFrameDeltaSeconds</c>), and when it is above 0 an alpha other than 1 is faded from
    /// <c>inactiveOpacity</c> to 1, else an alpha of 1 is faded to <c>inactiveOpacity</c>, each over 1 s (the fade starts on the
    /// next frame's <see cref="Step"/>).
    /// </summary>
    /// <param name="now">the frame clock in seconds</param>
    /// <param name="delta">the frame's time in seconds</param>
    /// <param name="hovered">the cursor is over the line</param>
    /// <param name="textRecent">the quest's text changed within the last 10 ticks</param>
    /// <param name="style">the line's look</param>
    /// <param name="stepped"><see cref="Step"/> already ran this frame (the caller filled the text in between)</param>
    public void Update(float now, float delta, bool hovered, bool textRecent, QuestLineStyle style, bool stepped = false)
    {
        if (!stepped) Step(now);
        if (Slot == -1) return;
        if (hovered) Timer = style.Delay;
        if (textRecent && Timer <= 0f) Timer = style.Delay;
        if (fades.Count != 0) return;
        Timer -= delta;
        if (Timer > 0f)
        {
            if (Alpha != 1f) fades.Add(new Fade { Alpha = true, From = style.InactiveOpacity, To = 1f, Duration = 1f });
        }
        else if (Alpha == 1f) fades.Add(new Fade { Alpha = true, From = 1f, To = style.InactiveOpacity, Duration = 1f });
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
    readonly List<Line> lines = new();

    /// <summary>
    /// A line's nodes and what it shows: the runs are made again only when its quest, its text alpha or the language changed
    /// since the last frame, so a line that stands still costs no garbage.
    /// </summary>
    sealed class Line(Control node, HBoxContainer runs, QuestLineStyle style, string font)
    {
        public Control Node { get; } = node;
        public HBoxContainer Runs { get; } = runs;
        public QuestLineState State { get; } = new();
        public QuestLineStyle Style { get; } = style;
        public string Font { get; } = font;
        public List<Label> Labels { get; } = new();
        public QuestChanged? Shown;
        public float ShownAlpha = float.NaN;
        public TextService? ShownLocale;
    }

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
                lines.Add(new Line(line, runs, QuestLineStyle.Read(q), text.Attr("font") ?? q.Attr("font") ?? UiFonts.DefaultLayoutFont));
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
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (paused() || !IsVisibleInTree()) return;
        // QuestInfoPanel::Update S 00627650: Object::Update first, which updates the lines (QuestInfo::Update S 00627ee0: the
        // line's animations step, then a bound line's text and timer), then the binding in start order; the rest is hidden
        float now = (float)(Time.GetTicksUsec() / 1e6);
        var mouse = GetGlobalMousePosition();
        foreach (var line in lines)
        {
            var state = line.State;
            state.Step(now);
            if (state.Slot == -1 || book.Slot(state.Slot) is not { Kind: not 2 } q) continue;
            bool hovered = line.Node.GetGlobalRect().HasPoint(mouse);
            bool recent = (uint)(book.Now - 10) <= (uint)q.TextTick;
            Fill(line, q);
            state.Update(now, (float)delta, hovered, recent, line.Style, stepped: true);
        }
        var bound = book.Lines();
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var state = line.State;
            if (i < bound.Count) state.Bind(bound[i].Slot, line.Style);
            else if (state.Slot != -1 || line.Node.Visible) state.Unbind();
            line.Node.Visible = state.Visible;
        }
    }

    // the runs as labels in the line's font, reused while their number stays; made again only when the quest, the text alpha or
    // the language changed
    static void Fill(Line line, QuestChanged q)
    {
        float alpha = line.State.TextAlpha;
        var locale = Locale.Current;
        if (ReferenceEquals(q, line.Shown) && alpha == line.ShownAlpha && ReferenceEquals(locale, line.ShownLocale)) return;
        line.Shown = q;
        line.ShownAlpha = alpha;
        line.ShownLocale = locale;
        var runs = QuestLineText.Runs(q, line.Style, alpha, Locale.FetchMap);
        var labels = line.Labels;
        for (int i = labels.Count; i < runs.Count; i++)
        {
            var l = new Label
            {
                Name = $"run{i}", MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                VerticalAlignment = VerticalAlignment.Top, SizeFlagsVertical = SizeFlags.ShrinkBegin,
            };
            UiFonts.StyleLayout(l, line.Font);
            line.Runs.AddChild(l);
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
