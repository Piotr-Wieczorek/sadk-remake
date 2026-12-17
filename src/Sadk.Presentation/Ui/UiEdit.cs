using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// An edit field of a layout (<c>controltype="editex"</c>, <c>nUi::EditEx</c>; ui-toolkit.md §3.7), single-line:
/// <list type="bullet">
/// <item><description>Look (<c>EditEx::Create</c> S 0049e4a0, <c>LoadFromXml</c> S 0049ebd0, <c>Draw</c> S 0049ad00): the sprite
/// <c>ui_menus</c> at <c>mapping</c> (default 79 799 241 18, ctor S 0049d720; a <c>&lt;shape texture&gt;</c> replaces the
/// texture) stretched over the widget, <c>mapping_cursorover</c> while hovered and <c>mapping_cursoroverandpressed</c> while the
/// left button is held on it (both default to <c>mapping</c>; <c>EditEx::Update</c> S 0049a090 picks them by the mouse state
/// <c>+0xf8</c>: 0 normal, 1 hovered, 2 pressed by <c>Object::OnMouseButton0Down</c> S 004a0020, not by the keyboard focus); the text in the layout's <c>font</c> (default <c>Body_Arial</c>), left in the
/// text area inside <c>padding</c> (left top right bottom, default 4 1 4 2), clipped to it, scrolled sideways to keep the caret
/// in it (<c>ScrollToCursor</c> S 0049af70); <c>isPassword</c> draws a <c>*</c> per character; the selection a white
/// rectangle at alpha 0.33; the caret a 1-pixel line of the line's height, ARGB 0xff0000ff, while the caret timer (frame
/// time in ms, modulo 1000, reset by the focus; S 0049a090) is below 501, only with the focus and not <c>readOnly</c>.</description></item>
/// <item><description>Focus (S 00498c60, <c>OnMouseButton0Down</c> S 0049b7b0): a left press while hovered focuses it; a press in
/// the text area puts the caret at the click (<see cref="CursorFromPixel"/>, <c>SetCursorFromPixel</c> S 00499cd0) with the
/// selection 0. Without Shift no anchor stays (it ends at −1), so a plain press and drag selects nothing and the release only
/// moves the caret; with Shift the old caret is the anchor, a move over the text area sets caret and selection = caret −
/// anchor (<c>UpdateMouseSelection</c> S 0049a3a0), and so does the release, which then clears the anchor
/// (<c>OnMouseButton0Up</c> S 0049b9b0; a release outside the text area only clears it). A double click selects the word
/// (<c>OnDoubleClick</c> S 0049bae0). A read-only field takes the focus but no keys.</description></item>
/// <item><description>Characters (<c>HandleChar</c> S 0049f100): a printable character missing from a non-empty
/// <c>allowedChars</c> is swallowed, so is one at <c>maxLength</c> with nothing selected; else it replaces the selection.
/// Ctrl+A selects all, Ctrl+C copies the selection (without one the whole line), Ctrl+X cuts it (without one the whole line),
/// Ctrl+V pastes, cut to the room under <c>maxLength</c> (the selection counted), not filtered. Enter and Tab are not
/// handled, so the panel's <c>hotkey="13"</c> button fires.</description></item>
/// <item><description>Keys (<c>HandleKey</c> S 0049f530, <c>MoveCursor</c> S 0049bc40): Backspace and Delete remove the
/// selection, else a character (Ctrl+Backspace first jumps to the previous word boundary); Left and Right move by a
/// character (Ctrl: by a word boundary, S 00498fd0 / S 00499030), Home and End to the ends, Shift extends the selection,
/// else it is dropped; Up and Down only drop it on a single line; Esc releases the focus and, with <c>clearonesc</c>,
/// empties the field; Tab moves the focus to the next (Shift: previous) edit field among its siblings, wrapping round, when
/// there are two or more (S 0049c6f0).</description></item>
/// </list>
/// The text and its rules are the original's per character; the remake takes Unicode where the original took one ANSI byte
/// per character.
/// </summary>
public sealed partial class UiEdit : Control, IUiWidget
{
    /// <summary>
    /// The caret's colour (ARGB 0xff0000ff, S 0049ad00).
    /// </summary>
    public static Color CaretColour => new(0f, 0f, 1f, 1f);

    /// <summary>
    /// The selection's colour (white at 0.33, <c>DrawLine</c> S 0049a750).
    /// </summary>
    public static Color SelectionColour => new(1f, 1f, 1f, 0.33f);

    readonly Control area = new() { Name = "TextArea", ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
    readonly Label label = new() { Name = "Text", MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
    TextureRect? sprite;
    AtlasTexture? normal, over, focused;
    Rect2 padding = new(4, 1, 4, 2);
    string text = "", allowed = "";
    int caret, selection, maxLength = -1, scrollX, caretTimer = 1000;
    bool password, readOnly, clearOnEsc, skipRelease, hovered, pressed;

    /// <summary>
    /// The field's text.
    /// </summary>
    public string Text
    {
        get => text;
        set => SetText(value);
    }

    /// <summary>
    /// The caret's character index.
    /// </summary>
    public int Caret => caret;

    /// <summary>
    /// The selection's signed length: caret − anchor (0: none).
    /// </summary>
    public int SelectionLength => selection;

    /// <summary>
    /// The longest text typing reaches (−1: no limit).
    /// </summary>
    public int MaxLength => maxLength;

    /// <summary>
    /// The text changed.
    /// </summary>
    public event Action<string>? TextChanged;

    public void Setup(UiBuilder ui, UiElement e)
    {
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.Click;
        // the sprite: EditEx::Create binds ui_menus and the mapping; a <shape texture> of the layout replaces the texture
        string texture = e.Child("shape").Attr("texture") ?? "ui_menus";
        string mapping = e.Attr("mapping") ?? "79 799 241 18";
        normal = ui.Picture(texture, mapping);
        over = ui.Picture(texture, e.Attr("mapping_cursorover") ?? mapping);
        focused = ui.Picture(texture, e.Attr("mapping_cursoroverandpressed") ?? mapping);
        if (normal is not null)
        {
            sprite = new TextureRect { Name = "Shape", Texture = normal, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore };
            sprite.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(sprite);
        }
        if (UiLayout.Numbers(e.Attr("padding")) is { Length: 4 } p) padding = new Rect2(p[0], p[1], p[2], p[3]);
        password = e.Bool("isPassword", false);
        readOnly = e.Bool("readOnly", false);
        clearOnEsc = e.Bool("clearonesc", false);
        allowed = e.Attr("allowedChars") ?? "";
        if (e.Attr("maxLength") is not null) maxLength = e.Int("maxLength", -1) is var m && m >= 1 ? m : -1;
        // [TODO] S 0049ebd0: multiline, breakonedge (word wrap) and the VScroll slider are not built (single-line only)
        // [TODO] S 0049ebd0: autohide (shown only while focused) is not built
        UiFonts.StyleLayout(label, e.Attr("font"));
        area.Position = padding.Position;
        area.Size = new Vector2(Math.Max(0, Size.X - padding.Position.X - padding.Size.X), Math.Max(0, Size.Y - padding.Position.Y - padding.Size.Y));
        AddChild(area);
        area.AddChild(label);
        area.Draw += DrawMarks;
        if (e.Attr("text") is { } initial) SetText(initial.StartsWith('!') ? TranslationServer.Translate(initial).ToString() : initial);
        MouseEntered += () => { hovered = true; Look(); };
        MouseExited += () => { hovered = false; Look(); };
        FocusEntered += () => { caretTimer = 0; Look(); };
        FocusExited += () => { caretTimer = 1000; Look(); };
        Layout();
    }

    void Look()
    {
        if (sprite is null) return;
        // EditEx::Update S 0049a090: by the mouse state (+0xf8), not the keyboard focus
        sprite.Texture = pressed ? focused : hovered ? over : normal;
    }

    /// <summary>
    /// Sets the text (the caret, the scroll and the selection reset, <c>SetText</c>).
    /// </summary>
    public void SetText(string value)
    {
        text = value ?? "";
        caret = 0;
        selection = 0;
        scrollX = 0;
        Changed();
    }

    string Shown => password ? new string('*', text.Length) : text;

    float X(int index)
    {
        var font = label.GetThemeFont("font");
        int size = label.GetThemeFontSize("font_size");
        return font is null || index <= 0 ? 0f : font.GetStringSize(Shown[..Math.Min(index, text.Length)], HorizontalAlignment.Left, -1, size).X;
    }

    float AreaWidth => area.Size.X;

    // ScrollToCursor S 0049af70: the caret left of the area scrolls to it (at the end of the text to the text's width less
    // the area's, plus 1); past the area's right edge so that it stands at the right edge; an empty line scrolls to 0
    void ScrollToCaret()
    {
        float width = X(text.Length), caretX = X(caret), rel = caretX - scrollX;
        if (rel >= 0 && rel < AreaWidth) return;
        if (width == 0) scrollX = 0;
        else if (caret == text.Length) scrollX = Math.Max(0, (int)(width - AreaWidth) + 1);
        else scrollX = rel < 0 ? (int)caretX : Math.Max(0, (int)(caretX - AreaWidth) + 1);
    }

    void Changed()
    {
        Layout();
        TextChanged?.Invoke(text);
    }

    void Layout()
    {
        label.Text = Shown;
        label.Position = new Vector2(-scrollX, 0);
        label.Size = new Vector2(Math.Max(AreaWidth, X(text.Length) + 2), area.Size.Y);
        area.QueueRedraw();
    }

    void DrawMarks()
    {
        var font = label.GetThemeFont("font");
        float height = font?.GetHeight(label.GetThemeFontSize("font_size")) ?? area.Size.Y;
        if (selection != 0)
        {
            int a = Math.Min(caret, caret - selection), b = Math.Max(caret, caret - selection);
            area.DrawRect(new Rect2(X(a) - scrollX, 0, X(b) - X(a), height), SelectionColour);
        }
        if (HasFocus() && !readOnly && caretTimer < 501)
        {
            float x = X(caret) - scrollX;
            area.DrawLine(new Vector2(x, 0), new Vector2(x, height), CaretColour, 1f);
        }
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // Update S 0049a090: the caret timer runs with the focus, modulo 1000 ms; without it, 1000
        int before = caretTimer;
        caretTimer = HasFocus() ? (caretTimer + (int)(delta * 1000)) % 1000 : 1000;
        if ((before < 501) != (caretTimer < 501)) area.QueueRedraw();
    }

    void SetCaret(int index, bool extend)
    {
        int old = caret;
        caret = Math.Clamp(index, 0, text.Length);
        // MoveCursor S 0049bc40: with Shift the anchor (caret − selection) stays, else the selection goes
        selection = extend ? selection - old + caret : 0;
        ScrollToCaret();
        Layout();
    }

    void DeleteSelection()
    {
        int a = Math.Min(caret, caret - selection), b = Math.Max(caret, caret - selection);
        text = text.Remove(a, b - a);
        caret = a;
        selection = 0;
        ScrollToCaret();
        Changed();
    }

    void Insert(string s)
    {
        if (selection != 0) DeleteSelection();
        text = text.Insert(caret, s);
        caret += s.Length;
        ScrollToCaret();
        Changed();
    }

    /// <summary>
    /// A typed character (<c>HandleChar</c> S 0049f100 for a printable one): swallowed when a non-empty <c>allowedChars</c>
    /// lacks it or the text is at <c>maxLength</c> with nothing selected, else inserted.
    /// </summary>
    public void Type(char c)
    {
        if (readOnly || c < 0x20) return;
        if (allowed.Length > 0 && allowed.IndexOf(c) < 0) return;
        if (maxLength > 0 && text.Length == maxLength && selection == 0) return;
        Insert(c.ToString());
    }

    /// <summary>
    /// Ctrl+V (S 0049f100): the clipboard's text inserted, cut to <c>maxLength</c> − length + |selection| characters.
    /// </summary>
    public void Paste(string clip)
    {
        if (readOnly) return;
        if (maxLength > 0)
        {
            int room = Math.Abs(selection) + maxLength - text.Length;
            if (room < 1) return;
            if (room < clip.Length) clip = clip[..room];
        }
        Insert(clip);
    }

    string Selected => selection == 0 ? text : text.Substring(Math.Min(caret, caret - selection), Math.Abs(selection));

    bool ControlCode(Godot.Key key)
    {
        switch (key)
        {
            case Godot.Key.A:
                // select all: the caret to the end, the selection back to the start
                caret = text.Length;
                selection = text.Length;
                ScrollToCaret();
                Layout();
                return true;
            case Godot.Key.C:
                DisplayServer.ClipboardSet(Selected);
                return true;
            case Godot.Key.X:
                DisplayServer.ClipboardSet(Selected);
                // without a selection the whole (single) line is cut
                if (selection == 0) SetText("");
                else DeleteSelection();
                return true;
            case Godot.Key.V:
                Paste(DisplayServer.ClipboardGet());
                return true;
        }
        return false;
    }

    /// <summary>
    /// A key going down while the field has the focus; true when it was handled.
    /// </summary>
    public bool HandleKey(InputEventKey k)
    {
        if (!HasFocus() || readOnly) return false;
        bool shift = k.ShiftPressed, ctrl = k.CtrlPressed && !k.AltPressed;
        switch (k.Keycode)
        {
            case Godot.Key.Backspace:
                if (selection != 0) DeleteSelection();
                else if (caret > 0)
                {
                    SetCaret(ctrl ? PreviousWordBoundary(text, caret) : caret - 1, false);
                    DeleteAt();
                }
                return true;
            case Godot.Key.Delete:
                if (selection != 0) DeleteSelection();
                else DeleteAt();
                return true;
            case Godot.Key.Left:
                SetCaret(ctrl ? PreviousWordBoundary(text, caret) : caret - 1, shift);
                return true;
            case Godot.Key.Right:
                SetCaret(ctrl ? NextWordBoundary(text, caret) : caret + 1, shift);
                return true;
            case Godot.Key.Home:
                SetCaret(0, shift);
                return true;
            case Godot.Key.End:
                SetCaret(text.Length, shift);
                return true;
            case Godot.Key.Up:
            case Godot.Key.Down:
                // one line: the caret does not move, the selection goes
                selection = 0;
                Layout();
                return true;
            case Godot.Key.Escape:
                ReleaseFocus();
                if (clearOnEsc) SetText("");
                return true;
            case Godot.Key.Tab:
                FocusSibling(shift ? -1 : 1);
                return true;
            case Godot.Key.Enter:
            case Godot.Key.KpEnter:
                return false;
        }
        // WM_CHAR: with Ctrl a letter arrives as a control code, of which only A, C, V and X are handled
        if (ctrl) return ControlCode(k.Keycode);
        if (k.Unicode >= 0x20)
        {
            Type((char)k.Unicode);
            return true;
        }
        return false;
    }

    void DeleteAt()
    {
        if (caret >= text.Length) return;
        text = text.Remove(caret, 1);
        ScrollToCaret();
        Changed();
    }

    void FocusSibling(int step)
    {
        if (GetParent() is not { } parent) return;
        var edits = parent.GetChildren().OfType<UiEdit>().Where(x => x.IsVisibleInTree()).ToList();
        if (edits.Count < 2) return;
        int i = edits.IndexOf(this);
        edits[((i + step) % edits.Count + edits.Count) % edits.Count].GrabFocus();
    }

    // the caret column of a point of the widget (SetCursorFromPixel S 00499cd0); null leaves the caret where it is
    int? IndexAt(Vector2 local)
    {
        var font = label.GetThemeFont("font");
        int lineHeight = (int)(font?.GetHeight(label.GetThemeFontSize("font_size")) ?? area.Size.Y);
        var bounds = new int[text.Length + 1];
        for (int i = 0; i <= text.Length; i++) bounds[i] = (int)X(i);
        return CursorFromPixel((int)(local.X - padding.Position.X), (int)(local.Y - padding.Position.Y), (int)Size.X, (int)Size.Y,
            lineHeight, scrollX, bounds);
    }

    /// <summary>
    /// <c>EditEx::SetCursorFromPixel</c> S 00499cd0 for the single line: <paramref name="x"/>, <paramref name="y"/> in the text
    /// area (truncated); null (no change) when either is negative or the point lies at or past the widget's width or height;
    /// column 0 when no line holds <paramref name="y"/>; else with <c>textX = x + scrollX</c>: 0 below 1, the character count at
    /// or past the line's width, else the glyph whose <c>[x, x + advance)</c> holds it, plus 1 when
    /// <c>textX − advance/2 − glyph.x ≥ 0</c> (a click on the half rounds right), the count when no glyph holds it.
    /// </summary>
    /// <param name="x">the point's x in the text area, pixels</param>
    /// <param name="y">the point's y in the text area, pixels</param>
    /// <param name="width">the widget's width</param>
    /// <param name="height">the widget's height</param>
    /// <param name="lineHeight">the line's height (the font's, +0x2404)</param>
    /// <param name="scrollX">the sideways scroll</param>
    /// <param name="bounds">the glyph boundaries: glyph <c>i</c> spans <c>bounds[i]</c> .. <c>bounds[i + 1]</c></param>
    public static int? CursorFromPixel(int x, int y, int width, int height, int lineHeight, int scrollX, IReadOnlyList<int> bounds)
    {
        if (x < 0 || y < 0 || width <= x || height <= y) return null;
        int count = bounds.Count - 1;
        if (y >= lineHeight) return 0;
        int textX = x + scrollX;
        if (textX < 1) return 0;
        if (textX >= bounds[count]) return count;
        for (int i = 0; i < count; i++)
        {
            int gx = bounds[i], adv = bounds[i + 1] - bounds[i];
            if (gx <= textX && textX < gx + adv) return (textX - adv / 2) - gx >= 0 ? i + 1 : i;
        }
        return count;
    }

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: true } dc:
                {
                    // OnDoubleClick S 0049bae0: the word around the click selected, the next release ignored
                    int at = IndexAt(dc.Position) ?? caret;
                    int start = WordStart(text, at, -1), end = WordEnd(text, at, 1);
                    caret = end;
                    selection = end - start;
                    skipRelease = true;
                    dragAnchor = -1;
                    ScrollToCaret();
                    Layout();
                    AcceptEvent();
                    break;
                }
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } press:
                {
                    // OnMouseButton0Down S 0049b7b0: the focus taken, and the click sound when it moved here
                    bool focusChanged = !HasFocus();
                    GrabFocus();
                    if (focusChanged) Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click);
                    pressed = true;
                    Look();
                    if (InTextArea(press.Position))
                    {
                        // a press in the text area: Shift keeps the old caret as the anchor, else none stays; the selection 0
                        int old = caret;
                        caret = IndexAt(press.Position) ?? caret;
                        dragAnchor = press.ShiftPressed ? old : -1;
                        selection = 0;
                        ScrollToCaret();
                        Layout();
                    }
                    AcceptEvent();
                    break;
                }
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } release:
                pressed = false;
                Look();
                if (skipRelease) skipRelease = false;
                else if (InTextArea(release.Position))
                {
                    // OnMouseButton0Up S 0049b9b0: the caret to the release point, the selection from the anchor, which is cleared
                    caret = IndexAt(release.Position) ?? caret;
                    ScrollToCaret();
                    if (dragAnchor != -1) selection = caret - dragAnchor;
                    dragAnchor = -1;
                }
                else dragAnchor = -1;
                Layout();
                AcceptEvent();
                break;
            case InputEventMouseMotion motion when InTextArea(motion.Position):
                // UpdateMouseSelection S 0049a3a0: only with an anchor (a Shift press)
                if (dragAnchor == -1) break;
                caret = IndexAt(motion.Position) ?? caret;
                selection = caret - dragAnchor;
                ScrollToCaret();
                Layout();
                AcceptEvent();
                break;
            case InputEventKey { Pressed: true } key:
                if (HandleKey(key)) AcceptEvent();
                break;
            case InputEventKey { Pressed: false } up when HasFocus() && !readOnly && Handles(up):
                // the key-up of a handled key is taken too (S 0049fba0)
                AcceptEvent();
                break;
        }
    }

    int dragAnchor = -1;

    bool InTextArea(Vector2 local) => new Rect2(padding.Position, area.Size).HasPoint(local);

    static bool Handles(InputEventKey k) => k.Keycode is not (Godot.Key.Enter or Godot.Key.KpEnter) && (k.Unicode >= 0x20 || k.Keycode is
        Godot.Key.Backspace or Godot.Key.Delete or Godot.Key.Left or Godot.Key.Right or Godot.Key.Up or Godot.Key.Down or
        Godot.Key.Home or Godot.Key.End or Godot.Key.Escape or Godot.Key.Tab);

    // ── the original's word boundaries (UiText_*, S 004985e0, S 00498760) ───────────────────────────────────────────

    /// <summary>
    /// <c>UiText_ClassifyChar</c>: 0 space (the C locale's <c>isspace</c>: space, tab, vertical tab, form feed), 1 line break,
    /// 2 word (letters, digits, <c>_</c>, every character from 0x80), 3 other.
    /// </summary>
    public static int Class(char c) => c is '\r' or '\n' ? 1 : c is ' ' or '\t' or '\v' or '\f' ? 0
        : c >= 0x80 || char.IsAsciiLetterOrDigit(c) || c == '_' ? 2 : 3;

    /// <summary>
    /// <c>UiText_MoveToWordStart</c> S 004985e0: backwards over spaces then over one class; forwards over the class at
    /// <paramref name="pos"/> then over spaces (a line break stops both).
    /// </summary>
    public static int WordStart(string t, int pos, int dir)
    {
        int len = t.Length;
        if (len < pos) return len;
        if (dir < 0)
        {
            if (pos <= 0) return pos;
            while (pos > 0 && Class(t[pos - 1]) == 0) pos--;
            if (pos <= 0) return pos;
            int c = Class(t[pos - 1]);
            while (pos > 0 && Class(t[pos - 1]) == c) pos--;
            return pos;
        }
        if (pos >= len) return pos;
        int first = Class(t[pos]);
        while (pos < len && Class(t[pos]) == first) pos++;
        while (pos < len && Class(t[pos]) == 0) pos++;
        return pos;
    }

    /// <summary>
    /// <c>UiText_MoveToWordEnd</c> S 00498760: backwards over one class (not spaces) then over spaces; forwards over spaces
    /// then over one class (a line break stops both).
    /// </summary>
    public static int WordEnd(string t, int pos, int dir)
    {
        int len = t.Length;
        if (dir < 0)
        {
            if (pos <= 0) return pos;
            int c = Class(t[pos - 1]);
            if (c != 0)
                while (pos > 0 && Class(t[pos - 1]) == c) pos--;
            while (pos > 0 && Class(t[pos - 1]) == 0) pos--;
            return pos;
        }
        if (pos >= len) return pos;
        while (pos < len && Class(t[pos]) == 0) pos++;
        if (pos >= len) return pos;
        int first = Class(t[pos]);
        while (pos < len && Class(t[pos]) == first) pos++;
        return pos;
    }

    /// <summary>
    /// <c>UiText_FindPrevWordBoundary</c> S 00498fd0: the larger of the previous word start and end.
    /// </summary>
    public static int PreviousWordBoundary(string t, int pos) =>
        pos < 1 || t.Length == 0 ? 0 : Math.Max(WordStart(t, pos, -1), WordEnd(t, pos, -1));

    /// <summary>
    /// <c>UiText_FindNextWordBoundary</c> S 00499030: the smaller of the next word start and end.
    /// </summary>
    public static int NextWordBoundary(string t, int pos) =>
        pos < 0 ? 0 : pos >= t.Length ? t.Length : Math.Min(WordStart(t, pos, 1), WordEnd(t, pos, 1));
}
