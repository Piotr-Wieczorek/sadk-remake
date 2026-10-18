using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The action button panel (<c>nMenu::ActionButtonPanel</c>, <c>actionbuttonpanel</c>; ingame-ui.md §3.7): the half-moon picture
/// with <c>btAction1..4</c> at their layout places, centred on the cursor and clamped to the screen when it opens
/// (<c>PositionAtCursor</c> S 005f0880), the smart cursor then putting the mouse on the box's focused button
/// (<see cref="ActionPanelRules"/>). The picture is the strip with as many circles as buttons are shown, and the panel hides
/// when none is (<c>LayoutVisibleButtons</c> S 005f0df0). Each button shows its action's icon from the
/// <c>&lt;actionbuttons&gt;</c> table, its tooltip (<see cref="GameActions.Tooltips"/>) or, when unavailable, the failure
/// text of its code; an unavailable button is disabled and marked (<c>ActionButton::SetAvailability</c> S 00623470: the
/// <c>mapping_marked</c> picture of <c>roundingamebutton</c> over its icon, its disabled colour white, so the icon is not
/// dimmed). The highlight ring under the cursor is red or green by action. Hotkeys 1..4 press the buttons (through <c>core.game.action</c>). An action that needs a confirmation opens the panel's
/// message box (<see cref="UiMessageBox"/> of the layout's <c>messagebox</c>, centred on the HUD: title <c>!Execute Action</c>,
/// text <c>!Are you sure you want to execute this action?</c>, mode Yes / No; <c>ShowExecuteConfirmation</c> S 005f0c80).
/// <para>
/// It fades in over 0.2 s when it opens (<c>Open</c> S 005f04e0) and closes with a 0.2 s fade (both linear) on any key
/// (<c>OnKeyDown</c> S 005f0770; the key still goes on, so the hotkeys 1..4 press their buttons as well), a middle click on it
/// (<c>OnMouseButton2Down</c> S 005f0720) and when the cursor leaves it into the world, never while the confirmation is open
/// and unanswered (<c>CloseUnlessConfirming</c> S 005f0510; ingame-ui.md §3.7). A right click on it fades the confirmation
/// out and resets the selection (<c>OnMouseButton1Down</c> S 005f06f0, <c>MenuSelection::ResetSelection</c> S 00615d10).
/// </para>
/// </summary>
public sealed partial class ActionPanelView : Control
{
    /// <summary>
    /// The panel's fade (<c>SetSelectionKind</c> opens it over 0.2 s; closing fades as long).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    readonly ActionPanelLayout layout = null!;
    readonly MenuSelection selection = null!;
    readonly Func<string, Texture2D?> texture = null!;
    readonly Action<int> press = null!;
    readonly TextureButton[] buttons = new TextureButton[4];
    readonly TextureRect[] rings = new TextureRect[4];
    readonly TextureRect[] marks = new TextureRect[4];
    readonly int[] shownAction = new int[4];
    TextureRect? background;
    int backgroundCount = -1;
    readonly UiBuilder? ui;
    UiMessageBox? confirmBox;
    bool entered, confirmShown, closing;

    public ActionPanelView() { }

    /// <param name="layout">the layout read</param>
    /// <param name="selection">the selection whose actions it shows</param>
    /// <param name="texture">loads a texture by its logical path</param>
    /// <param name="press">what a button press does (emits <c>core.game.action</c>)</param>
    /// <param name="ui">builds the confirmation's message box from the layout (with <c>templates.xml</c>); null: no confirmation box</param>
    public ActionPanelView(ActionPanelLayout layout, MenuSelection selection, Func<string, Texture2D?> texture, Action<int> press, UiBuilder? ui = null)
    {
        this.ui = ui;
        this.layout = layout;
        this.selection = selection;
        this.texture = texture;
        this.press = press;
        Name = "ActionPanel";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        Size = layout.Size;
    }

    /// <summary>
    /// The confirmation is open.
    /// </summary>
    public bool Confirming => confirmShown;

    /// <summary>
    /// The confirmation's message box, once built.
    /// </summary>
    public UiMessageBox? ConfirmBox => confirmBox;

    /// <summary>
    /// A button's action as shown (0 hidden) and whether it is enabled.
    /// </summary>
    public (int Action, bool Enabled) Button(int i) => (shownAction[i], buttons[i] is { } b && b.Visible && !b.Disabled);

    public override void _Ready()
    {
        background = new TextureRect { Size = layout.Size, MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        AddChild(background);
        BuildAttackSlider();
        for (int i = 0; i < 4; i++)
        {
            int index = i;
            var ring = new TextureRect
            {
                Size = layout.HighlightSize, Position = layout.ButtonPos[i] + (layout.ButtonSize - layout.HighlightSize) / 2,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            };
            var b = new Panels.UiTipButton
            {
                Position = layout.ButtonPos[i], Size = layout.ButtonSize, IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale, FocusMode = FocusModeEnum.None,
            };
            // the marked picture of an unavailable button, drawn over its icon [inferred: Button::Draw's order of the shape's state
            // picture and the background icon was not read; under the opaque icon the dark disc could not be seen]
            var mark = new TextureRect
            {
                Name = "Marked", Texture = Picture(layout.Marked), Size = layout.ButtonSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            };
            mark.SetAnchorsPreset(LayoutPreset.FullRect);
            b.MouseEntered += () => ring.Visible = !b.Disabled;
            b.MouseExited += () => ring.Visible = false;
            // RoundIngameButton's click is Button::OnClicked S 004b12d0: uiClick0 first
            Sadk.Presentation.Audio.UiSounds.Clicks(b);
            b.Pressed += () => press(index + 1);
            AddChild(ring);
            AddChild(b);
            b.AddChild(mark);
            buttons[i] = b;
            rings[i] = ring;
            marks[i] = mark;
        }
        // the message box stands under the panel's parent, the HUD root (ActionButtonPanel::Create S 005f06ca)
        if (ui is not null && layout.MessageBox is { } element)
        {
            var box = confirmBox = new UiMessageBox(ui, ui.Templates.Element(element));
            // ShowExecuteConfirmation S 005f0c80: the title, the text and mode 1 (Yes / No)
            box.Title = "!Execute Action";
            box.Text = "!Are you sure you want to execute this action?";
            box.SetMode(UiMessageBoxMode.YesNo);
            // ActionButton::Update S 00624430 runs the pending action when IsConfirmationAccepted S 005f05a0 (the answer YesOrOk)
            box.Answered += r => selection.Confirm(r == UiMessageBoxResult.YesOrOk);
            Callable.From(() => GetParent()?.AddChild(box)).CallDeferred();
        }
        else GD.PrintErr("core.game.select: the action panel has no <messagebox>; actions that need a confirmation cannot be confirmed");
    }

    Control? attackSlider;
    UiSlider? attackSliderBar;
    Label? textL, textR;

    /// <summary>
    /// The attack slider's widget (<c>&lt;attackslider&gt;</c>), null when the layout has none.
    /// </summary>
    public Control? AttackSliderWidget => attackSlider;

    /// <summary>
    /// The attack slider's <c>slider</c> (a <c>Slider2</c>), null when the layout has none.
    /// </summary>
    public UiSlider? AttackSliderBar => attackSliderBar;

    // the attack slider (nMenu::AttackSlider, a picture made by the panel, ingame-ui.md §3.7) from the layout's <attackslider>
    // with its subtree (container, slider, textL, textR), placed before the buttons as the layout lists it [inferred: the
    // panel's creation order was not read]; LoadFromXml S 00624ac0 binds the child "slider" (OnSliderChanged S 00624ab0 on its
    // changes) and updates the labels
    void BuildAttackSlider()
    {
        if (ui is null || layout.AttackSlider is not { } element) return;
        var e = ui.Templates.Element(element);
        attackSlider = ui.Build(e, this, layout.Size, "picture");
        attackSlider.Visible = false;
        attackSliderBar = attackSlider.FindChild("slider", true, false) as UiSlider;
        textL = (attackSlider.FindChild("textL", true, false) as UiNode)?.Label;
        textR = (attackSlider.FindChild("textR", true, false) as UiNode)?.Label;
        var model = selection.AttackSlider;
        model.LabelsChanged += WriteAttackLabels;
        if (attackSliderBar is null) return;
        attackSliderBar.ValueChanged += model.SetValue;
        model.Load(attackSliderBar.Value);
        WriteAttackLabels();
    }

    // UpdateLabels S 006247a0: each count streamed into its label (operator<<(long))
    void WriteAttackLabels()
    {
        if (selection.AttackSlider.Labels is not { } counts) return;
        if (textL is not null) textL.Text = counts.Sword.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (textR is not null) textR.Text = counts.Bow.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Where the smart cursor last put the mouse (viewport pixels), null when it has not; for the tests and unattended runs.
    /// </summary>
    public Vector2? LastWarp { get; private set; }

    /// <summary>
    /// Opens the panel centred on a screen position, clamped to the screen (<c>PositionAtCursor</c> S 005f0880), then, with
    /// the smart cursor on (<see cref="InterfaceSettings.SmartCursor"/>), puts the mouse on the centre of button
    /// <paramref name="focus"/> (0..3; −1 none: the box's <c>focusedActionButton</c>, <see cref="ActionPanelRules.FocusButton"/>).
    /// A panel without a button stays hidden (<c>LayoutVisibleButtons</c> S 005f0df0).
    /// </summary>
    public void OpenAt(Vector2 screen, int focus = -1)
    {
        var view = GetViewportRect().Size;
        var pos = screen - layout.Size / 2;
        Position = new Vector2(Math.Clamp(pos.X, 0, Math.Max(0, view.X - layout.Size.X)), Math.Clamp(pos.Y, 0, Math.Max(0, view.Y - layout.Size.Y)));
        // Open S 005f04e0: the running fade stopped (a fade-out too), then a linear fade-in from 0
        UiTips.ClearAnimations(this);
        closing = false;
        Visible = true;
        entered = false;
        Refresh();
        if (!Visible) return;
        GD.Print($"core.game.select: action panel centred on {screen}, at {Position}");
        UiTips.FadeIn(this, eased: false);
        if (ActionPanelRules.WarpTarget(layout, focus, InterfaceSettings.Current.SmartCursor) is { } at) Warp(at);
    }

    // Cursor::WarpToWidgetCenter S 004927b0: the mouse to a point of the panel (in the viewport's pixels)
    void Warp(Vector2 local)
    {
        var to = GetGlobalTransformWithCanvas() * local;
        LastWarp = to;
        GetViewport().WarpMouse(to);
    }

    /// <summary>
    /// The panel is fading out.
    /// </summary>
    public bool Closing => closing;

    /// <summary>
    /// <c>CloseUnlessConfirming</c> S 005f0510: the panel fades out over 0.2 s (linear) unless a confirmation waits for its answer.
    /// </summary>
    public void CloseUnlessConfirming()
    {
        if (!Visible || Confirming || closing) return;
        closing = true;
        UiTips.ClearAnimations(this);
        UiTips.FadeOut(this, eased: false, done: () => closing = false);
    }

    /// <summary>
    /// The buttons again from the selection: icon, tooltip and availability, and the confirmation.
    /// </summary>
    public void Refresh()
    {
        if (!IsNodeReady()) return;
        int visible = 0;
        for (int i = 0; i < 4; i++)
        {
            int action = selection.ShownAction(i);
            if (action != 0) visible++;
            var b = buttons[i];
            b.Visible = action != 0;
            if (action == 0)
            {
                shownAction[i] = 0;
                continue;
            }
            var (available, code) = selection.Availability(action);
            if (shownAction[i] != action)
            {
                shownAction[i] = action;
                var icon = Picture(new UiPicture(layout.IconTexture, GameActions.IconRect(action, layout.IconStart, layout.IconSpacing, layout.IconSize)));
                b.TextureNormal = icon;
                b.TextureDisabled = icon;
                rings[i].Texture = Picture(GameActions.IsRed(action) ? layout.HighlightRed : layout.HighlightGreen);
            }
            // SetAvailability S 00623470: enabled or not, marked when not, the disabled colour white
            b.Disabled = !available;
            b.Modulate = Colors.White;
            marks[i].Visible = !available;
            b.TooltipText = available ? GameActions.Tooltips[action]
                : GameActions.FailureText(layout.FailureTexts, action, code) ?? GameActions.Tooltips[action];
        }
        // the attack slider shown for kind 6 (SetSelectionKind S 00616f40)
        if (attackSlider is not null) attackSlider.Visible = selection.AttackSlider.Visible;
        // the picture with as many circles as buttons are shown; no button hides the panel (LayoutVisibleButtons S 005f0df0)
        if (visible != backgroundCount && background is not null)
        {
            backgroundCount = visible;
            background.Texture = Picture(ActionPanelRules.Picture(layout.Picture, visible));
        }
        // the confirmation opens (MessageBox2::Show S 0062c0d0: with the smart cursor the mouse goes to its first button) and
        // closes with the answer
        bool confirming = selection.PendingConfirmation != 0;
        if (confirming && !confirmShown) confirmBox?.Open();
        else if (!confirming && confirmShown) confirmBox?.Close();
        confirmShown = confirming;
        if (visible == 0 && !Confirming) Visible = false;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        Refresh();
        // the cursor entering the world closes the panel (never while confirming): once it was over the panel and left it
        var mouse = GetViewport().GetMousePosition();
        var rect = GetGlobalRect().Grow(12);
        // the attack slider reaches beyond the panel's picture; it is part of the panel, not the world
        if (attackSlider is { Visible: true }) rect = rect.Merge(attackSlider.GetGlobalRect());
        if (confirmBox is { Visible: true } && confirmShown) rect = rect.Merge(confirmBox.GetGlobalRect());
        if (rect.HasPoint(mouse)) entered = true;
        else if (entered) CloseUnlessConfirming();
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible) return;
        // any key closes the panel (unless confirming); the key still goes on, the hotkeys 1..4 too (OnKeyDown S 005f0770)
        if (e is InputEventKey { Pressed: true, Echo: false }) CloseUnlessConfirming();
    }

    public override void _GuiInput(InputEvent e)
    {
        // a middle click on the panel closes it (OnMouseButton2Down S 005f0720)
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Middle, Pressed: true }) CloseUnlessConfirming();
        // a right click on the panel fades the confirmation out and resets the selection, no sound and the mode kept
        // (OnMouseButton1Down S 005f06f0) [inferred: the original returns 0 (not handled); the remake keeps the click from the
        // world behind the panel]
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
        {
            AcceptEvent();
            confirmBox?.Close();
            selection.Reset();
        }
    }

    AtlasTexture? Picture(UiPicture? p) =>
        p is not null && texture(p.Texture) is { } atlas ? new AtlasTexture { Atlas = atlas, Region = p.Region, FilterClip = true } : null;
}
