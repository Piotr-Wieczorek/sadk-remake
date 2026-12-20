using Core.Game.Map;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// The left panel's Objects tab (docs/remake/map-editor.md §4.2): the biome drop-down, the search field over every section, the
/// player drop-down of the sections whose objects belong to a player, and the list of the sections (<see cref="ObjectParts.Sections"/>)
/// with their entries, each with its picture. A click chooses the entry (<see cref="EditorContext.Objects"/>, which sets
/// <see cref="EditorPick.Entry"/>); a named point chosen in the list can be renamed below it. The list follows the registry of
/// sections, the named points and the choice that Add's Shift + press makes. An object's picture is asked for when its row is
/// seen (<see cref="ObjectPictures.Want"/>), so a long section draws only what is looked at; a row's tooltip shows its whole name
/// (the panel's edge widens the list, <see cref="EditorSettings.LeftPanelWidth"/>), its id and an object's picture at its full
/// size.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class ObjectsTab : VBoxContainer
{
    /// <summary>
    /// The tab's id in <see cref="MapEditorParts.Tabs"/>.
    /// </summary>
    public const string TabId = "core.mapeditor.objects";

    readonly EditorContext c = null!;
    readonly OptionButton biomes = null!, players = null!;
    readonly HBoxContainer playerRow = null!, renameRow = null!;
    readonly LineEdit search = null!, rename = null!;
    readonly ObjectTree tree = null!;
    readonly HashSet<string> open = new(StringComparer.Ordinal);
    // the entries whose pictures are not asked yet, by the item of their section's heading (a picture is made when its section
    // is first opened, so a long list loads only what is looked at)
    readonly Dictionary<TreeItem, List<(TreeItem Item, ObjectSection Section, ObjectEntry Entry)>> pictureless = new();
    bool filling, choosing, dirty;
    // the list scrolled, grew or was filled since its seen rows' pictures were asked for
    bool unseen = true;
    float seenScroll = -1;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public ObjectsTab() { }

    public ObjectsTab(EditorContext c)
    {
        this.c = c;
        Name = "Objects";
        SizeFlagsVertical = SizeFlags.ExpandFill;

        var biomeRow = new HBoxContainer();
        biomeRow.AddChild(new Label { Text = "!core.mapeditor.objects.biome", CustomMinimumSize = new Vector2(70, 0) });
        // the drop-downs do not widen the panel to their longest entry: the panel's edge sets its width (EditorSettings.LeftPanelWidth)
        biomes = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
        biomes.AddItem(Locale.Fetch("!core.mapeditor.biome.all"));
        foreach (var b in c.ObjectData.Biomes) biomes.AddItem(Locale.Fetch(b.Text));
        biomes.ItemSelected += i => c.Objects.Biome = i <= 0 ? null : c.ObjectData.Biomes[(int)i - 1].Id;
        biomeRow.AddChild(biomes);
        AddChild(biomeRow);

        search = new LineEdit { PlaceholderText = "!core.mapeditor.objects.search", ClearButtonEnabled = true };
        search.TextChanged += _ => Fill();
        AddChild(search);

        playerRow = new HBoxContainer { Visible = false };
        playerRow.AddChild(new Label { Text = "!core.mapeditor.objects.player", CustomMinimumSize = new Vector2(70, 0) });
        players = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
        players.ItemSelected += i =>
        {
            c.Objects.Player = (int)i;
            if (c.Objects is { Section: { } section, Entry: { } entry }) c.Objects.Choose(section, section.ForPlayer(c, entry));
            Refill();
        };
        playerRow.AddChild(players);
        AddChild(playerRow);

        tree = new ObjectTree
        {
            HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            SelectMode = Tree.SelectModeEnum.Single,
            // a texture's picture is its ground texture drawn small: with its mipmaps it shows the tile, not a few of its texels
            TextureFilter = TextureFilterEnum.LinearWithMipmaps,
        };
        tree.ItemSelected += Selected;
        // a badge after a name (ObjectSection.Badges) only shows something: a click on it chooses its entry
        tree.ButtonClicked += (item, _, _, _) =>
        {
            if (item.IsSelectable(0)) item.Select(0);
        };
        tree.ItemCollapsed += item =>
        {
            if (filling || item.GetMetadata(0).AsString() is not { Length: > 0 } id || id.Contains('\n')) return;
            unseen = true;
            if (item.Collapsed) open.Remove(id);
            else
            {
                open.Add(id);
                ShowPictures(item);
            }
        };
        tree.Resized += () => unseen = true;
        tree.Pictures = c.Pictures;
        AddChild(tree);

        renameRow = new HBoxContainer { Visible = false };
        rename = new LineEdit { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rename.TextSubmitted += _ => Rename();
        renameRow.AddChild(rename);
        var renameButton = new Button { Text = "!core.mapeditor.objects.rename" };
        renameButton.Pressed += Rename;
        renameRow.AddChild(renameButton);
        AddChild(renameRow);

        c.Objects.Changed += ChoiceChanged;
        c.Objects.BiomeChanged += BiomeChanged;
        c.Announced += PointsChanged;
        ObjectParts.Sections.Current.Changed += Refill;
        c.Session.FormatChanged += Refill;
        c.Session.History.Changed += PlayersChanged;
        c.Pictures.Drawn += tree.QueueRedraw;
        TreeExiting += () =>
        {
            c.Pictures.Drawn -= tree.QueueRedraw;
            c.Session.FormatChanged -= Refill;
            c.Session.History.Changed -= PlayersChanged;
            c.Objects.Changed -= ChoiceChanged;
            c.Objects.BiomeChanged -= BiomeChanged;
            c.Announced -= PointsChanged;
            ObjectParts.Sections.Current.Changed -= Refill;
        };
        Fill();
    }

    // the list is built again on the next frame (never inside the tree's own signal)
    void Refill() => dirty = true;

    // the biome chosen here or in the brush list: the drop-down shows it, the list follows it
    void BiomeChanged()
    {
        int at = c.Objects.Biome is { } id ? c.ObjectData.Biomes.ToList().FindIndex(b => b.Id == id) + 1 : 0;
        if (biomes.Selected != at) biomes.Select(at);
        Refill();
    }

    // the players the list was built for: how many the map has, and the chosen one's tribe, which a section's entries follow
    (int Count, object? Tribe) shownPlayers;

    (int Count, object? Tribe) Players() => (Math.Max(1, c.Edit.StartPositions.Count), c.Edit.TribeOf(c.Objects.Player));

    void PlayersChanged()
    {
        if (shownPlayers != Players()) Refill();
    }

    void FillPlayers()
    {
        shownPlayers = Players();
        if (players.ItemCount != shownPlayers.Count)
        {
            players.Clear();
            for (int i = 0; i < shownPlayers.Count; i++) players.AddItem(string.Format(Locale.Fetch("!core.mapeditor.objects.playern"), i + 1));
        }
        players.Select(c.Objects.Player < players.ItemCount ? c.Objects.Player : -1);
    }

    // the named points are entries of the list
    void PointsChanged(IReadOnlyList<SimEvent> events)
    {
        if (events.Any(e => e is MapPointsChanged)) Refill();
    }

    void ChoiceChanged()
    {
        if (!choosing) dirty = true;
        ShowRows();
    }

    public override void _Process(double delta)
    {
        if (c is null) return;
        if (dirty)
        {
            dirty = false;
            Fill();
            if (tree.GetSelected() is { } selected) tree.ScrollToItem(selected);
        }
        float scroll = tree.GetScroll().Y;
        if (unseen || scroll != seenScroll)
        {
            unseen = false;
            seenScroll = scroll;
            WantSeen(scroll);
        }
    }

    /// <summary>
    /// How far beyond the seen rows pictures are asked for, in pixels.
    /// </summary>
    public static float SeenMargin { get; set; } = 120;

    // the pictures of the rows in view (and a little beyond) of the open sections, asked for in their order
    void WantSeen(float scroll)
    {
        float top = scroll - SeenMargin, bottom = scroll + tree.Size.Y + SeenMargin;
        for (var header = tree.GetRoot()?.GetFirstChild(); header is not null; header = header.GetNext())
        {
            if (header.Collapsed) continue;
            for (var item = header.GetFirstChild(); item is not null; item = item.GetNext())
            {
                var r = tree.GetItemAreaRect(item);
                if (r.End.Y < top) continue;
                if (r.Position.Y > bottom) return;
                c.Pictures.Want(item.GetIcon(0));
            }
        }
    }

    // the player drop-down for a section of a player's objects; the rename field for a named point
    void ShowRows()
    {
        var chosen = c.Objects;
        playerRow.Visible = chosen.Section?.HasPlayer == true;
        bool point = chosen.Section is NamedPointSection && chosen.Entry is { Id: not NamedPointSection.NewId };
        renameRow.Visible = point;
        if (point) rename.Text = chosen.Entry!.Id;
    }

    // the list again: the sections with the entries the biome and the search let through
    void Fill()
    {
        if (filling) return;
        filling = true;
        try
        {
            tree.Clear();
            pictureless.Clear();
            unseen = true;
            var root = tree.CreateItem();
            string text = search.Text.Trim();
            var chosen = c.Objects;
            if (chosen.Section is { } cs) open.Add(cs.Id);
            foreach (var section in ObjectParts.Sections.All())
            {
                var entries = section.Entries(c).Where(e => Shows(section, e, text)).ToList();
                if (text.Length > 0 && entries.Count == 0) continue;
                var header = tree.CreateItem(root);
                header.SetText(0, $"{Locale.Fetch(section.Text)} ({entries.Count(e => e.Counted)})");
                header.SetSelectable(0, false);
                header.SetMetadata(0, section.Id);
                header.Collapsed = text.Length == 0 && !open.Contains(section.Id);
                foreach (var e in entries)
                {
                    var item = tree.CreateItem(header);
                    item.SetText(0, e.Name);
                    // not built yet, or nothing for a map in the Original format (map-editor.md §6.4); the whole name first, which a
                    // narrow list cuts
                    var why = ObjectTools.WhyNot(c, section, e);
                    string tip = e.Name == e.Id ? e.Id : $"{e.Name}\n{e.Id}";
                    item.SetTooltipText(0, why is not null ? $"{tip}\n{Locale.Fetch(why)}" : tip);
                    item.SetMetadata(0, $"{section.Id}\n{e.Id}");
                    if (!pictureless.TryGetValue(header, out var waiting)) pictureless[header] = waiting = new();
                    waiting.Add((item, section, e));
                    if (why is not null)
                    {
                        item.SetSelectable(0, false);
                        item.SetCustomColor(0, new Color(1, 1, 1, 0.4f));
                    }
                    if (chosen.Section == section && chosen.Entry?.Id == e.Id) item.Select(0);
                }
                if (!header.Collapsed) ShowPictures(header);
            }
            FillPlayers();
            ShowRows();
        }
        finally { filling = false; }
    }

    // the pictures of a section's entries, once it is open
    void ShowPictures(TreeItem header)
    {
        if (!pictureless.Remove(header, out var waiting)) return;
        foreach (var (item, section, entry) in waiting)
        {
            if (section.Picture(c, entry) is { } picture)
            {
                item.SetIcon(0, picture);
                item.SetIconMaxWidth(0, c.Pictures.IsModel(picture) ? ObjectPictures.ModelShown : ObjectPictures.Size);
            }
            foreach (var (icon, tip) in section.Badges(c, entry)) item.AddButton(0, icon, -1, false, Locale.Fetch(tip));
        }
    }

    bool Shows(ObjectSection section, ObjectEntry e, string text)
    {
        if (section.HasBiomes && c.Objects.Biome is { } biome && !e.Biomes.Contains(biome)) return false;
        return text.Length == 0 || e.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || e.Id.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    void Selected()
    {
        if (filling || tree.GetSelected() is not { } item) return;
        var parts = item.GetMetadata(0).AsString().Split('\n');
        if (parts.Length != 2 || ObjectParts.Sections.Get(parts[0]) is not { } section || section.Find(c, parts[1]) is not { } entry) return;
        choosing = true;
        try { c.Objects.Choose(section, entry); }
        finally { choosing = false; }
        SoundPreview.Stop();
        section.Preview(c, entry);
        if (c.ModeId is not (Modes.AddMode.Id or Modes.FillMode.Id)) c.SetMode(Modes.AddMode.Id);
    }

    void Rename()
    {
        if (c.Objects.Entry is not { } e || c.Objects.Section is not NamedPointSection section) return;
        string to = rename.Text.Trim();
        if (to == e.Id) return;
        c.BeginEdit("!core.mapeditor.objects.rename");
        bool done = c.Edit.RenamePoint(e.Id, to);
        c.EndEdit();
        if (!done)
        {
            c.Say("!core.mapeditor.objects.renamefailed");
            return;
        }
        c.Objects.Choose(section, section.Find(c, to));
        dirty = true;
    }
}

/// <summary>
/// The object list's tree: a row's tooltip shows an object's picture at its full size above the row's text.
/// </summary>
internal sealed partial class ObjectTree : Tree
{
    /// <summary>
    /// The pictures whose objects' rows show them in their tooltip.
    /// </summary>
    public ObjectPictures? Pictures { get; set; }

    public override GodotObject? _MakeCustomTooltip(string forText)
    {
        if (forText.Length == 0 || GetItemAtPosition(GetLocalMousePosition()) is not { } item || item.GetIcon(0) is not { } picture
            || Pictures?.IsModel(picture) != true) return null;
        var box = new VBoxContainer();
        box.AddChild(new TextureRect
        {
            Texture = picture, StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            CustomMinimumSize = new Vector2(ObjectPictures.ModelSide, ObjectPictures.ModelSide),
        });
        box.AddChild(new Label { Text = forText, ThemeTypeVariation = "TooltipLabel", AutoTranslateMode = AutoTranslateModeEnum.Disabled });
        return box;
    }
}
