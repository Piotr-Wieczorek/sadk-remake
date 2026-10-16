using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Presentation.Ui;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The quest slots as the presentation sees them (<c>NLogic::Quests</c>, 40 slots; quests-sacrifices-stats.md §2.1): the state
/// each <see cref="QuestChanged"/> carries, and the tick a slot was filled (<c>Quest +0x54</c>, the order key of the quest log,
/// taken as the tick of the event that put the slot in use [inferred: the event is raised when the slot is filled]).
/// </summary>
public sealed class QuestBook
{
    readonly Dictionary<int, (QuestChanged State, int Started)> slots = new();

    /// <summary>
    /// The book changed since the last <see cref="TakeChanged"/>.
    /// </summary>
    public bool Changed { get; private set; }

    public void Note(QuestChanged q, int tick)
    {
        int started = slots.TryGetValue(q.Slot, out var old) && old.State.Kind != 2 ? old.Started : tick;
        slots[q.Slot] = (q, started);
        Changed = true;
    }

    /// <summary>
    /// The slots as the world holds them when the HUD is built (the victory code fills slot 0 before the first published
    /// record), with the tick each was filled (<c>QuestSlot.StartTick</c>).
    /// </summary>
    public void Seed(QuestChanged q, int started)
    {
        slots[q.Slot] = (q, started);
        Changed = true;
    }

    public bool TakeChanged()
    {
        bool c = Changed;
        Changed = false;
        return c;
    }

    /// <summary>
    /// <c>QuestLog::RebuildList</c> S 005ea100: the slots in use (kind ≠ 2) that are visible, main quests (kind 0) first, then
    /// by the tick they were filled (<c>_Sort_QuestByKindOrder</c>; ties by slot [inferred: <c>std::sort</c> is not stable]).
    /// </summary>
    public IReadOnlyList<QuestChanged> Listed() => slots.Values.Where(s => s.State.Kind != 2 && s.State.Visible)
        .OrderBy(s => s.State.Kind == 0 ? 0 : 1).ThenBy(s => s.Started).ThenBy(s => s.State.Slot).Select(s => s.State).ToList();
}

/// <summary>
/// The quest log (<c>nMenu::QuestLog</c>, <c>menuingame.xml &lt;questlog&gt;</c>, 370 × 492 centred, <c>ui_ingame6 4 4 370 492</c>;
/// ingame-ui.md §3.8.4), opened and closed by <c>btQuests</c> right of the minimap (its <c>!</c> picture <c>ui_ingame
/// 912 624 44 45</c>, key q; <c>Game::OnButtonClick</c> S 005eb850: the log's show or hide by its visibility) and closed by
/// <c>closeButton</c> (Esc). Its labels <c>lbHeadline</c> (<c>!QUESTLOG</c>, Head_Garamond), <c>lbQuests</c>, <c>lbStatus</c>,
/// <c>lbDesc</c> come from the layout; the list (<c>questlist</c>, 300 × 103 at 40, 100, clipped) is rebuilt from the quest
/// slots (<see cref="QuestBook.Listed"/>, S 005ea100): a header row <c>!MAIN QUESTS</c> / <c>!SUB QUESTS</c> in Subline_Garamond
/// where the kind changes, then one row per quest from <c>questitemtemplate</c> (270 × 20) whose <c>name</c> is the quest's
/// title in red when failed, green when finished, else white, with <c>iconFinished</c> (<c>t_v</c>) or <c>iconFailed</c>
/// (<c>t_x</c>) shown (<c>QuestLog_FillQuestItem</c> S 005e9c90). A click on a row marks it and shows the text of the key
/// <c>&lt;title&gt;_desc</c> in <c>description</c> (270 × 180 at 40, 244, wrapped).
/// <para>
/// Not built: the description's scroll bar <c>descslider</c> and the list's <c>slider</c> (Godot's scrolling stands in), the
/// <c>Difficulty&lt;N&gt;</c> picture of the player's difficulty (the remake's session has no difficulty yet).
/// </para>
/// </summary>
public sealed partial class QuestLogPanel : Control
{
    readonly UiBuilder ui = null!;
    readonly UiElement element = null!;
    readonly QuestBook book = null!;
    readonly VBoxContainer rows = null!;
    readonly Label? description;
    int selected = -1;

    public QuestLogPanel() { }

    /// <param name="ui">builds the members</param>
    /// <param name="panel">the built <c>questlog</c> (its picture, place and labels)</param>
    /// <param name="e">its element</param>
    /// <param name="book">the quest slots</param>
    public QuestLogPanel(UiBuilder ui, Control panel, UiElement e, QuestBook book)
    {
        Name = "questLog";
        this.ui = ui;
        element = e;
        this.book = book;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        panel.AddChild(this);
        panel.MouseFilter = MouseFilterEnum.Stop;
        if (panel.FindChild("closeButton", true, false) is BaseButton close) close.Pressed += () => panel.Visible = false;
        var list = e.Child("questlist");
        var r = list.Rect(panel.Size, ui.Screen);
        var scroll = new ScrollContainer
        {
            Name = "questlist", Position = r.Position, Size = r.Size, ClipContents = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        rows = new VBoxContainer { Name = "rows", MouseFilter = MouseFilterEnum.Ignore };
        rows.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(rows);
        AddChild(scroll);
        description = panel.FindChild("description", true, false) is Control d ? d.GetNodeOrNull<Label>("Text") : null;
        if (description is not null)
        {
            var wrap = e.Child("description").Child("text").Pair("wrapSize") ?? new Vector2(270, 200);
            description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            description.CustomMinimumSize = new Vector2(wrap.X, 0);
            description.Size = new Vector2(wrap.X, description.Size.Y);
            description.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            description.Text = "";
        }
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
    /// The list rebuilt from the book.
    /// </summary>
    public void Rebuild()
    {
        foreach (var c in rows.GetChildren()) c.QueueFree();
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
                var h = new Label { Name = "header", Text = key, CustomMinimumSize = new Vector2(0, header.Rect(Vector2.Zero, ui.Screen).Size.Y) };
                if (BuildMode.BuildMenuLayout.Font("Subline_Garamond") is { } role) UiFonts.Style(h, role);
                h.SetMeta("row", key);
                rows.AddChild(h);
            }
            var size = template.Rect(Vector2.Zero, ui.Screen).Size;
            var row = new Button { Name = $"quest{q.Slot}", Flat = true, CustomMinimumSize = size, ToggleMode = true, FocusMode = FocusModeEnum.None };
            row.SetMeta("row", q.Id);
            var name = ui.Build(template.Child("name"), row, size);
            name.MouseFilter = MouseFilterEnum.Ignore;
            if (name.GetNodeOrNull<Label>("Text") is { } label)
            {
                label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
                label.Text = Locale.FetchMap(q.Id);
                // QuestLog_FillQuestItem S 005e9c90: red when failed, green when finished, else white
                label.SelfModulate = q.Failed ? new Color(1, 0, 0) : q.Finished ? new Color(0, 1, 0) : Colors.White;
            }
            Icon(row, "t_v", q.Finished, size);
            Icon(row, "t_x", q.Failed, size);
            int slot = q.Slot;
            string id = q.Id;
            row.ButtonPressed = slot == selected;
            row.Pressed += () => Select(slot, id);
            rows.AddChild(row);
        }
    }

    // iconFinished / iconFailed: the questlog's own templates t_v and t_x (18 × 17), right-aligned with offset −3, at y 2
    void Icon(Control row, string template, bool shown, Vector2 rowSize)
    {
        var t = element.Child(template);
        var picture = ui.Picture(t.Child("shape").Attr("texture"), t.Child("shape").Attr("mapping"));
        if (picture is null) return;
        var size = t.Rect(Vector2.Zero, ui.Screen).Size;
        var icon = new TextureRect
        {
            Name = template == "t_v" ? "iconFinished" : "iconFailed", Texture = picture, Visible = shown,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore, Size = size, Position = new Vector2(rowSize.X - size.X - 3, 2),
        };
        row.AddChild(icon);
    }

    /// <summary>
    /// A click on a quest row: it is marked and its description (<c>&lt;title&gt;_desc</c>) shown.
    /// </summary>
    public void Select(int slot, string id)
    {
        selected = slot;
        foreach (var b in rows.GetChildren().OfType<Button>()) b.ButtonPressed = b.Name == $"quest{slot}";
        if (description is not null) description.Text = Locale.FetchMap(id + "_desc");
    }
}
