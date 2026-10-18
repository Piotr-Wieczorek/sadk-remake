using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Ui;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The quest slots as the presentation sees them (<c>NLogic::Quests</c>, 40 slots; quests-sacrifices-stats.md §2.1): the state
/// each <see cref="QuestChanged"/> carries (its start tick <c>Quest +0x54</c> and text tick <c>+0x50</c> included), and the
/// tick of the last record (<see cref="Now"/>, the game's tick counter the quest lines compare with).
/// </summary>
public sealed class QuestBook
{
    readonly Dictionary<int, QuestChanged> slots = new();

    /// <summary>
    /// The book changed since the last <see cref="TakeChanged"/>.
    /// </summary>
    public bool Changed { get; private set; }

    /// <summary>
    /// The tick of the last record seen.
    /// </summary>
    public int Now { get; private set; }

    /// <summary>
    /// A slot's state after a change at <paramref name="tick"/>.
    /// </summary>
    public void Note(QuestChanged q, int tick)
    {
        slots[q.Slot] = q;
        Advance(tick);
        Changed = true;
    }

    /// <summary>
    /// The tick of a record (every record, with or without a quest change).
    /// </summary>
    public void Advance(int tick)
    {
        if (tick > Now) Now = tick;
    }

    public bool TakeChanged()
    {
        bool c = Changed;
        Changed = false;
        return c;
    }

    /// <summary>
    /// A slot's last state, or null.
    /// </summary>
    public QuestChanged? Slot(int slot) => slots.GetValueOrDefault(slot);

    /// <summary>
    /// <c>QuestLog::RebuildList</c> S 005ea100: the slots in use (kind ≠ 2) that are visible, main quests (kind 0) first, then
    /// by the tick they were filled (<c>_Sort_QuestByKindOrder</c>; ties by slot [inferred: <c>std::sort</c> is not stable]).
    /// </summary>
    public IReadOnlyList<QuestChanged> Listed() => slots.Values.Where(s => s.Kind != 2 && s.Visible)
        .OrderBy(s => s.Kind == 0 ? 0 : 1).ThenBy(s => s.StartTick).ThenBy(s => s.Slot).ToList();

    /// <summary>
    /// <c>QuestInfoPanel::Update</c> S 00627650: the quests of the quest lines, the slots in use and visible that were filled more
    /// than 10 ticks before <see cref="Now"/>, by the tick they were filled (<c>Quest_FindNextTimestampAfter</c> S 00627570,
    /// ascending), slots of one tick in slot order.
    /// </summary>
    public IReadOnlyList<QuestChanged> Lines() => slots.Values
        .Where(s => s.Kind != 2 && s.Visible && (uint)s.StartTick + 10u < (uint)Now)
        .OrderBy(s => (uint)s.StartTick).ThenBy(s => s.Slot).ToList();
}

/// <summary>
/// The quest log (<c>nMenu::QuestLog</c>, <c>menuingame.xml &lt;questlog&gt;</c>, 370 × 492 centred, <c>ui_ingame6 4 4 370 492</c>;
/// ingame-ui.md §3.8.4), opened and closed by <c>btQuests</c> right of the minimap (its <c>!</c> picture <c>ui_ingame
/// 912 624 44 45</c>, hotkey <c>q</c>; <c>Game::OnButtonClick</c> S 005eb850: the log's show or hide by its visibility) and closed
/// by <c>closeButton</c> (<c>NormalDialog_CloseButton</c>, hotkey 27: Esc). Its labels <c>lbHeadline</c> (<c>!QUESTLOG</c>,
/// Head_Garamond), <c>lbQuests</c>, <c>lbStatus</c>, <c>lbDesc</c> come from the layout. <c>QuestLog::LoadFromXml</c> S 005ea3e0
/// shows the picture <c>Difficulty&lt;N&gt;</c> (72 × 72 at 285, 404, <c>ui_ingame5</c>, with its tooltip) of the local player's
/// value at <c>Player +0xec</c> (<see cref="IPlayerView.State"/>, the start resources or the campaign difficulty).
/// <para>
/// The list (<c>questlist</c>, a <c>ListBox2</c> of 300 × 103 at 40, 100, clipped) is rebuilt from the quest slots
/// (<see cref="QuestBook.Listed"/>, <c>RebuildList</c> S 005ea100); <c>ListBox2::LayoutItems</c> S 004b8880 stacks its items one
/// under the other by their heights, each at its own x. Where the kind changes a header item is added from the list's member
/// <c>item</c> (a button of 0 × 20, its text left-aligned in Subline_Garamond: <c>!MAIN QUESTS</c> / <c>!SUB QUESTS</c>, not
/// selectable); each quest is a clone of <c>questitemtemplate</c> (a check button of 270 × 20, normal <c>ui_menus 10 10 11 11</c>,
/// hover <c>32 784 16 26</c>, marked <c>353 937 382 26</c>) whose <c>name</c> (Body_Arial, 25 pixels in) is the quest's title in
/// red when failed, green when finished, else white, with <c>iconFinished</c> (<c>t_v</c>) or <c>iconFailed</c> (<c>t_x</c>)
/// shown (<c>QuestLog_FillQuestItem</c> S 005e9c90). A click on a row marks it and shows the text of the key
/// <c>&lt;title&gt;_desc</c> in <c>description</c> (270 × 180 at 40, 244, wrapped; <c>ShowQuestDescription</c> S 005e9f40). The
/// list's <c>slider</c> and the description's <c>descslider</c> (disabled in the layout) are <see cref="UiScrollBar"/>s of the
/// template <c>ChatScrollbar</c>.
/// </para>
/// </summary>
public sealed partial class QuestLogPanel : Control
{
    readonly UiBuilder ui = null!;
    readonly UiElement element = null!;
    readonly QuestBook book = null!;
    readonly VBoxContainer rows = null!;
    readonly Label? description;
    readonly Control panel = null!;
    int selected = -1;

    public QuestLogPanel() { }

    /// <param name="ui">builds the members</param>
    /// <param name="panel">the built <c>questlog</c> (its picture, place and labels)</param>
    /// <param name="e">its element</param>
    /// <param name="book">the quest slots</param>
    /// <param name="difficulty">the local player's <c>Player +0xec</c></param>
    public QuestLogPanel(UiBuilder ui, Control panel, UiElement e, QuestBook book, int difficulty)
    {
        Name = "questLog";
        this.ui = ui;
        this.panel = panel;
        element = e;
        this.book = book;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        panel.AddChild(this);
        panel.MouseFilter = MouseFilterEnum.Stop;
        if (panel.FindChild("closeButton", true, false) is BaseButton close) close.Pressed += Close;
        // Dialog::OnMouseButton1Down S 0060e440: a right click on the dialog closes it unless a fade runs
        // [TODO] S 0060e440: the leftover debug dump of the widget tree to C:\test.txt is not reproduced
        panel.GuiInput += ev =>
        {
            if (ev is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } || Fading) return;
            panel.AcceptEvent();
            Close();
        };
        var list = e.Child("questlist");
        var r = list.Rect(panel.Size, ui.Screen);
        var area = new Control { Name = "questlist", Position = r.Position, Size = r.Size, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(area);
        // the container (270 wide) scrolls inside the clipped list
        var container = list.Child("container");
        float width = container.Exists ? container.Rect(r.Size, ui.Screen).Size.X : r.Size.X;
        var scroll = new ScrollContainer
        {
            Name = "container", Size = new Vector2(width, r.Size.Y), ClipContents = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        rows = new VBoxContainer { Name = "rows", MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(width, 0) };
        rows.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(rows);
        area.AddChild(scroll);
        if (list.Child("slider").Exists) _ = new UiScrollBar(ui, list.Child("slider"), area, scroll);
        description = panel.FindChild("description", true, false) is Control d ? d.GetNodeOrNull<Label>("Text") : null;
        if (description is not null)
        {
            description.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            description.Text = "";
        }
        // descslider: drawn, but disabled with its throttle hidden in the shipped layout; the description does not scroll
        if (e.Child("descslider").Exists) _ = new UiScrollBar(ui, e.Child("descslider"), panel, null);
    }

    /// <summary>
    /// The rows shown: a header's key, or a quest's title key.
    /// </summary>
    public IEnumerable<string> RowTexts => rows.GetChildren().OfType<Control>().Select(c => c.GetMeta("row", "").AsString());

    /// <summary>
    /// Rebuilds the list when the quests changed (<c>RebuildList</c> S 005ea100 runs when the log is shown and on every quest
    /// event the log hears [inferred]).
    /// </summary>
    public override void _Process(double delta)
    {
        if (book.TakeChanged() || rows.GetChildCount() == 0 && book.Listed().Count > 0) Rebuild();
    }

    /// <summary>
    /// The close button and Esc (<c>closeButton</c>, hotkey 27, while the log is shown).
    /// </summary>
    public void Close()
    {
        // Panel_HideIfActive_vt2c S 0060e390: faded out over 0.2 s (FadeOut S 0049fe70)
        if (!panel.Visible) return;
        fade?.Kill();
        closing = true;
        fade = panel.CreateTween();
        fade.TweenProperty(panel, "modulate:a", 0f, FadeSeconds);
        fade.TweenCallback(Callable.From(() =>
        {
            panel.Visible = false;
            closing = false;
        }));
    }

    /// <summary>
    /// <c>Panel_ShowIfHidden_BringToFront</c> S 0060e350 (<c>btQuests</c>, q): when hidden or fading, faded in over 0.2 s from
    /// its current opacity (or 0 when hidden; <c>nUi_FadeInObject</c> S 004c3d50); brought to the front; the list rebuilt.
    /// </summary>
    public void Open()
    {
        if (!panel.Visible || closing)
        {
            float from = panel.Visible ? panel.Modulate.A : 0f;
            fade?.Kill();
            closing = false;
            panel.Visible = true;
            panel.Modulate = new Color(1, 1, 1, from);
            fade = panel.CreateTween();
            fade.TweenProperty(panel, "modulate:a", 1f, FadeSeconds);
        }
        panel.GetParent()?.MoveChild(panel, -1);
        Rebuild();
    }

    /// <summary>
    /// The log's fades (S 0060e350, S 0060e390: 0.2 s).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    Tween? fade;
    bool closing;

    /// <summary>
    /// A fade of the log runs.
    /// </summary>
    public bool Fading => fade is { } f && f.IsValid() && f.IsRunning();

    /// <summary>
    /// The log is visible, also while it fades out (<c>btQuests</c> closes it then, else opens it).
    /// </summary>
    public bool IsOpen => panel.Visible;

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (!panel.Visible || !e.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        // closeButton's hotkey 27 clicks it (HandleHotkey S 0049ffc0): uiClick0 first
        Sadk.Presentation.Audio.UiSounds.HotkeyClick(panel.FindChild("closeButton", true, false) as BaseButton);
        Close();
    }

    /// <summary>
    /// The list rebuilt from the book.
    /// </summary>
    public void Rebuild()
    {
        foreach (var c in rows.GetChildren())
        {
            rows.RemoveChild(c);
            c.QueueFree();
        }
        int lastKind = 2;
        var template = element.Child("questitemtemplate");
        var header = element.Child("questlist").Child("item");
        foreach (var q in book.Listed())
        {
            int kind = q.Kind == 0 ? 0 : 1;
            if (kind != lastKind)
            {
                lastKind = kind;
                string key = kind == 0 ? "!MAIN QUESTS" : "!SUB QUESTS";
                rows.AddChild(Header(header, key));
            }
            var size = template.Rect(Vector2.Zero, ui.Screen).Size;
            // the row in a holder of its height, so the list's box keeps the row's own place and size
            var row = (UiButton)ui.Build(template, rows, size, "button");
            row.Name = $"quest{q.Slot}";
            row.Visible = true;
            row.CustomMinimumSize = size;
            row.SetMeta("row", q.Id);
            if (row.FindChild("name", false, false) is Control name && name.GetNodeOrNull<Label>("Text") is { } label)
            {
                label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
                label.Text = Locale.FetchMap(q.Id);
                // QuestLog_FillQuestItem S 005e9c90: red when failed, green when finished, else white
                label.SelfModulate = q.Failed ? new Color(1, 0, 0) : q.Finished ? new Color(0, 1, 0) : Colors.White;
            }
            if (row.FindChild("iconFinished", false, false) is Control done) done.Visible = q.Finished;
            if (row.FindChild("iconFailed", false, false) is Control failed) failed.Visible = q.Failed;
            int slot = q.Slot;
            string id = q.Id;
            row.Marked = slot == selected;
            row.Pressed += () => Select(slot, id);
        }
        // [TODO] S 005ea100: the end of RebuildList enables the list's slider by the list's state (vtbl call != 0x7fffffff);
        // the bar here is always enabled
    }

    // a header item: the list's member item (a button, style 12) with its text left-aligned at its caption point
    // (LayoutCaption S 004afa10: the button's centre less 0.001 of the screen height), not selectable (+0x100 = 0)
    Control Header(UiElement item, string key)
    {
        var size = item.Rect(Vector2.Zero, ui.Screen).Size;
        var holder = new Control { Name = "header", CustomMinimumSize = new Vector2(0, size.Y), MouseFilter = MouseFilterEnum.Ignore };
        holder.SetMeta("row", key);
        var h = (UiButton)ui.Build(item, holder, size, "button");
        h.Visible = true;
        h.MouseFilter = MouseFilterEnum.Ignore;
        h.Disabled = true;
        var label = h.Label ?? UiBuilder.Text(h, new UiText("", "Subline_Garamond", null, "left", Vector2.Zero, Vector2.Zero, false), centred: false);
        // RebuildList sets the font by name (SetFontByName "Subline_Garamond")
        UiFonts.StyleLayout(label, "Subline_Garamond");
        label.Text = key;
        return holder;
    }

    /// <summary>
    /// A click on a quest row: it is marked and its description (<c>&lt;title&gt;_desc</c>) shown.
    /// </summary>
    public void Select(int slot, string id)
    {
        selected = slot;
        foreach (var b in rows.GetChildren().OfType<UiButton>()) b.Marked = b.Name == $"quest{slot}";
        if (description is not null) description.Text = Locale.FetchMap(id + "_desc");
    }
}
