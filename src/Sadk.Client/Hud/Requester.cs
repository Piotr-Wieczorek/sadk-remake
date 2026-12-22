using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The request "leave?" (<c>nMenu::Requester</c>, dialog slot 4, <c>menurequester.xml</c>; ingame-ui.md §3.8.8), opened by
/// <c>cbMenu</c>'s <c>!Main Menu</c> (type 2) and <c>!Quit</c> (type 1) (<c>Game::OnMenuComboSelected</c> S 005eb310):
/// <list type="bullet">
/// <item><c>BuildWidgets</c> S 005ffef0 (on show): the title <c>!Request!</c>, the buttons <c>!Yes</c> (hotkey Enter) and <c>!No</c>
/// (hotkey Esc); in a match also an <c>!Autosave...</c> check box, which the layout's <c>autosave visible="false"</c> hides again
/// (<c>OnLoadXml</c> S 005ffb90 loads it only while it is shown), so it is not built here;</item>
/// <item><c>Open</c> S 00600300: the text <c>!Exit to desktop?</c> (type 1) or <c>!Exit to title?</c> (type 2 offline), then the
/// layout: the frame <c>dialog</c> (480 × 224, centred; <c>ui_menus 342 485 346 448</c>, border 96), <c>title</c> (Head_Garamond,
/// white, centred at y 46), <c>text</c> (Subline_Garamond, centred at y 106), <c>yes</c> / <c>no</c>
/// (<c>NormalDialog_BigButton</c>, 140 × 28, y 162, 80 left and right of the centre);</item>
/// <item><c>Update</c> S 006009b0: Yes disables both buttons, shows <c>!Finalizing...</c> and runs the request
/// (<c>ExecuteConfirmed</c> S 006008b0: type 1 quits the program, type 2 returns to the main screen; the autosave is not
/// written, its box being hidden); No closes the dialog.</item>
/// </list>
/// The network branches (<c>!Back to Lobby</c>, the session's "user leaves", the referee's give-up) do not apply offline.
/// </summary>
public sealed partial class Requester : Control
{
    /// <summary>
    /// The layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menurequester.xml";

    /// <summary>
    /// <c>ERequesterType</c> 1: leave the program.
    /// </summary>
    public const int ExitToDesktop = 1;

    /// <summary>
    /// <c>ERequesterType</c> 2: leave to the title (the main screen).
    /// </summary>
    public const int ExitToTitle = 2;

    readonly Label? text;
    readonly UiButton? yes, no;

    public Requester() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the layout (<see cref="LayoutFile"/>)</param>
    public Requester(UiBuilder ui, XDocument? layout)
    {
        Name = "Requester";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        if (layout?.Root is not { } rootXml)
        {
            GD.PrintErr($"core.game: {LayoutFile} missing; leaving asks nothing");
            return;
        }
        var root = ui.Templates.Element(rootXml);
        // the frame centred on the screen (Overlapped::CenterDialog); the title, text and buttons stand in it
        var frameElement = root.Child("dialog");
        var rect = frameElement.Rect(ui.Screen, ui.Screen);
        Size = rect.Size;
        SetAnchorsPreset(LayoutPreset.Center);
        OffsetLeft = -rect.Size.X / 2;
        OffsetRight = rect.Size.X / 2;
        OffsetTop = -rect.Size.Y / 2;
        OffsetBottom = rect.Size.Y / 2;
        var frame = new UiNode { Name = "dialog", Size = rect.Size, MouseFilter = MouseFilterEnum.Stop };
        AddChild(frame);
        ui.Shape(frame, frameElement.Child("background"), frameElement);
        Title = Point(ui, root.Child("title"), frame, rect.Size, "!Request!", font: null);
        // the text label (Label::CreateWithText: Subline_Garamond unless the layout names a font)
        text = Point(ui, root.Child("text"), frame, rect.Size, "", font: UiElement.LabelFont);
        yes = Button(ui, root.Child("yes"), frame, rect.Size, "!Yes");
        no = Button(ui, root.Child("no"), frame, rect.Size, "!No");
        if (yes is not null) yes.Pressed += Yes;
        if (no is not null) no.Pressed += Close;
    }

    /// <summary>
    /// The title label.
    /// </summary>
    public Label? Title { get; }

    /// <summary>
    /// The open request's type (0 none).
    /// </summary>
    public int Type { get; private set; }

    /// <summary>
    /// The request's text.
    /// </summary>
    public string Text => text?.Text ?? "";

    /// <summary>
    /// The player confirmed a request: its type (the match leaves to the desktop or the main screen).
    /// </summary>
    public event Action<int>? Confirmed;

    // a widget's text at its point (its deployment in the frame), in its layout's font or the code's
    static Label? Point(UiBuilder ui, UiElement e, Control frame, Vector2 size, string content, string? font)
    {
        if (!e.Exists) return null;
        var at = new Control { Name = e.Name, Position = e.Rect(size, ui.Screen).Position, MouseFilter = MouseFilterEnum.Ignore };
        frame.AddChild(at);
        var t = e.Text() ?? new UiText("", null, null, "center", Vector2.Zero, Vector2.Zero, false);
        var label = UiBuilder.Text(at, t with { Content = content, Font = t.Font ?? font }, centred: false);
        label.AutoTranslateMode = AutoTranslateModeEnum.Always;
        return label;
    }

    // Button::CreateStyle0 with the code's caption, then the layout's member (its template's type 12, pictures and font)
    static UiButton? Button(UiBuilder ui, UiElement e, Control frame, Vector2 size, string caption)
    {
        if (!e.Exists) return null;
        var b = (UiButton)ui.Build(e, frame, size, "button");
        b.Visible = true;
        if (b.Label is { } label) label.Text = caption;
        return b;
    }

    /// <summary>
    /// <c>Requester::Open</c> S 00600300: the request of <paramref name="type"/> shown over the screen.
    /// </summary>
    public void Open(int type)
    {
        Type = type;
        if (text is not null) text.Text = type == ExitToDesktop ? "!Exit to desktop?" : "!Exit to title?";
        foreach (var b in new[] { yes, no })
            if (b is not null) b.Disabled = false;
        // BuildWidgets S 005ffef0 runs Overlapped::OnShow S 0062e750, which sounds uiDialog0
        Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Dialog);
        Visible = true;
        GetParent()?.MoveChild(this, -1);
    }

    /// <summary>
    /// Yes (Enter): the buttons disabled, <c>!Finalizing...</c>, and the request run.
    /// </summary>
    public void Yes()
    {
        if (!Visible || Type == 0 || yes is { Disabled: true }) return;
        foreach (var b in new[] { yes, no })
            if (b is not null) b.Disabled = true;
        if (text is not null) text.Text = "!Finalizing...";
        // [TODO] S 006009b0 / S 006008b0: the network branches (the session's EventUserLeave and the wait for its completion,
        // the referee's GiveUpGame in a lobby match, the referee and lobby logouts) do not apply offline and are not built
        Confirmed?.Invoke(Type);
    }

    /// <summary>
    /// No (Esc): the dialog closes.
    /// </summary>
    public void Close()
    {
        // [TODO] S 006009b0: on a close in the game screen the original warps the cursor to the camera's cell
        // (nGame::Cursor::WarpMouseToCell); not built
        Visible = false;
        Type = 0;
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!Visible || Type == 0) return;
        // the hotkeys BuildWidgets S 005ffef0 gives click their buttons (HandleHotkey S 0049ffc0): uiClick0 first
        if (e.IsActionPressed(InputActions.Name("ui_cancel")))
        {
            GetViewport().SetInputAsHandled();
            Sadk.Presentation.Audio.UiSounds.HotkeyClick(no);
            Close();
        }
        else if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter })
        {
            GetViewport().SetInputAsHandled();
            Sadk.Presentation.Audio.UiSounds.HotkeyClick(yes);
            Yes();
        }
    }
}
