using Godot;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// The buttons a message box shows (<c>EMessageBoxMode</c>, the layout's <c>type</c>; <c>MessageBox2::SetupButtons</c>
/// S 0062c610).
/// </summary>
public enum UiMessageBoxMode
{
    YesNoCancel = 0,
    YesNo = 1,
    AbortRetryIgnore = 2,
    Abort = 3,
    Ok = 4,
    OkCancel = 5,
    RetryAbort = 6,
}

/// <summary>
/// A message box's answer (<c>EMessageBoxResult</c>, <c>MessageBox2 +0x2ac</c>): <see cref="None"/> from <c>Show</c> until a
/// button is clicked.
/// </summary>
public enum UiMessageBoxResult
{
    None = -1,
    YesOrOk = 0,
    No = 1,
    Cancel = 2,
    Abort = 3,
    Retry = 4,
    Ignore = 5,
}

/// <summary>
/// The message box's rules (<c>nMenu::MessageBox2</c>, read in the binary).
/// </summary>
public static class UiMessageBoxRules
{
    /// <summary>
    /// The template of the game's message boxes (<c>templates.xml &lt;messagebox&gt;</c>; the action panel's
    /// <c>&lt;messagebox template="messagebox"&gt;</c> of <c>menuingame.xml</c>).
    /// </summary>
    public const string Template = "messagebox";

    /// <summary>
    /// The fades when the layout gives no <c>fadeInTime</c> / <c>fadeOutTime</c> (<c>MessageBox2::ctor</c> S 0062ce80: 0.2).
    /// </summary>
    public const float DefaultFade = 0.2f;

    /// <summary>
    /// Each mode's buttons, left to right: the caption (a text key) and the hotkey (<see cref="Key.Enter"/>,
    /// <see cref="Key.Escape"/>, <see cref="Key.I"/>; <see cref="Key.None"/> none). S 0062c610: YesNoCancel Enter / none / Esc,
    /// YesNo Enter / Esc, AbortRetryIgnore Esc / Enter / i, Abort Enter, OK Enter, OKCancel Enter / Esc, RetryAbort Enter / Esc.
    /// </summary>
    public static (string Caption, Key Hotkey)[] Buttons(UiMessageBoxMode mode) => mode switch
    {
        UiMessageBoxMode.YesNoCancel => new[] { ("!Yes", Key.Enter), ("!No", Key.None), ("!Cancel", Key.Escape) },
        UiMessageBoxMode.YesNo => new[] { ("!Yes", Key.Enter), ("!No", Key.Escape) },
        UiMessageBoxMode.AbortRetryIgnore => new[] { ("!Abort", Key.Escape), ("!Retry", Key.Enter), ("!Ignore", Key.I) },
        UiMessageBoxMode.Abort => new[] { ("!Abort", Key.Enter) },
        UiMessageBoxMode.Ok => new[] { ("!OK", Key.Enter) },
        UiMessageBoxMode.OkCancel => new[] { ("!OK", Key.Enter), ("!Cancel", Key.Escape) },
        UiMessageBoxMode.RetryAbort => new[] { ("!Retry", Key.Enter), ("!Abort", Key.Escape) },
        _ => Array.Empty<(string, Key)>(),
    };

    /// <summary>
    /// The answer of a mode's button (<c>MessageBox2::GetClickedResult</c> S 0062c150): YesNoCancel yes / no / cancel, YesNo
    /// yes / no, AbortRetryIgnore abort / retry / ignore, Abort abort, OK ok, OKCancel ok / cancel, RetryAbort retry / abort.
    /// </summary>
    public static UiMessageBoxResult Result(UiMessageBoxMode mode, int button) => (mode, button) switch
    {
        (UiMessageBoxMode.YesNoCancel or UiMessageBoxMode.YesNo or UiMessageBoxMode.Ok or UiMessageBoxMode.OkCancel, 0) => UiMessageBoxResult.YesOrOk,
        (UiMessageBoxMode.YesNoCancel or UiMessageBoxMode.YesNo, 1) => UiMessageBoxResult.No,
        (UiMessageBoxMode.YesNoCancel, 2) or (UiMessageBoxMode.OkCancel, 1) => UiMessageBoxResult.Cancel,
        (UiMessageBoxMode.AbortRetryIgnore or UiMessageBoxMode.Abort, 0) or (UiMessageBoxMode.RetryAbort, 1) => UiMessageBoxResult.Abort,
        (UiMessageBoxMode.AbortRetryIgnore, 1) or (UiMessageBoxMode.RetryAbort, 0) => UiMessageBoxResult.Retry,
        (UiMessageBoxMode.AbortRetryIgnore, 2) => UiMessageBoxResult.Ignore,
        _ => UiMessageBoxResult.None,
    };

    /// <summary>
    /// The left edges of <paramref name="count"/> buttons of width <paramref name="width"/>, centred on the button container
    /// with <paramref name="spread"/> pixels between them (S 0062c610: the first at <c>(−w·n − (n − 1)·spread) / 2</c>, each next
    /// <c>w + spread</c> further).
    /// </summary>
    public static float[] ButtonX(int count, float width, float spread)
    {
        var x = new float[count];
        float cur = (-width * count - (count - 1) * spread) * 0.5f;
        for (int i = 0; i < count; i++)
        {
            x[i] = cur;
            cur += width + spread;
        }
        return x;
    }
}

/// <summary>
/// A message box (<c>nMenu::MessageBox2</c>, ingame-ui.md; read in the binary): a picture with a title, a text and up to three
/// buttons, built from a layout element of the <c>messagebox</c> template (<c>LoadFromXml</c> S 0062cd50): its deployment
/// (the shipped box 400 × 200, centred on its parent), its nine-slice <c>shape</c>, the attributes <c>fadeInTime</c>,
/// <c>fadeOutTime</c>, <c>type</c> (the mode) and <c>buttonspread</c>, the members <c>title</c> and <c>text</c> (labels; the
/// shipped ones <c>Head_Garamond</c> centred at y 46 and <c>Body_Arial</c> wrapped at 320 from (40, 98)), <c>button</c> (the
/// buttons' template, <c>NormalDialog_BigButton</c> at 110 × 32) and <c>buttoncontainer</c> (the row's centre; the shipped one
/// 64 px above the bottom). The buttons get their captions and hotkeys by mode and stand side by side centred on the
/// container (<see cref="UiMessageBoxRules"/>).
/// <para>
/// <see cref="Open"/> (<c>Show</c> S 0062c0d0) clears the result, fades the box in and, with the smart cursor on, puts the mouse
/// on the first button (<c>Cursor::WarpToWidgetCenterIfEnabled</c>). A button or its hotkey answers (<c>OnButtonClicked</c>
/// S 0062c290): the box fades out over <c>fadeOutTime</c>, <see cref="Result"/> is the button's answer by mode
/// (<see cref="UiMessageBoxRules.Result"/>) and the listeners hear it (<see cref="Answered"/>). The game creates the action panel's box under
/// the panel's parent, the HUD root (<c>ActionButtonPanel::Create</c> S 005f06ca), so it stands centred on the screen.
/// </para>
/// </summary>
public sealed partial class UiMessageBox : Control
{
    readonly UiBuilder ui = null!;
    readonly UiElement layout = null!;
    readonly Control container = null!;
    readonly List<UiButton> buttons = new();
    readonly List<Key> hotkeys = new();
    readonly float fadeIn = UiMessageBoxRules.DefaultFade, fadeOut = UiMessageBoxRules.DefaultFade, spread;
    Label? title, text;
    Tween? fade;

    public UiMessageBox() { }

    /// <param name="ui">the builder (with <c>templates.xml</c>)</param>
    /// <param name="layout">the box's element with its templates applied (<see cref="UiTemplates.Element"/>, or
    /// <see cref="UiTemplates.Template"/> of <see cref="UiMessageBoxRules.Template"/>)</param>
    public UiMessageBox(UiBuilder ui, UiElement layout)
    {
        this.ui = ui;
        this.layout = layout;
        Name = "MessageBox";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        fadeIn = layout.Float("fadeInTime", UiMessageBoxRules.DefaultFade);
        fadeOut = layout.Float("fadeOutTime", UiMessageBoxRules.DefaultFade);
        // buttonspread is read as pixels (nUi_PixelsToRelativeX)
        spread = layout.Int("buttonspread", 0);
        Mode = (UiMessageBoxMode)layout.Int("type", (int)UiMessageBoxMode.YesNoCancel);
        Size = layout.Rect(ui.Screen, ui.Screen).Size;
        ui.Shape(this, layout.Child("shape"), layout);
        title = (ui.Build(layout.Child("title"), this, Size, "label") as UiNode)?.Label;
        text = (ui.Build(layout.Child("text"), this, Size, "label") as UiNode)?.Label;
        container = ui.Build(layout.Child("buttoncontainer"), this, Size, "container");
        SetMode(Mode);
    }

    /// <summary>
    /// The mode whose buttons show.
    /// </summary>
    public UiMessageBoxMode Mode { get; private set; }

    /// <summary>
    /// The answer (<c>result</c>, <see cref="UiMessageBoxResult.None"/> from <see cref="Open"/> until a button is clicked).
    /// </summary>
    public UiMessageBoxResult Result { get; private set; } = UiMessageBoxResult.None;

    /// <summary>
    /// The buttons shown, left to right.
    /// </summary>
    public IReadOnlyList<UiButton> Buttons => buttons;

    /// <summary>
    /// A button was pressed: the answer (the listeners' <c>OnResult</c>).
    /// </summary>
    public event Action<UiMessageBoxResult>? Answered;

    /// <summary>
    /// The title (<c>SetTitle</c>; a text key is translated).
    /// </summary>
    public string Title
    {
        get => title?.Text ?? "";
        set { if (title is not null) title.Text = value; }
    }

    /// <summary>
    /// The text (<c>SetText</c>; a text key is translated).
    /// </summary>
    public string Text
    {
        get => text?.Text ?? "";
        set { if (text is not null) text.Text = value; }
    }

    /// <summary>
    /// <c>SetupButtons</c> S 0062c610: the mode's buttons from the <c>button</c> template, captioned, with their hotkeys, centred
    /// on the container.
    /// </summary>
    public void SetMode(UiMessageBoxMode mode)
    {
        Mode = mode;
        foreach (var b in buttons) b.QueueFree();
        buttons.Clear();
        hotkeys.Clear();
        var specs = UiMessageBoxRules.Buttons(mode);
        var template = layout.Child("button");
        var size = template.Rect(Size, ui.Screen).Size;
        var x = UiMessageBoxRules.ButtonX(specs.Length, size.X, spread);
        for (int i = 0; i < specs.Length; i++)
        {
            int index = i;
            if (ui.Build(template, container, Vector2.Zero, "button") is not UiButton b) continue;
            b.Name = $"button{i}";
            b.Visible = true;
            b.Position = new Vector2(x[i], b.Position.Y);
            if (b.Label is { } caption) caption.Text = specs[i].Caption;
            b.Pressed += () => Answer(index);
            buttons.Add(b);
            hotkeys.Add(specs[i].Hotkey);
        }
    }

    /// <summary>
    /// <c>Show</c> S 0062c0d0: the result cleared, the box on top, faded in over <c>fadeInTime</c>; with the smart cursor the mouse
    /// on the first button.
    /// </summary>
    public void Open()
    {
        Result = UiMessageBoxResult.None;
        if (GetParent() is { } parent)
        {
            parent.MoveChild(this, -1);
            Position = layout.Rect(parent is Control c ? c.Size : GetViewportRect().Size, ui.Screen).Position;
        }
        fade?.Kill();
        Visible = true;
        Modulate = new Color(1, 1, 1, 0);
        fade = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        fade.TweenProperty(this, "modulate:a", 1f, Math.Max(fadeIn, 0.001f));
        if (InterfaceSettings.Current.SmartCursor && buttons.Count > 0)
            Callable.From(() =>
            {
                if (buttons.Count > 0 && buttons[0].IsVisibleInTree()) GetViewport().WarpMouse(buttons[0].GetGlobalRect().GetCenter());
            }).CallDeferred();
    }

    /// <summary>
    /// Fades the box out over <c>fadeOutTime</c> and hides it.
    /// </summary>
    public void Close()
    {
        if (!Visible) return;
        fade?.Kill();
        fade = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        fade.TweenProperty(this, "modulate:a", 0f, Math.Max(fadeOut, 0.001f));
        fade.TweenCallback(Callable.From(() => Visible = false));
    }

    /// <summary>
    /// Presses a button by its index, 0 the leftmost (a click, a hotkey, unattended runs): <c>OnButtonClicked</c> S 0062c290.
    /// </summary>
    public void Answer(int index)
    {
        if (index < 0 || index >= buttons.Count) return;
        Close();
        Result = UiMessageBoxRules.Result(Mode, index);
        Answered?.Invoke(Result);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || e is not InputEventKey { Pressed: true, Echo: false } k) return;
        var key = k.Keycode is Key.KpEnter ? Key.Enter : k.Keycode;
        int i = hotkeys.IndexOf(key);
        if (i < 0 || key == Key.None) return;
        GetViewport().SetInputAsHandled();
        // the hotkey clicks its button (HandleHotkey S 0049ffc0): uiClick0 first
        Sadk.Presentation.Audio.UiSounds.HotkeyClick(buttons[i]);
        Answer(i);
    }
}
