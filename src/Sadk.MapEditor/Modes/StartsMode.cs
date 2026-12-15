using Core.Game.Editing;
using Core.MapEditor.Shaping;
using Core.Game.Rendering;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Start positions (S; docs/remake/map-editor.md §4.3): the players' start positions, MapInfo's (map-format.md §4.2), drawn
/// numbered in their players' colours (<see cref="StartMarks"/>).
/// <list type="bullet">
/// <item>Left click on a free cell places the start position of the next player without one, as the original editor's tool
/// (<c>nMenu::Debug::HandleToolClick</c> S 00604dd0, mode 1: <see cref="Core.Game.Editing.MapEditing.AddStartPosition"/>).</item>
/// <item>Left click on a start position (or next to it) chooses it: the tool panel then sets its player's number (two start
/// positions trade numbers), colour, kind, AI difficulty and tribe (MapInfo's slot, map-format.md §4.2); the remake's own, the
/// original's editor has none of them.</item>
/// <item>Right click removes the start position under the cursor (S 00604dd0, mode 1, right button), later ones move up a
/// number.</item>
/// </list>
/// The cursor is the cell's hexagon in the colour of the player the next start position belongs to. A cell where a
/// headquarters cannot stand (water, a blocking object) is still taken, as in the original, and the status bar says so;
/// Tools, Check map lists such start positions.
/// </summary>
public sealed class StartsMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.starts";

    readonly Func<int, Color> palette;
    // the palette's number of colours: the colour list offers them all
    readonly int colours;
    Node3D? marks;
    int selected = -1;
    bool dirty = true;
    Label? title;
    OptionButton? number, colour, kind, level, tribe;
    // the tribe list's entries: −1 (none), then the registry's tribes with a name
    readonly List<int> tribes = [];
    bool filling;

    public StartsMode(EditorContext context) : base(context)
    {
        var players = PlayerPalette.Of(context.Render);
        palette = players.Of;
        colours = players.Count;
        Context.Session.History.Changed += Changed;
    }

    public override string Help => "!core.mapeditor.starts.help";

    // the colour of the player whose start position comes next (white when all eight have one)
    protected override Color CursorColour
    {
        get
        {
            int next = Context.Edit.StartPositions.Count;
            return next < Context.Edit.PlayerSlots.Count ? palette(Context.Edit.PlayerSlots[next].Colour) : Colors.White;
        }
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at) =>
        GroundMarks.CellHexagons(Context, [(at.Cell, CursorColour with { A = GroundMarks.InsideAlpha })], onTop: true);

    public override Control? Options()
    {
        var box = new VBoxContainer();
        title = new Label();
        box.AddChild(title);
        var numberRow = new HBoxContainer();
        numberRow.AddChild(new Label { Text = "!core.mapeditor.starts.number", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        number = new OptionButton();
        number.ItemSelected += i => { if (!filling) Swap((int)i); };
        numberRow.AddChild(number);
        box.AddChild(numberRow);
        var colourRow = new HBoxContainer();
        colourRow.AddChild(new Label { Text = "!core.mapeditor.starts.colour", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        colour = new OptionButton();
        for (int k = 0; k < colours; k++) colour.AddIconItem(Swatch(palette(k)), $"{k + 1}", k);
        colour.ItemSelected += i => { if (!filling) Recolour((int)i); };
        colourRow.AddChild(colour);
        box.AddChild(colourRow);
        kind = Row(box, "!core.mapeditor.starts.kind");
        foreach (var k in Enum.GetValues<SlotKind>()) kind.AddItem(Locale.Fetch($"!core.mapeditor.starts.kind.{(int)k}"), (int)k);
        kind.ItemSelected += i => { if (!filling) ChangeSlot("!core.mapeditor.starts.kind", (e, s) => e.SetPlayerKind(s, (SlotKind)kind.GetItemId((int)i))); };
        level = Row(box, "!core.mapeditor.starts.ai");
        // the match setups' computer levels (AiLevels: the original's three, then the mods'), each by its number
        foreach (var l in Context.Edit.ComputerLevels) level.AddItem(Locale.Fetch(l.Text), l.Level);
        level.ItemSelected += i => { if (!filling) ChangeSlot("!core.mapeditor.starts.ai", (e, s) => e.SetPlayerAiLevel(s, level.GetItemId((int)i))); };
        tribe = Row(box, "!core.mapeditor.starts.tribe");
        tribes.Clear();
        tribes.Add(-1);
        tribe.AddItem(Locale.Fetch("!core.mapeditor.starts.tribe.none"));
        foreach (var t in Context.Registry.Entries(BaseKinds.Tribe))
            if (t.Definition is TribeDef { Name.Length: > 0 } d)
            {
                tribes.Add(t.Id);
                tribe.AddItem(Locale.Fetch("!" + d.Name));
            }
        tribe.ItemSelected += i =>
        {
            if (filling) return;
            if (selected >= 0 && Context.Edit.HasBuildings(selected))
            {
                // its buildings are its tribe's (map-editor.md §6)
                Context.Say(string.Format(Locale.Fetch("!core.mapeditor.placed.tribe.kept"), selected + 1));
                dirty = true;
            }
            else ChangeSlot("!core.mapeditor.starts.tribe", (e, s) => e.SetPlayerTribe(s, tribes[(int)i]));
        };
        Fill();
        return box;
    }

    // a labelled list in the panel, its tooltip the label's key with ".tip"
    static OptionButton Row(VBoxContainer box, string text)
    {
        string tip = Locale.Fetch(text + ".tip");
        var row = new HBoxContainer();
        row.AddChild(new Label
        {
            Text = Locale.Fetch(text), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Stop,
            TooltipText = tip, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        });
        var list = new OptionButton { TooltipText = tip, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        row.AddChild(list);
        box.AddChild(row);
        return list;
    }

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        if (at is not { } p) return false;
        int on = StartMarks.At(Context, p.Cell);
        if (b.ButtonIndex == MouseButton.Right)
        {
            if (on < 0) return true;
            BeginStroke("!core.mapeditor.starts.remove");
            Context.Edit.RemoveStartPosition(Context.Edit.StartPositions[on]);
            EndStroke();
            Select(selected == on ? -1 : selected > on ? selected - 1 : selected);
            return true;
        }
        if (on >= 0)
        {
            Select(on);
            return true;
        }
        BeginStroke("!core.mapeditor.starts.add");
        int added = Context.Edit.AddStartPosition(p.Cell);
        EndStroke();
        if (added >= 0)
        {
            Select(added);
            if (!Context.Map.InMap(p.Cell) || Context.Map.HasBits(p.Cell, GridBits.Water | GridBits.Blocked))
                Context.Say("!core.mapeditor.starts.unusable");
        }
        return true;
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        if (!dirty) return;
        dirty = false;
        marks?.QueueFree();
        marks = StartMarks.Draw(Context, palette, selected);
        Context.Marks.AddChild(marks);
        Fill();
        RedrawCursor();
    }

    void Changed()
    {
        if (selected >= Context.Edit.StartPositions.Count) selected = -1;
        dirty = true;
    }

    void Select(int index)
    {
        selected = index;
        dirty = true;
    }

    // the chosen start position trades numbers with the one that has the number chosen
    void Swap(int to)
    {
        if (selected < 0 || to == selected) return;
        BeginStroke("!core.mapeditor.starts.number");
        Context.Edit.SwapStartPositions(selected, to);
        EndStroke();
        Select(to);
    }

    void Recolour(int to)
    {
        if (selected < 0) return;
        BeginStroke("!core.mapeditor.starts.colour");
        Context.Edit.SetPlayerColour(selected, to);
        EndStroke();
        dirty = true;
    }

    // the chosen start position's player slot changed, one step of the history
    void ChangeSlot(string text, Func<MapEditing, int, bool> change)
    {
        if (selected < 0) return;
        BeginStroke(text);
        change(Context.Edit, selected);
        EndStroke();
        dirty = true;
    }

    // the panel shows the chosen start position's number, colour, kind, AI difficulty and tribe
    void Fill()
    {
        if (title is null || number is null || colour is null || kind is null || level is null || tribe is null) return;
        filling = true;
        var starts = Context.Edit.StartPositions;
        bool any = selected >= 0 && selected < starts.Count;
        title.Text = any
            ? string.Format(Locale.Fetch("!core.mapeditor.starts.chosen"), selected + 1, starts[selected].X, starts[selected].Y)
            : Locale.Fetch("!core.mapeditor.starts.none");
        number.Clear();
        for (int k = 0; k < starts.Count; k++) number.AddItem($"{k + 1}", k);
        number.Disabled = colour.Disabled = kind.Disabled = !any;
        var slot = any ? Context.Edit.PlayerSlots[selected] : null;
        // the difficulty counts for a computer, the tribe for any player the map has
        level.Disabled = slot is not { Kind: SlotKind.Computer };
        tribe.Disabled = slot is null || slot.Kind == SlotKind.Closed;
        if (slot is not null)
        {
            number.Select(selected);
            colour.Select(slot.Colour is var c and >= 0 && c < colours ? c : -1);
            kind.Select(kind.GetItemIndex((int)slot.Kind));
            level.Select(level.GetItemIndex(slot.AiLevel));
            tribe.Select(tribes.IndexOf(slot.Tribe));
        }
        else foreach (var list in new[] { kind, level, tribe }) list.Select(-1);
        filling = false;
    }

    static ImageTexture Swatch(Color c)
    {
        var image = Image.CreateEmpty(16, 16, false, Image.Format.Rgb8);
        image.Fill(c);
        return ImageTexture.CreateFromImage(image);
    }

    public override void Dispose()
    {
        Context.Session.History.Changed -= Changed;
        marks?.QueueFree();
        marks = null;
        base.Dispose();
    }
}
