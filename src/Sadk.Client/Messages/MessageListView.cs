using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Messages;

/// <summary>
/// The message list (<c>nMenu::Messages</c>, <c>menuingame.xml &lt;messages&gt;</c>; hud-panels.md §2.6, §3.5, ingame-ui.md §2.10,
/// §3.8.5): eight rows made in code (<c>Messages::InitAndAttachToParent</c> S 005f8fa0: from (36, 36), 28 pixels apart, an icon
/// button of 32 × 32 and a <c>Subline_Garamond</c> label 32 pixels right and 12 down), seven of them filled from the scroll
/// index (<see cref="MessageListModel"/>); the layout's <c>up</c> and <c>down</c> buttons scroll, <c>last</c> (hidden in the
/// shipped layout) jumps to the newest.
/// <para>
/// A row (<c>SetupSlot</c> S 005f75a0): the icon of the type's kind (<see cref="MessageKind.Icon"/>), the text
/// <c>title</c> or <c>title (argument)</c>, both looked up in the text tables, white, or grey (200, 200, 200) once read; its
/// opacity falls with the message's time (<see cref="MessageListModel.RowAlpha"/>). A left click marks the message read and
/// moves the camera to its cell (<c>FocusOnCell</c>; the row's icon sounds <c>uiClick1</c> on the release); a right click deletes it
/// (sound <c>uiRemove</c>). A new message
/// (<c>PollNewMessages</c> S 005f73e0, while the list is shown, not for a restored list) sounds <c>uiMessage1</c> (type 1) or
/// <c>uiMessage0</c>, puts its minimap symbol at its cell and pulses its row's icon (scale <c>scaleMax</c> → 1
/// over <c>scaleTime</c> about its centre, S 005f8c30; the text appears at once); every 1.0 s the expired messages go
/// (S 005f86a0).
/// </para>
/// </summary>
public sealed partial class MessageListView : Control
{
    /// <summary>
    /// The rows' geometry (S 005f8fa0): the first row's place, the row step, the icon's size, the label's offset.
    /// </summary>
    public static Vector2 FirstRow => new(36, 36);
    public const float RowStep = 28;
    public const float IconSize = 32;
    public static Vector2 LabelOffset => new(32, 12);

    /// <summary>
    /// The expiry poll (1.0 s, S 005f86a0).
    /// </summary>
    public const double ExpirePoll = 1.0;

    readonly MessageStore store = null!;
    readonly MessageListModel model = null!;
    readonly Func<string, Texture2D?> texture = null!;
    readonly List<(TextureButton Icon, Label Text)> rows = new();
    readonly long[] rowIds = new long[8];
    // the icons' click latch (nUi::Object +0x119)
    readonly bool[] latched = new bool[8];
    readonly float alphaMin = 0.4f, scaleMax = 6f, scaleTime = 0.5f;
    readonly bool scaleOnRefresh;
    UiButton? up, down, last;
    int lastCount;
    double sincePoll;
    bool dirty = true;

    public MessageListView() { }

    /// <param name="ui">builds the layout's buttons</param>
    /// <param name="e">the layout's <c>messages</c> element</param>
    /// <param name="store">the local player's messages</param>
    /// <param name="texture">a texture by its logical path</param>
    public MessageListView(UiBuilder ui, UiElement e, MessageStore store, Func<string, Texture2D?> texture)
    {
        Name = "messages";
        this.store = store;
        this.texture = texture;
        model = new MessageListModel(store);
        MouseFilter = MouseFilterEnum.Ignore;
        ui.Adopt(this);
        alphaMin = e.Float("alphaMin", 0.1f);
        scaleMax = e.Float("scaleMax", 5f);
        scaleTime = e.Float("scaleTime", 0.3f);
        scaleOnRefresh = e.Bool("scaleOnRefresh", true);
        var r = e.Rect(new Vector2(1024, 768), ui.Screen);
        Position = r.Position;
        Size = new Vector2(200, FirstRow.Y + 8 * RowStep);
        for (int i = 0; i < 8; i++)
        {
            int slot = i;
            var at = FirstRow + new Vector2(0, i * RowStep);
            var icon = new UiTipButton
            {
                Name = $"slot{i}", Position = at, Size = new Vector2(IconSize, IconSize), IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale, FocusMode = FocusModeEnum.None, Visible = false,
                TooltipText = "!Left Click for go to, right click for delete.", PivotOffset = new Vector2(IconSize, IconSize) / 2,
            };
            icon.GuiInput += ev => RowInput(slot, ev);
            AddChild(icon);
            var label = new Label { Name = $"label{i}", MouseFilter = MouseFilterEnum.Ignore, Visible = false, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
            UiFonts.Style(label, GaramondRole.Subline);
            AddChild(label);
            // left-aligned (Label::CreateWithText S 004b2040 sets the alignment 4), centred vertically on its point
            UiBuilder.Anchor(label, at, LabelOffset, "left");
            rows.Add((icon, label));
        }
        up = Button(ui, e, "up", () => model.ScrollUp());
        down = Button(ui, e, "down", () => model.ScrollDown());
        last = Button(ui, e, "last", () => model.Last());
        store.Added += Pulse;
        store.Refreshed += m => { if (scaleOnRefresh) Pulse(m); };
        // a loaded list is no new message: no symbol, no sound (Messages::Load S 005c2520 bypasses the listener)
        store.Restored += () =>
        {
            lastCount = store.Count;
            dirty = true;
        };
    }

    /// <summary>
    /// The list's model (filter, scroll index).
    /// </summary>
    public MessageListModel Model => model;

    /// <summary>
    /// A row asks for the camera to move to a cell (the left click).
    /// </summary>
    public event Action<MapPos>? GoTo;

    /// <summary>
    /// A new message arrived while the list is shown (<c>PollNewMessages</c>): its minimap symbol and its sound.
    /// </summary>
    public event Action<int, MapPos>? Symbol;

    UiButton? Button(UiBuilder ui, UiElement e, string name, Action pressed)
    {
        var m = e.Child(name);
        if (!m.Exists) return null;
        var b = (UiButton)ui.Build(m, this, Size, "button");
        b.Pressed += () =>
        {
            pressed();
            dirty = true;
        };
        return b;
    }

    void RowInput(int slot, InputEvent ev)
    {
        // a row is an nUi::Icon (Icon::Create in S 005f8fa0): the left button's release after a press on it sounds uiClick1
        // (Icon::OnMouseButton0Up S 004ce980 → PlayClickSound S 004cf3a0)
        if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left } lb && slot < latched.Length)
        {
            if (lb.Pressed) latched[slot] = true;
            else if (latched[slot])
            {
                latched[slot] = false;
                Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.IconClick);
            }
        }
        if (ev is not InputEventMouseButton { Pressed: true } mb || slot >= rows.Count || !rows[slot].Icon.Visible) return;
        long id = rowIds[slot];
        var msg = store.Messages.FirstOrDefault(m => m.Id == id);
        if (msg is null) return;
        if (mb.ButtonIndex == MouseButton.Left)
        {
            store.MarkRead(id);
            if (msg.HasCell) GoTo?.Invoke(msg.Cell);
            dirty = true;
            AcceptEvent();
        }
        else if (mb.ButtonIndex == MouseButton.Right)
        {
            store.Remove(id);
            Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Remove);
            dirty = true;
            AcceptEvent();
        }
    }

    /// <summary>
    /// Clicks a shown row as the mouse does (unattended runs): <paramref name="left"/> goes to the cell, else deletes.
    /// </summary>
    public void ClickRow(int row, bool left)
    {
        if (row < 0 || row >= rows.Count) return;
        RowInput(row, new InputEventMouseButton { Pressed = true, ButtonIndex = left ? MouseButton.Left : MouseButton.Right });
    }

    void Pulse(PlayerMessage m)
    {
        dirty = true;
        Rebuild();
        int row = Array.IndexOf(rowIds, m.Id);
        if (row < 0 || row >= rows.Count || !rows[row].Icon.Visible) return;
        // the scaler resizes its target about the target's centre (AnimationScaler S 004d25e0, ui-toolkit.md §3.15): the
        // icon (32 x 32) drops in from scaleMax times its size; the row's label is a Label::CreateWithText (S 004b2040) of
        // no size, so its centre is its text point and the text, drawn at the font's own size, stays where it is
        var icon = rows[row].Icon;
        icon.Scale = new Vector2(scaleMax, scaleMax);
        icon.CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process)
            .TweenProperty(icon, "scale", Vector2.One, scaleTime);
    }

    void Rebuild()
    {
        model.Refresh();
        var shown = model.Shown;
        for (int i = 0; i < rows.Count; i++)
        {
            var (icon, text) = rows[i];
            if (i >= shown.Count)
            {
                icon.Visible = text.Visible = false;
                rowIds[i] = 0;
                continue;
            }
            var m = shown[i];
            rowIds[i] = m.Id;
            // a shown message's type has a kind (MessageListModel.Shows)
            var kind = MessageKinds.Of(m.Type)!;
            if (texture(UiLayout.TexturePath(kind.IconTexture)) is { } atlas)
                icon.TextureNormal = new AtlasTexture { Atlas = atlas, Region = kind.Icon, FilterClip = true };
            icon.Visible = text.Visible = true;
            text.Text = Title(m);
            text.SelfModulate = m.Read ? new Color(200 / 255f, 200 / 255f, 200 / 255f) : Colors.White;
        }
        if (up is not null) up.Visible = model.CanScrollUp;
        if (down is not null) down.Visible = model.CanScrollDown;
        dirty = false;
    }

    /// <summary>
    /// A row's text (S 005f75a0): the title, with the argument in brackets when there is one, both looked up.
    /// </summary>
    public static string Title(PlayerMessage m) => m.Arg.Length == 0 ? Locale.FetchMap(m.Key) : $"{Locale.FetchMap(m.Key)} ({Locale.FetchMap(m.Arg)})";

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // new messages: the newest decides the symbol and the sound, once per poll
        if (store.Count > lastCount && IsVisibleInTree() && store.Messages[^1] is { } newest)
        {
            // the notification of the type's kind: the original's role message1 for type 1, else message0 (uiMessage1, uiMessage0
            // in core.game's audio/ui.xml); a type without a kind is not listed and makes neither sound nor symbol
            if (MessageKinds.Of(newest.Type) is { } kind)
            {
                Sadk.Presentation.Audio.UiSounds.Play(kind.Sound);
                if (newest.HasCell) Symbol?.Invoke(kind.MinimapSymbol, newest.Cell);
            }
            dirty = true;
        }
        if (store.Count != lastCount) dirty = true;
        lastCount = store.Count;
        sincePoll += Sadk.Presentation.Rendering.PresentationClock.Current.RealDelta;
        if (sincePoll >= ExpirePoll)
        {
            sincePoll = 0;
            if (store.RemoveExpired()) dirty = true;
        }
        if (dirty) Rebuild();
        // the rows' opacity follows the messages' time
        var shown = model.Shown;
        for (int i = 0; i < rows.Count && i < shown.Count; i++)
        {
            float a = Math.Clamp(MessageListModel.RowAlpha(shown[i], alphaMin), 0f, 1f);
            rows[i].Icon.Modulate = rows[i].Text.Modulate = new Color(1, 1, 1, a);
        }
    }
}
