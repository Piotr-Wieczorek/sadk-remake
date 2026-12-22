using Core.Game.ReadModel.Queries;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <remarks>
/// <para>
/// Page 2 (hud-panels.md §3.1.6): one row per building type of the local tribe (nMenu::StatsBuilding); page 3: the local tribe's
/// tech tree picture.
/// </para>
/// </remarks>
public sealed partial class StatisticsPanel
{
    /// <summary>
    /// A building row (<c>nMenu::StatsBuilding</c>, 0x2888 bytes; <c>ctor</c> S 00643b60): the row's picture with <c>m_name</c>,
    /// <c>m_building</c> (the icon, its layout child <c>button</c> takes the click), the icons <c>m_iconHouse1</c>,
    /// <c>m_iconHouse2</c>, <c>m_iconProducing</c>, the texts <c>m_textHouse1</c>, <c>m_textHouse2</c>, <c>m_textProducing</c> (each a
    /// child of its icon) and the bars <c>m_progress0</c> (green), <c>m_progress1</c> (red).
    /// </summary>
    sealed class BuildingRowView
    {
        public required Control Root;
        public required RegistryEntry Type;
        public UiNode? Name, Building, TextHouse1, TextHouse2, TextProducing;
        public Control? IconProducing;
        public UiProgress? Progress0, Progress1;
        // what the texts show: RefreshBuildingRows sets a text only when its value changed (-1, null: nothing set yet)
        public int ShownFinished = -1, ShownUnfinished = -1;
        public string? ShownProducing;
    }

    readonly BuildMode.BuildingIcons buildingIcons = null!;
    readonly List<BuildingRowView> buildingRows = new();

    /// <summary>
    /// A building row was clicked and the player has a building of its type (<c>StatsBuilding::OnButtonClick</c> S 00643a90):
    /// the building and its cell, for the match to select it and move the camera there; the panel then toggles (closes).
    /// </summary>
    public event Action<EntityId, MapPos>? BuildingChosen;

    /// <summary>
    /// The building rows' types, in row order.
    /// </summary>
    public IReadOnlyList<RegistryEntry> BuildingTypes => buildingRows.Select(r => r.Type).ToList();

    /// <summary>
    /// <c>StatisticPanel::ctor</c> S 00621d20 (one row per building type of the local tribe with a construction time and a size,
    /// <see cref="StatisticsRules.BuildingTypes"/>, under page 2) and <c>OnXmlLoaded</c> S 006225d0 (each row loaded from
    /// <c>building</c>, <c>StatsBuilding::LoadFromXml</c> S 006437a0, and placed at <see cref="StatisticsRules.BuildingRowPlace"/>
    /// with the root's <c>bldOffset</c>, <c>bldSpread</c>, <c>numBldPerLine</c>).
    /// </summary>
    void BuildBuildings(UiElement root, Control page)
    {
        if (LocalTribe is not { } tribe) return;
        var offset = root.Pair("bldOffset") ?? Vector2.Zero;
        var spread = root.Pair("bldSpread") ?? Vector2.Zero;
        int perLine = root.Int("numBldPerLine", 0);
        var e = root.Child("building");
        var types = StatisticsRules.BuildingTypes(tribe);
        for (int k = 0; k < types.Count; k++)
        {
            var c = ui.Build(e, page, page.Size, "picture");
            c.Name = $"building{k}";
            c.Position = StatisticsRules.BuildingRowPlace(k, offset, spread, perLine);
            var house1 = ui.Build(e.Child("m_iconHouse1"), c, c.Size, "picture");
            var house2 = ui.Build(e.Child("m_iconHouse2"), c, c.Size, "picture");
            var producing = ui.Build(e.Child("m_iconProducing"), c, c.Size, "picture");
            var row = new BuildingRowView
            {
                Root = c,
                Type = types[k],
                Name = ui.Build(e.Child("m_name"), c, c.Size, "label") as UiNode,
                Building = ui.Build(e.Child("m_building"), c, c.Size, "picture") as UiNode,
                TextHouse1 = ui.Build(e.Child("m_textHouse1"), house1, house1.Size, "label") as UiNode,
                TextHouse2 = ui.Build(e.Child("m_textHouse2"), house2, house2.Size, "label") as UiNode,
                TextProducing = ui.Build(e.Child("m_textProducing"), producing, producing.Size, "label") as UiNode,
                IconProducing = producing,
                Progress0 = ui.Build(e.Child("m_progress0"), c, c.Size, "progressbar") as UiProgress,
                Progress1 = ui.Build(e.Child("m_progress1"), c, c.Size, "progressbar") as UiProgress,
            };
            foreach (var t in new[] { row.TextHouse1, row.TextHouse2, row.TextProducing })
                if (t?.Label is { } l) l.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            // the building's icon on m_building's shape (IconConfig::ApplyBuildingIcon), the type's name on m_name
            if (row.Building is { } pic && types[k].Definition is BuildingDef def) SetShape(pic, ui.Picture(buildingIcons.Of(def)));
            if (row.Name?.Label is { } name && types[k].Definition is BuildingDef d) name.Text = d.Name;
            // m_building's layout child button (template button, no picture of its own but on hover) takes the click
            if (row.Building?.FindChild("button", false, false) is BaseButton click) click.Pressed += () => BuildingRowClicked(row);
            buildingRows.Add(row);
        }
    }

    // a picture widget's shape replaced, or added when the layout gives it none
    static void SetShape(UiNode node, Texture2D? picture)
    {
        if (node.ShapeNode is TextureRect rect)
        {
            rect.Texture = picture;
            return;
        }
        var added = new TextureRect
        {
            Name = "Shape", Texture = picture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        added.SetAnchorsPreset(LayoutPreset.FullRect);
        node.AddChild(added);
        node.MoveChild(added, 0);
    }

    /// <summary>
    /// <c>StatsBuilding::Refresh</c> S 00643f60 for every row (every frame, S 00643780): the counts, the row's opacity and the bar
    /// (<see cref="StatisticsRules.BuildingRow"/>). A text is set when its value changed, so a frame that changes nothing makes no
    /// string; what the row shows is the same.
    /// </summary>
    [Sadk.Engine.HotPath]
    void RefreshBuildingRows(StatisticsShown shown)
    {
        if (!PlayerTable.IsSlot(local) || shown.Buildings.Length != buildingRows.Count) return;
        for (int k = 0; k < buildingRows.Count; k++)
        {
            var row = buildingRows[k];
            var v = shown.Buildings[k];
#pragma warning disable SADK1009 // a count is formatted only when it changed
            if (v.Finished != row.ShownFinished && row.TextHouse1?.Label is { } h1) h1.Text = (row.ShownFinished = v.Finished).ToString();
            if (v.Unfinished != row.ShownUnfinished && row.TextHouse2?.Label is { } h2) h2.Text = (row.ShownUnfinished = v.Unfinished).ToString();
#pragma warning restore SADK1009
            // the opacity of the row and its children (vtbl+0x40 with the recursive flag)
            row.Root.Modulate = new Color(1, 1, 1, v.Opacity);
            Show(row.Progress0, v.Bar == 0);
            Show(row.Progress1, v.Bar == 1);
            Show(row.TextProducing, v.Bar >= 0);
            Show(row.IconProducing, v.Bar >= 0);
            if (v.Bar == 0 && row.Progress0 is { } p0) p0.Value = v.Fill;
            if (v.Bar == 1 && row.Progress1 is { } p1) p1.Value = v.Fill;
            if (v.Bar >= 0 && v.Text != row.ShownProducing && row.TextProducing?.Label is { } t) t.Text = row.ShownProducing = v.Text;
        }
    }

    /// <summary>
    /// <c>StatsBuilding::OnButtonClick</c> S 00643a90: the local player's building of the row's type nearest to cell (0, 0)
    /// (<see cref="IPlayerBuildingsView.NearestOfType"/>, 9 999 999, finished or not); when there is one it becomes the selection
    /// (<c>Selection::ResetHandles</c>, <c>SelectBuilding</c>; its cell into <c>MenuSelection +0x8c</c>,
    /// <c>RefreshFromGameSelection(0, 1)</c>: no panel, the camera to the cell) through <see cref="BuildingChosen"/>, and the
    /// statistics panel toggles (<c>Game::ToggleStatisticPanel</c> S 005eb780, which closes it). No command.
    /// </summary>
    void BuildingRowClicked(BuildingRowView row)
    {
        // a search, asked on the click of the thread that holds the world (sim-boundary.md §4.4): at once without the thread, else
        // with a later frame (TakeNearest)
        nearest.Clear();
        nearest.Ask(host, World, new NearestBuildingPlace(local, new MapPos(0, 0), row.Type, 9999999, CompletedOnly: false));
        TakeNearest();
    }

    readonly Sadk.Session.AskedAnswer<NearestBuildingPlace, (EntityId Id, MapPos Cell)> nearest = new();

    // the search's answer once handed over: the building chosen, the panel toggled
    void TakeNearest()
    {
        if (nearest.Question is null || !nearest.Take()) return;
        var (id, cell) = nearest.Last;
        nearest.Clear();
        if (!id.IsValid) return;
        BuildingChosen?.Invoke(id, cell);
        Toggle();
    }

    /// <summary>
    /// Clicks a building row (unattended runs).
    /// </summary>
    public void ClickBuildingRow(int index)
    {
        if (index >= 0 && index < buildingRows.Count) BuildingRowClicked(buildingRows[index]);
    }

    /// <summary>
    /// <c>OnXmlLoaded</c> S 006225d0, last: the child named <c>techtree</c> + the local tribe's name (<c>TribeProperty +0x04</c>:
    /// <c>techtreeBavarian</c>, <c>techtreeEgyptian</c>, <c>techtreeScots</c>, hidden by the layout) shown. The pictures are the
    /// installation's (German in the German game); the renderer's file lookup takes the chosen language's variant where one
    /// ships (the engine's English pictures).
    /// </summary>
    void ShowTechTree(Control page)
    {
        if (LocalTribe is not { } tribe) return;
        if (page.FindChild("techtree" + tribe.Name, true, false) is Control tree) tree.Visible = true;
        else GD.PrintErr($"core.game.statistics: {LayoutFile} has no techtree{tribe.Name}");
    }
}
