using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// A drop-down of the game screen's top bar (<c>nUi::DropDownMenu</c>, constructor S 004b3160, <c>LoadFromXml</c> S 004b36e0, with
/// template <c>combobox</c> of <c>templates.xml</c>; <c>cbMessages</c> and <c>cbMenu</c> of <c>menuingame.xml</c>, ingame-ui.md §3.4,
/// §3.8.8): the member <c>button</c> (<c>ui_ingame 8 0 124 32</c>, hover <c>264 0 124 32</c>; its caption in the button's
/// <c>font</c>, Subline_Garamond) with its fixed text (<c>!MESSAGES</c>, <c>MENU</c>; a drop-down menu has no chosen entry)
/// toggles a list of the entries <c>string0..</c> (<c>size</c> of them), one row per entry from the member <c>item</c>
/// (<c>8 39 120 18</c>, hover <c>136 39 120 18</c>, marked <c>mapping_marked</c>; caption in Body_Arial). <c>LayoutItems</c>
/// S 004b29c0 and <c>AddItem</c> S 004b32a0 put the rows at x 0 of the box, the first <c>dropdownoffset</c> below its top, each
/// the item's height below the last, and move a list that would reach below the screen's bottom up by the overflow
/// (<see cref="UiCombo.LiftAboveScreenBottom"/>). <c>Open</c> S 004b2690 shows the rows and brings the box to the front (the button is not
/// marked). A click on a row tells the listeners its index and closes the list (<c>OnChildClicked</c> S 004b38b0), a check
/// list's as well; a click beside the open list closes it (<c>DispatchMouseDown</c> S 004b2790), and so does any key-down
/// (<c>OnKeyDown</c> S 004b2770, the key going on). A check list
/// (<see cref="Checks"/>) marks its entries: a click flips the entry's mark, and every entry's text is white when marked, else
/// (0.8, 0.8, 0.8) (<c>Messages::OnFilterButtonToggled</c> S 005f8e80).
/// <para>
/// The click beside the list: the original closes the list and returns 0 ([known] <c>DropDownMenu::DispatchMouseDown</c>
/// S 004b2790); <c>Open</c> S 004b2690 captured the input, so <c>Root::HandleInputEvent</c> S 0049141a gives the click to the box
/// alone, and <c>CApplicationEx::HandleWindowMessage</c> S 00401f30 discards Root's result and feeds <c>GameAction</c> regardless.
/// The remake takes it (a stated deviation).
/// </para>
/// </summary>
public sealed partial class HudDropDown : Control
{
    readonly UiBuilder ui = null!;
    readonly UiElement element = null!;
    readonly List<string> entries = new();
    readonly List<bool> marks = new();
    readonly List<bool> enabled = new();
    readonly float dropOffset;
    UiButton? button;
    Control? list;

    /// <summary>
    /// The entries are check entries (<c>cbMessages</c>).
    /// </summary>
    public bool Checks { get; }

    /// <summary>
    /// An entry was clicked: its index, and for a check list its new mark.
    /// </summary>
    public event Action<int, bool>? Chosen;

    public HudDropDown() { }

    /// <param name="ui">builds the members</param>
    /// <param name="e">the layout's element (its template <c>combobox</c> included)</param>
    /// <param name="checks">the entries are check entries, all marked at first (S 005ecaf0 marks the seven filters)</param>
    public HudDropDown(UiBuilder ui, UiElement e, bool checks)
    {
        this.ui = ui;
        element = e;
        Checks = checks;
        Name = e.Name;
        MouseFilter = MouseFilterEnum.Ignore;
        dropOffset = e.Float("dropdownoffset", 0);
        int size = e.Int("size", 0);
        for (int i = 0; i < size; i++)
        {
            entries.Add(e.Attr($"string{i}") ?? "");
            marks.Add(checks);
            enabled.Add(true);
        }
    }

    /// <summary>
    /// Builds the button once the drop-down stands in its place.
    /// </summary>
    public void Build()
    {
        button = (UiButton)ui.Build(element.Child("button"), this, Size, "button");
        button.Name = "button";
        button.Pressed += Toggle;
    }

    /// <summary>
    /// The entries' texts (text keys).
    /// </summary>
    public IReadOnlyList<string> Entries => entries;

    /// <summary>
    /// An entry's mark (check lists).
    /// </summary>
    public bool IsMarked(int index) => index >= 0 && index < marks.Count && marks[index];

    /// <summary>
    /// Whether the list is open.
    /// </summary>
    public bool IsOpen => list is not null;

    /// <summary>
    /// Removes an entry (<c>Game::LoadFromXml</c> S 005ecaf0 takes <c>!Save</c> and <c>!Load</c> out of <c>cbMenu</c> outside the
    /// offline role).
    /// </summary>
    public void RemoveAt(int index)
    {
        if (index < 0 || index >= entries.Count) return;
        entries.RemoveAt(index);
        marks.RemoveAt(index);
        enabled.RemoveAt(index);
    }

    /// <summary>
    /// Puts an entry (its text key) back at the index, enabled and unmarked (a menu that follows the match's state: <c>cbMenu</c>'s
    /// <c>!Load</c> for the machine that comes to host a network match).
    /// </summary>
    public void Insert(int index, string text)
    {
        index = Math.Clamp(index, 0, entries.Count);
        entries.Insert(index, text);
        marks.Insert(index, Checks);
        enabled.Insert(index, true);
    }

    /// <summary>
    /// Replaces the entries (their text keys), each enabled and unmarked (a check list's marked); an open list closes.
    /// </summary>
    public void SetEntries(IReadOnlyList<string> texts)
    {
        Close();
        entries.Clear();
        marks.Clear();
        enabled.Clear();
        foreach (var text in texts)
        {
            entries.Add(text);
            marks.Add(Checks);
            enabled.Add(true);
        }
    }

    /// <summary>
    /// Draws an entry greyed and ignores its clicks (the remake's entries whose panel is not built yet).
    /// </summary>
    public void Disable(int index)
    {
        if (index >= 0 && index < enabled.Count) enabled[index] = false;
    }

    /// <summary>
    /// Opens or closes the list (the button's click).
    /// </summary>
    public void Toggle()
    {
        if (list is not null) { Close(); return; }
        Open();
    }

    /// <summary>
    /// A click on an entry (the row's, or an unattended run's).
    /// </summary>
    public void Choose(int index)
    {
        if (index < 0 || index >= entries.Count || !enabled[index]) return;
        if (Checks) marks[index] = !marks[index];
        // OnChildClicked S 004b38b0: the listeners, then Close
        Chosen?.Invoke(index, marks[index]);
        Close();
    }

    void Open()
    {
        var layer = GetParent<Control>() ?? this;
        // a full-screen catcher under the rows: a click beside them closes the list
        var catcher = new Control { Name = Name + "List", MouseFilter = MouseFilterEnum.Stop };
        catcher.SetAnchorsPreset(LayoutPreset.FullRect);
        catcher.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { Pressed: true }) Close();
        };
        layer.AddChild(catcher);
        list = catcher;
        var item = element.Child("item");
        // [TODO] S 004b38b0: the header click notifies the drop-down's "opened" observers (+0x288) first; their listeners
        // were not traced
        var at = GetGlobalRect().Position - layer.GetGlobalRect().Position + new Vector2(0, dropOffset);
        var rows = new List<Control>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            int index = i;
            var row = (UiButton)ui.Build(item, catcher, Size, "button");
            rows.Add(row);
            row.Name = $"item{i}";
            row.Visible = true;
            row.Position = at + new Vector2(0, i * row.Size.Y);
            row.Marked = Checks && marks[i];
            var label = row.Label ?? UiBuilder.Text(row, new UiText("", null, null, "center", Vector2.Zero, Vector2.Zero, false), centred: true);
            label.Text = entries[i];
            if (Checks) label.SelfModulate = marks[i] ? Colors.White : new Color(0.8f, 0.8f, 0.8f, 1f);
            if (!enabled[i]) row.Modulate = new Color(0.5f, 0.5f, 0.5f, 1f);
            row.Pressed += () => Choose(index);
        }
        // S 004b29c0: a list reaching below the screen's bottom moves up by the overflow
        UiCombo.LiftAboveScreenBottom(layer, rows);
    }

    void Close()
    {
        list?.QueueFree();
        list = null;
    }

    public override void _ExitTree() => Close();

    /// <summary>
    /// <c>DropDownMenu::OnKeyDown</c> S 004b2770: any key-down closes the open list; the key is not consumed.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (list is not null && e is InputEventKey { Pressed: true }) Close();
    }

    /// <summary>
    /// An entry's text in the current language.
    /// </summary>
    public string TextOf(int index) => index >= 0 && index < entries.Count ? Locale.Fetch(entries[index]) : "";
}
