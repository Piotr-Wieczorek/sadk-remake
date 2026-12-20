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
    int version;
    (int Version, int Now) linesAt = (-1, 0);
    // the quest lines' list, filled again in place when it is made again (Lines)
    readonly List<QuestChanged> lines = new();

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
        version++;
        Advance(tick);
    }

    /// <summary>
    /// The tick of a record (every record, with or without a quest change).
    /// </summary>
    public void Advance(int tick)
    {
        if (tick > Now) Now = tick;
    }

    /// <summary>
    /// A slot's last state, or null.
    /// </summary>
    public QuestChanged? Slot(int slot) => slots.GetValueOrDefault(slot);

    /// <summary>
    /// <c>QuestLog::RebuildList</c> S 005ea100: the slots in use (kind ≠ 2) that are visible, taken in slot order and sorted by
    /// <c>std::_Sort_QuestByKindOrder</c> S 005e9bc0 (<see cref="MsvcSort"/>) with <c>less(a, b)</c> = kind 0 against any
    /// other kind decides (main quests first), else the tick they were filled, unsigned (<c>Quest +0x54</c>). [known] With 32 or
    /// fewer the sort is the stable insertion sort, so ties stay in slot order; with more the partition reorders ties as the
    /// original's does.
    /// </summary>
    public IReadOnlyList<QuestChanged> Listed()
    {
        var list = slots.Values.Where(s => s.Kind != 2 && s.Visible).OrderBy(s => s.Slot).ToList();
        MsvcSort.Sort(list, ListedBefore);
        return list;
    }

    /// <summary>
    /// The quest log's order (the comparator inlined in <c>_Med3</c> S 005e94b0 and <c>_Insertion_sort</c> S 005e9710).
    /// </summary>
    public static bool ListedBefore(QuestChanged a, QuestChanged b) =>
        (a.Kind == 0) != (b.Kind == 0) ? a.Kind == 0 : (uint)a.StartTick < (uint)b.StartTick;

    /// <summary>
    /// <c>QuestInfoPanel::Update</c> S 00627650: the quests of the quest lines, the slots in use and visible that were filled more
    /// than 10 ticks before <see cref="Now"/>, by the tick they were filled (<c>Quest_FindNextTimestampAfter</c> S 00627570,
    /// ascending), slots of one tick in slot order. Made again only after a change or a new tick (the quest lines ask every
    /// frame). The list is the book's own, filled again in place: read it before the next call.
    /// </summary>
    public IReadOnlyList<QuestChanged> Lines()
    {
        if (linesAt == (version, Now)) return lines;
        linesAt = (version, Now);
        lines.Clear();
        foreach (var s in slots.Values)
            if (s.Kind != 2 && s.Visible && (uint)s.StartTick + 10u < (uint)Now) lines.Add(s);
        // a slot is in the book once, so the tick and the slot order every pair: no tie for the sort to keep
        lines.Sort(ByStartThenSlot);
        return lines;
    }

    static readonly Comparison<QuestChanged> ByStartThenSlot = (a, b) =>
        ((uint)a.StartTick).CompareTo((uint)b.StartTick) is var c and not 0 ? c : a.Slot.CompareTo(b.Slot);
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
/// The list (<c>questlist</c>, a <c>ListBox2</c> of 300 × 103 at 40, 100, clipped; <see cref="UiList"/>) is rebuilt from the quest
/// slots (<see cref="QuestBook.Listed"/>, <c>RebuildList</c> S 005ea100); <c>ListBox2::LayoutItems</c> S 004b8880 stacks its items
/// one under the other by their heights, each at its own x. Where the kind changes a header item is added from the list's member
/// <c>item</c> (a button of 0 × 20, its text left-aligned in Subline_Garamond: <c>!MAIN QUESTS</c> / <c>!SUB QUESTS</c>, not
/// selectable); each quest is a clone of <c>questitemtemplate</c> (a check button of 270 × 20, normal <c>ui_menus 10 10 11 11</c>,
/// hover <c>32 784 16 26</c>, marked <c>353 937 382 26</c>) whose <c>name</c> (Body_Arial, 25 pixels in) is the quest's title in
/// red when failed, green when finished, else white, with <c>iconFinished</c> (<c>t_v</c>) or <c>iconFailed</c> (<c>t_x</c>)
/// shown (<c>QuestLog_FillQuestItem</c> S 005e9c90). A click on a row marks it and shows the text of the key
/// <c>&lt;title&gt;_desc</c> in <c>description</c> (270 × 180 at 40, 244, wrapped; <c>ShowQuestDescription</c> S 005e9f40). The
/// list's <c>slider</c> and the description's <c>descslider</c> (disabled in the layout) are index sliders
/// (<see cref="UiSliderEx"/>) of the template <c>ChatScrollbar</c>.
/// </para>
/// </summary>
public sealed partial class QuestLogPanel : Control
{
    readonly UiBuilder ui = null!;
    readonly UiElement element = null!;
    readonly QuestBook book = null!;
    readonly UiList rows = null!;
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
        // the list (QuestLog +0x288, a ListBox2 loaded from "questlist" by QuestLog::LoadFromXml S 005ea3b0): clipped by its own
        // clipping="true", its slider the member slider (template ChatScrollbar); QuestLog::Update steps it (Picture::Update
        // first) before the rows are filled again
        var listElement = e.Child("questlist");
        var r = listElement.Rect(panel.Size, ui.Screen);
        rows = new UiList { Name = "questlist", Position = r.Position, Size = r.Size, StepsByOwner = true };
        AddChild(rows);
        rows.Setup(ui, listElement);
        description = panel.FindChild("description", true, false) is Control d ? d.GetNodeOrNull<Label>("Text") : null;
        if (description is not null)
        {
            description.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            description.Text = "";
        }
        // descslider (QuestLog +0x1fd0, a SliderEx): disabled in the shipped layout. Its <throttle visible="false"> does not
        // name the member Throttle (FindChild S 006e7980 is case-sensitive), so the template's throttle shows, at the top (count
        // 1 from ChatScrollbar's SnapCount)
        // [TODO] S 005ea3b0: the description's scrolling by descslider (nothing moves it while it is disabled)
        if (e.Child("descslider") is { Exists: true } desc) ui.Build(desc, panel, panel.Size, "sliderex");
        // QuestLog::LoadFromXml S 005ea3e0: the child named "Difficulty" + the local player's Player +0xec (FindObjectByName
        // over the log's tree) shown; Difficulty0..3 are hidden by their template, a value without a child shows none
        if (panel.FindChild($"Difficulty{difficulty.ToString(System.Globalization.CultureInfo.InvariantCulture)}", true, false) is Control shown)
            shown.Visible = true;
        // QuestLog::LoadFromXml S 005ea3b0 ends with RebuildList (S 005ea4f1)
        Rebuild();
    }

    /// <summary>
    /// The rows shown: a header's key, or a quest's title key.
    /// </summary>
    public IEnumerable<string> RowTexts => rows.Items.Select(c => c.GetMeta("row", "").AsString());

    /// <summary>
    /// <c>QuestLog::Update</c> S 005e9ef0: while the log is visible, every slot in use and visible (kind ≠ 2, <c>+0x4c</c>) that
    /// has a row is filled again (<c>RefreshQuestItem</c> S 005e9e80 → <c>QuestLog_FillQuestItem</c> S 005e9c90) on every frame:
    /// the title's colour and the icons follow the quest live, but rows are neither added, removed nor reordered. [known] The
    /// list itself is rebuilt only when the log is shown (<see cref="Open"/>, S 005ea3a0) and once when it is loaded (S 005ea4f1),
    /// the only callers of <c>RebuildList</c> S 005ea100.
    /// </summary>
    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // Picture::Update first: the list's own update (ListBox2::Update S 004b8590) runs under it
        rows.Step();
        if (!panel.Visible) return;
        for (int slot = 0; slot < QuestSlots; slot++)
        {
            if (book.Slot(slot) is not { Kind: not 2, Visible: true } q) continue;
            if (rows.Items.OfType<UiButton>().FirstOrDefault(b => b.Name == $"quest{slot}") is { } row) Fill(row, q);
        }
    }

    /// <summary>
    /// The quest slots (<c>NLogic::Quests</c>, 40 of 0x58 bytes; the loops of S 005ea100 and S 005e9ef0).
    /// </summary>
    public const int QuestSlots = 40;

    /// <summary>
    /// The close button and Esc (<c>closeButton</c>, hotkey 27, while the log is shown).
    /// </summary>
    public void Close()
    {
        // Panel_HideIfActive_vt2c S 0060e390: faded out over 0.2 s (FadeOut S 0049fe70)
        UiFader.Of(panel).Out(FadeSeconds);
    }

    /// <summary>
    /// <c>Panel_ShowIfHidden_BringToFront</c> S 0060e350 (<c>btQuests</c>, q): when hidden or fading, faded in over 0.2 s from
    /// its current opacity (or 0 when hidden; <c>nUi_FadeInObject</c> S 004c3d50); brought to the front; the list rebuilt.
    /// </summary>
    public void Open()
    {
        if (!UiFader.Of(panel).IsOpen) UiFader.Of(panel).In(FadeSeconds);
        panel.GetParent()?.MoveChild(panel, -1);
        Rebuild();
    }

    /// <summary>
    /// The log's fades (S 0060e350, S 0060e390: 0.2 s).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    /// <summary>
    /// A fade of the log runs.
    /// </summary>
    public bool Fading => UiFader.Of(panel).Fading;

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
        rows.Clear();
        // a header wherever the quest's kind (Quest +4) differs from the previous row's, starting from 2: the kind itself is
        // compared, so two sub-quest kinds next to each other each get a "!SUB QUESTS" header (S 005ea100)
        int lastKind = 2;
        var template = element.Child("questitemtemplate");
        var header = element.Child("questlist").Child("item");
        foreach (var q in book.Listed())
        {
            if (q.Kind != lastKind)
            {
                lastKind = q.Kind;
                string key = q.Kind == 0 ? "!MAIN QUESTS" : "!SUB QUESTS";
                rows.AddItem(Header(header, key));
            }
            // a clone of questitemtemplate parented to the list (SetParent), filled, then added (AddItem S 004b9070)
            var row = (UiButton)ui.Build(template, rows, rows.Size, "button");
            row.Name = $"quest{q.Slot}";
            row.SetMeta("row", q.Id);
            Fill(row, q);
            int slot = q.Slot;
            string id = q.Id;
            row.Marked = slot == selected;
            row.Pressed += () => Select(slot, id);
            rows.AddItem(row);
        }
        // the end of RebuildList: the slider enabled while the list has a count (GetCount != 0x7fffffff)
        if (rows.Slider is { } slider) slider.State.Enabled = rows.Scroll.Count != SliderExState.Unlimited;
    }

    // QuestLog_FillQuestItem S 005e9c90: the title localised, red when failed, green when finished, else white; iconFinished
    // and iconFailed by the quest's state; the row shown
    static void Fill(UiButton row, QuestChanged q)
    {
        if (row.FindChild("name", false, false) is Control name && name.GetNodeOrNull<Label>("Text") is { } label)
        {
            label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            var text = Locale.FetchMap(q.Id);
            if (label.Text != text) label.Text = text;
            label.SelfModulate = q.Failed ? new Color(1, 0, 0) : q.Finished ? new Color(0, 1, 0) : Colors.White;
        }
        if (row.FindChild("iconFinished", false, false) is Control done) done.Visible = q.Finished;
        if (row.FindChild("iconFailed", false, false) is Control failed) failed.Visible = q.Failed;
        row.Visible = true;
    }

    // a header item: the list's member item (a button, style 12) with its text left-aligned at its caption point
    // (LayoutCaption S 004afa10: the button's centre less 0.001 of the screen height), not selectable (+0x100 = 0)
    Control Header(UiElement item, string key)
    {
        var size = item.Rect(Vector2.Zero, ui.Screen).Size;
        var holder = new Control { Name = "header", Size = size, MouseFilter = MouseFilterEnum.Ignore };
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
        foreach (var b in rows.Items.OfType<UiButton>()) b.Marked = b.Name == $"quest{slot}";
        if (description is not null) description.Text = Locale.FetchMap(id + "_desc");
    }
}
