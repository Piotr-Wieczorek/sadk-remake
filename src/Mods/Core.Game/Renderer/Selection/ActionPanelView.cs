using Godot;
using Core.Game.Rendering.BuildMode;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The action button panel (<c>nMenu::ActionButtonPanel</c>, <c>actionbuttonpanel</c>; ingame-ui.md §3.7): the half-moon picture
/// with <c>btAction1..4</c> at their layout places, centred on the cursor and clamped to the screen when it opens
/// (<c>PositionAtCursor</c> S 005f0880), the smart cursor then putting the mouse on the box's focused button
/// (<see cref="ActionPanelRules"/>). The picture is the strip with as many circles as buttons are shown, and the panel hides
/// when none is (<c>LayoutVisibleButtons</c> S 005f0df0). Each button shows its action's icon from the
/// <c>&lt;actionbuttons&gt;</c> table, its tooltip (<see cref="GameActions.Tooltips"/>) or, when unavailable, the failure
/// text of its code; an unavailable button is disabled and dimmed. The highlight ring under the cursor is red or green by
/// action. Hotkeys 1..4 press the buttons (through <c>core.game.action</c>). An action that needs a confirmation opens the panel's message box (<c>!Execute Action</c>,
/// <c>!Are you sure you want to execute this action?</c>, Yes / No, <c>ShowExecuteConfirmation</c> S 005f0cfd).
/// <para>
/// It closes (fade 0.2 s) on any key, a middle click and when the cursor leaves it into the world, never while the
/// confirmation is open (ingame-ui.md §3.7).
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
    readonly int[] shownAction = new int[4];
    TextureRect? background;
    int backgroundCount = -1;
    Control? confirmBox;
    Button? confirmYes;
    bool entered, confirmShown;

    public ActionPanelView() { }

    /// <param name="layout">the layout read</param>
    /// <param name="selection">the selection whose actions it shows</param>
    /// <param name="texture">loads a texture by its logical path</param>
    /// <param name="press">what a button press does (emits <c>core.game.action</c>)</param>
    public ActionPanelView(ActionPanelLayout layout, MenuSelection selection, Func<string, Texture2D?> texture, Action<int> press)
    {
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
    public bool Confirming => confirmBox?.Visible == true;

    /// <summary>
    /// A button's action as shown (0 hidden) and whether it is enabled.
    /// </summary>
    public (int Action, bool Enabled) Button(int i) => (shownAction[i], buttons[i] is { } b && b.Visible && !b.Disabled);

    public override void _Ready()
    {
        background = new TextureRect { Size = layout.Size, MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
        AddChild(background);
        for (int i = 0; i < 4; i++)
        {
            int index = i;
            var ring = new TextureRect
            {
                Size = layout.HighlightSize, Position = layout.ButtonPos[i] + (layout.ButtonSize - layout.HighlightSize) / 2,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            };
            var b = new TextureButton
            {
                Position = layout.ButtonPos[i], Size = layout.ButtonSize, IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale, FocusMode = FocusModeEnum.None,
            };
            b.MouseEntered += () => ring.Visible = !b.Disabled;
            b.MouseExited += () => ring.Visible = false;
            b.Pressed += () => press(index + 1);
            AddChild(ring);
            AddChild(b);
            buttons[i] = b;
            rings[i] = ring;
        }
        confirmBox = ConfirmBox();
        AddChild(confirmBox);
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
        Visible = true;
        entered = false;
        Refresh();
        if (!Visible) return;
        Modulate = new Color(1, 1, 1, 0);
        var tween = CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        tween.TweenProperty(this, "modulate:a", 1f, FadeSeconds);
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
    /// Closes the panel unless a confirmation waits for its answer.
    /// </summary>
    public void CloseUnlessConfirming()
    {
        if (!Visible || Confirming) return;
        Visible = false;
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
            b.Disabled = !available;
            b.Modulate = available ? Colors.White : new Color(0.45f, 0.45f, 0.45f, 0.85f);
            b.TooltipText = available ? GameActions.Tooltips[action]
                : GameActions.FailureText(layout.FailureTexts, action, code) ?? GameActions.Tooltips[action];
        }
        // the picture with as many circles as buttons are shown; no button hides the panel (LayoutVisibleButtons S 005f0df0)
        if (visible != backgroundCount && background is not null)
        {
            backgroundCount = visible;
            background.Texture = Picture(ActionPanelRules.Picture(layout.Picture, visible));
        }
        if (visible == 0 && !Confirming) Visible = false;
        if (confirmBox is not null) confirmBox.Visible = selection.PendingConfirmation != 0;
        // the message box opens with the mouse on its first button when the smart cursor is on (MessageBox2::Show S 0062c0d0)
        bool confirming = Confirming;
        if (confirming && !confirmShown && confirmYes is not null && InterfaceSettings.Current.SmartCursor)
            Callable.From(() =>
            {
                if (confirmYes.IsVisibleInTree()) Warp(GetGlobalTransform().AffineInverse() * confirmYes.GetGlobalRect().GetCenter());
            }).CallDeferred();
        confirmShown = confirming;
    }

    Control ConfirmBox()
    {
        var box = new PanelContainer { Visible = false, ThemeTypeVariation = ThemeVariations.Dialog, Position = new Vector2(layout.Size.X + 8, 0) };
        var column = new VBoxContainer();
        box.AddChild(column);
        column.AddChild(UiFonts.Style(new Label { Text = "!Execute Action", HorizontalAlignment = HorizontalAlignment.Center }, GaramondRole.Chapter));
        column.AddChild(new Label { Text = "!Are you sure you want to execute this action?", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(280, 0) });
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        column.AddChild(row);
        var yes = confirmYes = new Button { Text = "!Yes" };
        yes.Pressed += () => selection.Confirm(true);
        var no = new Button { Text = "!No" };
        no.Pressed += () => selection.Confirm(false);
        row.AddChild(yes);
        row.AddChild(no);
        return box;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        Refresh();
        // the cursor entering the world closes the panel (never while confirming): once it was over the panel and left it
        var mouse = GetViewport().GetMousePosition();
        var rect = GetGlobalRect().Grow(12);
        if (confirmBox is { Visible: true }) rect = rect.Merge(confirmBox.GetGlobalRect());
        if (rect.HasPoint(mouse)) entered = true;
        else if (entered) CloseUnlessConfirming();
    }

    public override void _Input(InputEvent e)
    {
        if (!Visible) return;
        // any key or a middle click closes the panel (unless confirming); the key still goes on (S 005f0770)
        if (e is InputEventKey { Pressed: true, Echo: false } k && k.PhysicalKeycode is not (Key.Key1 or Key.Key2 or Key.Key3 or Key.Key4))
            CloseUnlessConfirming();
        else if (e is InputEventMouseButton { ButtonIndex: MouseButton.Middle, Pressed: true }) CloseUnlessConfirming();
    }

    public override void _GuiInput(InputEvent e)
    {
        // a right click on the panel cancels the selection (S 005f06f0)
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
        {
            AcceptEvent();
            selection.Cancel(silent: false);
        }
    }

    AtlasTexture? Picture(UiPicture? p) =>
        p is not null && texture(p.Texture) is { } atlas ? new AtlasTexture { Atlas = atlas, Region = p.Region, FilterClip = true } : null;
}
