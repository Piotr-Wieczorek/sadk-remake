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
/// when none is (<c>LayoutVisibleButtons</c> S 005f0df0). More actions than the layout's buttons (a mod's) stand on the grown
/// half circle (<see cref="ActionPanelRules.Geometry"/>) over a background of the remake's own (<see cref="ActionPanelArcBackground"/>). Each button shows its action's icon from the
/// <c>&lt;actionbuttons&gt;</c> table, its tooltip (<see cref="SelectionAction.Tooltip"/>) or, when unavailable, the failure
/// text of its code; an unavailable button is disabled (<c>ActionButton::SetAvailability</c> S 00623470) and its icon greyed
/// out: the base game's <c>shaders/ui/unavailable.gdshader</c> takes its colours to grey and darkens it (the original lays the <c>mapping_marked</c>
/// picture of <c>roundingamebutton</c> over the icon instead; the remake's greying cannot sit beside the icon, the maintainer's
/// decision 2026-10-28). Over the icon of an available button its own shape draws its state picture
/// (<see cref="ActionPanelRules.StatePicture"/>). The highlight ring under the cursor is red or green by action. Hotkeys 1..4 press the buttons (through <c>core.game.action</c>), 5..0 the buttons past the original's four. An action that needs a confirmation opens the panel's
/// message box (<see cref="UiMessageBox"/> of the layout's <c>messagebox</c>, centred on the HUD: title <c>!Execute Action</c>,
/// text <c>!Are you sure you want to execute this action?</c>, mode Yes / No; <c>ShowExecuteConfirmation</c> S 005f0c80).
/// <para>
/// It fades in over 0.2 s when it opens (<c>Open</c> S 005f04e0) and closes with a 0.2 s fade (both linear) on any key
/// (<c>OnKeyDown</c> S 005f0770; the key still goes on, so the hotkeys 1..4 press their buttons as well), a middle click on it
/// (<c>OnMouseButton2Down</c> S 005f0720) and when the cursor leaves it into the world, never while the confirmation is open
/// and unanswered (<c>CloseUnlessConfirming</c> S 005f0510; ingame-ui.md §3.7). A right click on it fades the confirmation
/// out and resets the selection (<c>OnMouseButton1Down</c> S 005f06f0, <c>MenuSelection::ResetSelection</c> S 00615d10) and
/// then goes on to the world's right click (<see cref="RightClickPassed"/>). A mouse click on a button runs its action, plays
/// <c>uiClick0</c> and fades the panel out unless the confirmation opened (<see cref="OnChildClicked"/>).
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
    readonly List<TextureButton> buttons = new();
    readonly List<TextureRect> rings = new();
    readonly List<TextureRect> states = new();
    AtlasTexture? markedPicture, normalPicture, cursorOverPicture, pressedPicture;
    readonly List<string?> shownAction = new();
    TextureRect? background;
    ActionPanelArcBackground? arcBackground;
    int backgroundCount = -1;
    ActionPanelGeometry geometry = null!;
    readonly UiBuilder? ui;
    readonly Material? unavailable;
    UiMessageBox? confirmBox;
    bool entered, confirmShown;

    public ActionPanelView() { }

    /// <param name="layout">the layout read</param>
    /// <param name="selection">the selection whose actions it shows</param>
    /// <param name="texture">loads a texture by its logical path</param>
    /// <param name="press">what a button press does (emits <c>core.game.action</c>)</param>
    /// <param name="ui">builds the confirmation's message box from the layout (with <c>templates.xml</c>) and gives the buttons'
    /// tips its default popup; null: no confirmation box, the tips show their text alone</param>
    /// <param name="unavailable">the material of an unavailable button's icon (<see cref="UnavailableShader"/>); null: the icon is
    /// dimmed by its colour</param>
    public ActionPanelView(ActionPanelLayout layout, MenuSelection selection, Func<string, Texture2D?> texture, Action<int> press, UiBuilder? ui = null,
        Material? unavailable = null)
    {
        this.ui = ui;
        this.unavailable = unavailable;
        this.layout = layout;
        this.selection = selection;
        this.texture = texture;
        this.press = press;
        Name = "ActionPanel";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        Size = layout.Size;
        ui?.Adopt(this);
    }

    /// <summary>
    /// The base game's shader of an unavailable button's icon (greyed and darkened), by its logical path.
    /// </summary>
    public const string UnavailableShader = "shaders/ui/unavailable.gdshader";

    /// <summary>
    /// The colour an unavailable icon is dimmed by when its shader is missing.
    /// </summary>
    static readonly Color UnavailableFallback = new(0.6f, 0.6f, 0.6f);

    /// <summary>
    /// The confirmation is open.
    /// </summary>
    public bool Confirming => confirmShown;

    /// <summary>
    /// The confirmation's message box, once built.
    /// </summary>
    public UiMessageBox? ConfirmBox => confirmBox;

    /// <summary>
    /// A button's action as shown (null hidden) and whether it is enabled.
    /// </summary>
    public (string? Action, bool Enabled) Button(int i) =>
        i >= 0 && i < buttons.Count ? (shownAction[i], buttons[i] is { } b && b.Visible && !b.Disabled) : (null, false);

    /// <summary>
    /// The buttons built so far (the layout's, and one per action past them once shown).
    /// </summary>
    public int ButtonCount => buttons.Count;

    /// <summary>
    /// The panel's size and its buttons' places for the buttons shown now (<see cref="ActionPanelRules.Geometry"/>).
    /// </summary>
    public ActionPanelGeometry Geometry => geometry;

    /// <summary>
    /// A right press on the panel or one of its buttons after the panel's own handling: <c>OnMouseButton1Down</c> S 005f06f0
    /// returns 0, so <c>nUi::Object::DispatchEvent</c> S 004a07a0 goes on to the in-game screen's own handler
    /// (<c>nMenu::Game::OnMouseButton1Down</c> S 005eab40 → <c>MenuSelection::HandleRightClick</c> S 00617bc0, on the selection
    /// the panel has just reset). The buttons' own right press is the default (event face slot 15 of the vftable at 007ee31c
    /// = S 0042e500: returns 0), so a press on a button reaches the panel's handler too.
    /// </summary>
    public event Action? RightClickPassed;

    public override void _Ready()
    {
        background = new TextureRect { Size = layout.Size, MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        markedPicture = Picture(layout.Marked);
        normalPicture = Picture(layout.Normal);
        cursorOverPicture = Picture(layout.CursorOver);
        pressedPicture = Picture(layout.CursorOverAndPressed);
        AddChild(background);
        arcBackground = new ActionPanelArcBackground { Name = "ArcBackground", ButtonSize = layout.ButtonSize, Visible = false };
        AddChild(arcBackground);
        geometry = ActionPanelRules.Geometry(layout, layout.ButtonPos.Length);
        BuildAttackSlider();
        AddButtons(Math.Max(layout.ButtonPos.Length, MenuSelection.MinButtons));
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

    // the buttons up to count, each with its ring and its state picture, at the layout's places (the grown half circle moves
    // them, Place)
    void AddButtons(int count)
    {
        for (int i = buttons.Count; i < count; i++)
        {
            int index = i;
            var at = i < geometry.ButtonPos.Length ? geometry.ButtonPos[i] : Vector2.Zero;
            var ring = new TextureRect
            {
                Size = layout.HighlightSize, Position = at + (layout.ButtonSize - layout.HighlightSize) / 2,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            };
            // named as the layout's btAction1..4 (and on for the buttons past them), so a pointer can find them
            var b = new UiTipButton
            {
                Name = $"btAction{i + 1}", Position = at, Size = layout.ButtonSize, IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale, FocusMode = FocusModeEnum.None, Visible = false,
            };
            // the button shape's state picture (marked, pressed, hovered or normal), drawn over the icon [known]: the PictureButton
            // draw S 004b3a60 (ActionButton vftable 007ee284 slot 1) renders the background shape +0x468 first, whose mapping
            // +0x480 SetAction S 00623600 sets to the action's icon, then Button::Draw S 004afd10 the button's own shape +0x198
            // (S 004b5200), whose mapping Button::UpdateMapping S 004af080 picks per state, then the children and the caption
            var state = new TextureRect
            {
                Name = "State", Size = layout.ButtonSize, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            };
            // anchors and offsets: the anchors alone keep the offsets of Size, which stretched the picture past the button
            state.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            b.MouseEntered += () => ring.Visible = !b.Disabled;
            b.MouseExited += () => ring.Visible = false;
            // ActionButton::OnClick S 006243c0: the action first, then RoundIngameButton::OnClick S 00622d10 → Button::OnClicked
            // S 004b12d0 (uiClick0, then the panel's OnChildClicked S 005f0550); the handler of core.game.action runs the action and
            // then OnChildClicked here (click = true; a hotkey, ActionButton::OnKeyDown S 00623d20, runs only the action)
            b.Pressed += () => press(index + 1);
            // a right press on a button: its own handler returns 0 (S 0042e500), the panel's runs next
            b.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) RightPress(); };
            AddChild(ring);
            AddChild(b);
            b.AddChild(state);
            buttons.Add(b);
            rings.Add(ring);
            states.Add(state);
            shownAction.Add(null);
        }
    }

    // the buttons shown, from button 1 on (SetSelectionKind fills them without gaps)
    int ShownCount()
    {
        int n = 0;
        for (int i = 0; i < selection.Actions.Count; i++)
            if (selection.ShownAction(i) is not null) n++;
        return n;
    }

    // the panel's size and places for n buttons shown: the layout's (its picture's strip) or the grown half circle (its own
    // background); a button without a place (no arc in the layout) stays hidden
    void Place(int n)
    {
        geometry = ActionPanelRules.Geometry(layout, n);
        Size = geometry.Size;
        for (int i = 0; i < buttons.Count; i++)
        {
            var at = i < geometry.ButtonPos.Length ? geometry.ButtonPos[i] : Vector2.Zero;
            buttons[i].Position = at;
            rings[i].Position = at + (layout.ButtonSize - layout.HighlightSize) / 2;
        }
        if (background is not null)
        {
            background.Visible = !geometry.Generated;
            background.Size = layout.Size;
        }
        if (arcBackground is not null)
        {
            arcBackground.Visible = geometry.Generated;
            arcBackground.Size = geometry.Size;
            arcBackground.Show(geometry, n);
        }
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
    // with its subtree (container, slider, textL, textR), the panel's first child, before btAction1..4 [known]:
    // ActionButtonPanel::Create S 005f0620 creates the panel's picture, then the slider (+0x2b30, vtbl+8 with the panel as
    // parent), then the four buttons, and InitAndAttachToParent S 004a56d0 appends each child, so the creation order is the
    // child order (the load order of LoadFromXml S 005f0f00, buttons first, does not change it); LoadFromXml S 00624ac0 binds
    // the child "slider" (OnSliderChanged S 00624ab0 on its changes) and updates the labels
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
    /// the smart cursor on (<see cref="CoreGameSettings.SmartCursorName"/>), puts the mouse on the centre of button
    /// <paramref name="focus"/> (0 the first; −1 none: the box's <c>focusedActionButton</c>, <see cref="ActionPanelRules.FocusButton"/>).
    /// A panel without a button stays hidden (<c>LayoutVisibleButtons</c> S 005f0df0). The grown half circle
    /// (<see cref="ActionPanelRules.Geometry"/>) puts its <see cref="ActionPanelGeometry.Anchor"/> on the position.
    /// </summary>
    public void OpenAt(Vector2 screen, int focus = -1)
    {
        var view = GetViewportRect().Size;
        int shown = ShownCount();
        if (IsNodeReady() && (shown != backgroundCount || geometry is null)) Place(shown);
        var g = geometry ?? ActionPanelRules.Geometry(layout, shown);
        var pos = screen - g.Anchor;
        Position = new Vector2(Math.Clamp(pos.X, 0, Math.Max(0, view.X - g.Size.X)), Math.Clamp(pos.Y, 0, Math.Max(0, view.Y - g.Size.Y)));
        // Open S 005f04e0: the running fade stopped (a fade-out too), then a linear fade-in from 0
        UiTips.ClearAnimations(this);
        Visible = true;
        entered = false;
        Refresh();
        if (!Visible) return;
        GD.Print($"core.game.select: action panel centred on {screen}, at {Position}");
        UiTips.FadeIn(this, eased: false);
        if (ActionPanelRules.WarpTarget(geometry ?? g, layout.ButtonSize, focus, CoreGameSettings.SmartCursor) is { } at) Warp(at);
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
    public bool Closing => UiFader.Of(this).Closing;

    /// <summary>
    /// <c>CloseUnlessConfirming</c> S 005f0510: the panel fades out over 0.2 s (linear) unless a confirmation waits for its answer.
    /// </summary>
    public void CloseUnlessConfirming()
    {
        if (!Visible || Confirming || Closing) return;
        UiTips.ClearAnimations(this);
        UiTips.FadeOut(this, eased: false);
    }

    /// <summary>
    /// The buttons again from the selection: icon, tooltip and availability, and the confirmation.
    /// </summary>
    public void Refresh()
    {
        if (!IsNodeReady()) return;
        AddButtons(selection.Actions.Count);
        int shown = ShownCount();
        if (shown != backgroundCount) Place(shown);
        int visible = 0;
        for (int i = 0; i < buttons.Count; i++)
        {
            var action = selection.ShownAction(i);
            var known = SelectionActions.Find(action);
            if (action is not null) visible++;
            var b = buttons[i];
            // a button past the places (a layout without an arc) stays hidden
            b.Visible = action is not null && i < geometry.ButtonPos.Length;
            if (!b.Visible) rings[i].Visible = false;
            if (action is null)
            {
                shownAction[i] = null;
                continue;
            }
            var (available, code) = selection.Availability(action);
            if (shownAction[i] != action)
            {
                shownAction[i] = action;
                var icon = Picture(known?.Picture ?? new UiPicture(layout.IconTexture, (known?.IconRect(layout.IconStart, layout.IconSpacing, layout.IconSize)
                    ?? new Rect2(layout.IconStart, layout.IconSize))));
                b.TextureNormal = icon;
                b.TextureDisabled = icon;
                rings[i].Texture = Picture(known is { Red: true } ? layout.HighlightRed : layout.HighlightGreen);
            }
            // SetAvailability S 00623470: enabled or not; an unavailable icon greyed instead of marked (the class's summary)
            b.Disabled = !available;
            b.Material = available ? null : unavailable;
            b.Modulate = available || unavailable is not null ? Colors.White : UnavailableFallback;
            var picture = available ? ActionPanelRules.State(false, b.IsPressed(), b.IsHovered(), markedPicture, pressedPicture, cursorOverPicture, normalPicture) : null;
            states[i].Texture = picture;
            states[i].Visible = picture is not null;
            string tooltip = known?.Tooltip ?? "";
            // the layout's failure text, else the action's own for a code the layout lacks (a mod's check code with its text)
            b.TooltipText = available ? tooltip : known?.FailureText(layout.FailureTexts, code) ?? selection.FailureText(action) ?? tooltip;
        }
        // the attack slider shown for kind 6 (SetSelectionKind S 00616f40)
        if (attackSlider is not null) attackSlider.Visible = selection.AttackSlider.Visible;
        // the picture with as many circles as buttons are shown; no button hides the panel (LayoutVisibleButtons S 005f0df0)
        if (visible != backgroundCount && background is not null)
        {
            backgroundCount = visible;
            if (!geometry.Generated) background.Texture = Picture(ActionPanelRules.Picture(layout.Picture, visible));
        }
        // the confirmation opens (MessageBox2::Show S 0062c0d0: with the smart cursor the mouse goes to its first button) and
        // closes with the answer
        bool confirming = selection.PendingConfirmation is not null;
        if (confirming && !confirmShown) confirmBox?.Open();
        else if (!confirming && confirmShown) confirmBox?.Close();
        confirmShown = confirming;
        if (visible == 0 && !Confirming) Visible = false;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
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
        // any key closes the panel (unless confirming); the key still goes on, the hotkeys too (OnKeyDown S 005f0770)
        if (e is InputEventKey { Pressed: true, Echo: false }) CloseUnlessConfirming();
    }

    public override void _GuiInput(InputEvent e)
    {
        // a middle click on the panel closes it (OnMouseButton2Down S 005f0720)
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Middle, Pressed: true }) CloseUnlessConfirming();
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) RightPress();
    }

    // OnMouseButton1Down S 005f06f0: the confirmation fades out and the selection is reset (no sound, the mode kept), and the
    // handler returns 0, so the press goes on to the in-game screen's right click (RightClickPassed)
    // [TODO] S 00401f30: the action map gets VK_RBUTTON down whatever the interface did with the press (look-around, the
    // camera's turn); here the panel stops the press and the release before the camera (Godot's MOUSE_FILTER_STOP)
    void RightPress()
    {
        confirmBox?.Close();
        selection.Reset();
        RightClickPassed?.Invoke();
    }

    /// <summary>
    /// After a mouse click on a button has run its action (<c>ActionButton::OnClick</c> S 006243c0: a confirmation opened, or
    /// <c>ExecuteAction</c> S 00623730): <c>Button::OnClicked</c> S 004b12d0 plays <c>uiClick0</c> and calls
    /// <c>ActionButtonPanel::OnChildClicked</c> S 005f0550, which, unless the confirmation box is visible and unanswered, stops the
    /// panel's animations and fades it out linearly over 0.2 s. A hotkey (<c>ActionButton::OnKeyDown</c> S 00623d20) runs the
    /// action without this.
    /// </summary>
    public void OnChildClicked()
    {
        Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click);
        // [TODO] S 00622d10: RoundIngameButton::OnClick then fades the hovered button's highlight out over 0.1 s (HideHighlights
        // S 00622c50); the ring here hides when the cursor leaves
        Refresh();
        if (Confirming) return;
        UiTips.ClearAnimations(this);
        UiTips.FadeOut(this, eased: false);
    }

    AtlasTexture? Picture(UiPicture? p) =>
        p is not null && texture(p.Texture) is { } atlas ? new AtlasTexture { Atlas = atlas, Region = p.Region, FilterClip = true } : null;
}
