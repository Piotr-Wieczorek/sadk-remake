using System.Xml.Linq;
using Core.Game;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Minimap;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The game screen's frame without a scene tree (sadk-resurrected docs/sim/ingame-ui.md §3.4, hud-panels.md §3.1, §3.5,
/// §3.7): the places the original's layouts give the frame's widgets, the minimap's pixel rules (territory, buildings, the
/// map picture's exploration mask) over the world, the message list's order, refresh, filter, scrolling and types, and the
/// statistics panel's curve rules. The layout and world cases need the converted installation.
/// </summary>
public sealed class HudTests
{
    static readonly Vector2 Screen = new(1024, 768);

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    // ── the layouts ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void FrameWidgetsStandWhereTheOriginalsLayoutPutsThem()
    {
        var doc = Converted(UiLayout.IngameFile);
        if (doc is null) return;
        var t = new UiTemplates(Converted(UiLayout.TemplatesFile));
        var root = t.Element(doc.Root!);
        // the minimap: 188 × 188, bottom right, offset −35 −38; its border 244 × 244 centred in it, offset 4 5
        var miniMap = root.Child("miniMap");
        Assert.Equal(new Rect2(1024 - 188 - 35, 768 - 188 - 38, 188, 188), miniMap.Rect(Screen, Screen));
        Assert.Equal(new Rect2(-24, -23, 244, 244), root.Child("miniMapBorder").Rect(new Vector2(188, 188), Screen));
        Assert.Equal("1 1 0 1", miniMap.Attr("sacrifices_color"));
        Assert.Equal("0 1 0 1", miniMap.Attr("chests_color"));
        Assert.Equal("ui_mask_minimap.tga", miniMap.Child("shape").Attr("mask"));
        // the border's buttons (S 005ed700 attaches them to miniMapBorder): the info-map column at x 5 / −10 / 3, centred
        // vertically with −54 / −3 / 51; speed and options along the bottom
        var border = new Vector2(244, 244);
        Assert.Equal(new Vector2(5, (244 - 45) / 2f - 54), root.Child("btInfoMap1").Rect(border, Screen).Position);
        Assert.Equal(new Vector2(-10, (244 - 45) / 2f - 3), root.Child("btInfoMap2").Rect(border, Screen).Position);
        Assert.Equal(new Rect2(65, 199, 44, 45), root.Child("btSpeed").Rect(border, Screen));
        Assert.Equal(new Vector2(128, 199), root.Child("btOptions").Rect(border, Screen).Position);
        Assert.Equal("768 336 44 45", root.Child("btSpeed").Child("background").Attr("mapping"));
        // the selection picture (bottom left, 244 × 244, offset 0 −6) and the buttons on its border
        Assert.Equal(new Rect2(0, 768 - 244 - 6, 244, 244), root.Child("selectionPicture").Rect(Screen, Screen));
        Assert.Equal(new Rect2(0, 0, 244, 244), root.Child("selectionBorder").Rect(border, Screen));
        Assert.Equal(new Vector2(207, (244 - 45) / 2f - 3), root.Child("btSettings").Rect(border, Screen).Position);
        Assert.Equal(new Vector2(194, 153), root.Child("btStatistics").Rect(border, Screen).Position);
        Assert.Equal("!game_ui_Welle", root.Child("btStatistics").Tip);
        Assert.Equal("ui_ingame3", root.Child("selection").Attr("noSelectionTexture"));
        // the message list: its place and the scroll buttons; its look
        var messages = root.Child("messages");
        Assert.Equal(new Vector2(-26, -4), messages.Rect(Screen, Screen).Position);
        Assert.Equal(new Rect2(160, 20, 19, 16), messages.Child("up").Rect(Screen, Screen));
        Assert.Equal(new Rect2(160, 234, 19, 16), messages.Child("down").Rect(Screen, Screen));
        Assert.False(messages.Child("last").Bool("visible", true));
        Assert.Equal(0.4f, messages.Float("alphaMin", 0));
        Assert.Equal(6f, messages.Float("scaleMax", 0));
        Assert.False(messages.Bool("scaleOnRefresh", true));
    }

    [Fact]
    public void SymbolsAndStatisticsComeFromTheirLayouts()
    {
        var symbols = MinimapSymbols.Read(Converted(MinimapSymbols.File));
        if (symbols.Definitions.Count == 0) return;
        Assert.Equal(6, symbols.Definitions.Count);
        Assert.Equal(new MapSymbolDef(0, "Message", "ui_ingame4", 852, 460, 22, 18, 2, 3, 100), symbols.Definitions[0]);
        Assert.Equal(-1, symbols.Definitions[2].Lifetime);
        Assert.Equal(100, symbols.Definitions[5].Lifetime);

        var stats = Converted(StatisticsPanel.LayoutFile);
        if (stats is null) return;
        var t = new UiTemplates(Converted(UiLayout.TemplatesFile));
        var root = t.Element(stats.Root!);
        var graph = root.Child("graphPlayers");
        Assert.Equal(new Vector2(821, 320), graph.Rect(Screen, Screen).Size);
        // the plot: the template graph's place, smoothing and line
        var curve = graph.Child("graph0");
        Assert.Equal(new Rect2(48, 34, 722, 240), curve.Rect(new Vector2(821, 320), Screen));
        Assert.Equal(0.2f, curve.Float("smoothingStrength", 0));
        Assert.Equal(5, curve.Int("smoothingIterations", 0));
        Assert.Equal(0.009f, curve.Float("lineThickness", 0));
        var filter = root.Child("contGraphPlayers").Child("filter");
        Assert.Equal(8, filter.Int("size", 0));
        Assert.Equal("!Regions", filter.Attr("string0"));
        Assert.Equal("!Defeated Enemies", filter.Attr("string7"));
        Assert.Equal(new Vector2(168, 276), graph.Child("textTimeInfo1").Rect(Screen, Screen).Position);
        Assert.Equal(4, root.Child("tab").Int("count", 0));
    }

    // ── the minimap's pixels ──────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(-1, 0u, true, 0u)]                       // no owner: nothing
    [InlineData(0, 0u, true, 0x991020ffu)]               // interior: alpha 0x99
    [InlineData(0, 0x20u, true, 0xff1020ffu)]            // border cell (0x20): opaque
    [InlineData(0, 0x20u, false, 0x001020ffu)]           // unexplored: alpha 0
    [InlineData(1, 0x24u, true, 0xff40ff00u)]            // another player's border on water
    public void TerritoryPixelsFollowUpdateTerritoryOverlay(int owner, uint state, bool explored, uint expected)
    {
        uint Colour(int p) => p == 0 ? 0xff1020ffu : 0xff40ff00u;
        Assert.Equal(expected, MinimapPixels.TerritoryPixel(owner, state, explored, Colour));
    }

    [Fact]
    public void UnexploredCellsShowOpaqueBlackUnderTheOverlays()
    {
        // the map picture: the mask's 0 loses its alpha in the X8R8G8B8 capture copy (S 005f16d0, S 005f3be0, S 00494660), so
        // the remake's mask over the render is opaque black on unexplored cells and clear elsewhere
        Assert.Equal(0xff000000u, MinimapPixels.MaskPixel(false));
        Assert.Equal(0u, MinimapPixels.MaskPixel(true));
        uint Colour(int p) => p == 0 ? 0xff1020ffu : 0xff40ff00u;
        var px = new MinimapPixels(4, 1, 4, 4);   // four cells in a row, one pixel each (row 0 is the cells' row)
        // cells 0 and 1 explored, 2 and 3 not; cells 1 and 3 in player 0's territory (interior), 0 and 2 nobody's
        bool Explored(int x, int y) => x < 2;
        px.PaintMask(GridRect.All(4, 1), Explored);
        foreach (int x in new[] { 1, 3 })
        {
            int o = x * 4;
            uint c = MinimapPixels.TerritoryPixel(0, 0, Explored(x, 0), Colour);
            px.Territory[o] = (byte)(c >> 16);
            px.Territory[o + 1] = (byte)(c >> 8);
            px.Territory[o + 2] = (byte)c;
            px.Territory[o + 3] = (byte)(c >> 24);
        }
        const uint ground = 0x00808080u;                // a rendered pixel; its alpha does not count (X8R8G8B8)
        Assert.Equal(0xff808080u, px.Shown(0, 0, ground));      // explored ground
        Assert.Equal(0xff3d46ccu, px.Shown(1, 0, ground));      // explored territory: the player's colour at 0x99 over the ground
        Assert.Equal(0xff000000u, px.Shown(2, 0, ground));      // unexplored: black
        Assert.Equal(0xff000000u, px.Shown(3, 0, ground));      // unexplored territory: black (the overlay's alpha is 0 there)
    }

    [Fact]
    public void BuildingPixelsFollowUpdateObjectOverlay()
    {
        var colours = new MinimapColours(MinimapPixels.Argb(1, 1, 0), MinimapPixels.Argb(0, 1, 0));
        Assert.Equal(0xffaaaaaau, MinimapPixels.ObjectPixel(new(5, 5, false, false, false, false), true, colours));
        Assert.Equal(0xffffffffu, MinimapPixels.ObjectPixel(new(5, 5, true, true, false, false), true, colours));      // headquarters
        Assert.Equal(0xffff8888u, MinimapPixels.ObjectPixel(new(5, 5, true, false, false, false), true, colours));     // military
        Assert.Equal(0xffffff00u, MinimapPixels.ObjectPixel(new(5, 5, false, false, true, false), true, colours));     // sacrifice site
        Assert.Equal(0xff00ff00u, MinimapPixels.ObjectPixel(new(5, 5, true, true, false, true), true, colours));       // a chest wins
        Assert.Equal(0x00aaaaaau, MinimapPixels.ObjectPixel(new(5, 5, false, false, false, false), false, colours));

        // four pixels: the cell, the one left of it and the two above (larger y); row 0 is the largest y
        var px = new MinimapPixels(8, 8, 8, 8);
        px.PaintObjects(new[] { new MinimapBuilding(3, 2, false, false, false, false) }, (_, _) => true, colours);
        foreach (var (x, y) in new[] { (3, 2), (2, 2), (2, 3), (3, 3) }) Assert.Equal(0xffaaaaaau, MinimapPixels.Pixel(px.Objects, 8, x, 8 - 1 - y));
        Assert.Equal(0u, MinimapPixels.Pixel(px.Objects, 8, 4, 8 - 1 - 2));
        Assert.Equal(0u, MinimapPixels.Pixel(px.Objects, 8, 3, 8 - 1 - 1));
        Assert.Equal(0xffaaaaaau, px.PixelOfCell(px.Objects, 8, 3, 2));

        // the overlay is 256 × 256 whatever the map: on a 128-cell map each cell covers 2 × 2 pixels and the dot is the
        // building's first pixel, the one left of it and the two above them (S 005f4390), so 3 × 3 pixels in all
        var big = new MinimapPixels(128, 128);
        big.PaintObjects(new[] { new MinimapBuilding(10, 20, false, false, false, false) }, (_, _) => true, colours);
        int lit = 0;
        for (int r = 0; r < 256; r++)
            for (int c = 0; c < 256; c++)
                if (MinimapPixels.Pixel(big.Objects, 256, c, r) != 0) lit++;
        Assert.Equal(9, lit);
        // a 512-cell map skips cells: the building's cell is sampled by no pixel when its column is odd
        var wide = new MinimapPixels(512, 512);
        wide.PaintObjects(new[] { new MinimapBuilding(11, 20, false, false, false, false) }, (_, _) => true, colours);
        Assert.All(wide.Objects, b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData(100, 70, 64)]
    [InlineData(256, 256, 512)]
    [InlineData(128, 192, 256)]
    [InlineData(512, 512, 256)]
    public void PixelsOfARectangleAreTheOnesThatSampleItsCells(int w, int h, int size)
    {
        var px = new MinimapPixels(w, h, size, size);
        var rect = new GridRect(w / 5, h / 7, w / 5 + w / 3, h / 7 + h / 4);
        var (c0, c1, r0, r1) = px.PixelsOf(rect, size);
        for (int r = 0; r < size; r++)
            for (int c = 0; c < size; c++)
            {
                int x = MinimapPixels.CellX(c, size, w), y = MinimapPixels.CellY(r, size, h);
                bool inside = x >= rect.X0 && x <= rect.X1 && y >= rect.Y0 && y <= rect.Y1;
                Assert.Equal(inside, c >= c0 && c <= c1 && r >= r0 && r <= r1);
            }
        // row 0 is the far side of the map (the largest y)
        Assert.Equal(h - 1, MinimapPixels.CellY(0, size, h));
        if (size >= h) Assert.Equal(0, MinimapPixels.CellY(size - 1, size, h));
    }

    [Fact]
    public void MinimapOfTheWorldShowsTerritoryAndMasksUnexploredCells()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var map = world.Map!;
        var px = new MinimapPixels(map.Width, map.Height);
        var all = GridRect.All(map.Width, map.Height);
        uint Player(int p) => p == 0 ? 0xff0000ffu : 0xffff0000u;
        // the mask is clear on an explored cell: the render shows there
        bool Explored(int x, int y) => map.IsExplored(new MapPos(x, y), 0);
        px.PaintTerritory(all, map, Explored, Player);
        px.PaintMask(all, Explored);

        var castle = new MapPos(46, 56);
        int i = castle.Y * map.Width + castle.X;
        Assert.Equal(0, map.Territory[i]);
        Assert.True(Explored(castle.X, castle.Y));
        Assert.Equal(0x990000ffu, px.PixelOfCell(px.Territory, px.OverlaySize, castle.X, castle.Y));
        Assert.Equal(0u, px.PixelOfCell(px.Mask, px.BaseSize, castle.X, castle.Y));
        // a border cell of the local territory is opaque
        int border = Enumerable.Range(0, map.Width * map.Height).First(k => map.Territory[k] == 0 && (map.GridStates[k] & GridBits.Border) != 0);
        Assert.Equal(0xff0000ffu, px.PixelOfCell(px.Territory, px.OverlaySize, border % map.Width, border / map.Width));
        // the other player's territory lies unexplored at the start: its alpha is 0, and the map picture there is opaque black
        // (the capture copy is X8R8G8B8, MiniMap::Create S 005f3be0)
        int other = Enumerable.Range(0, map.Width * map.Height).First(k => map.Territory[k] == 1);
        int ox = other % map.Width, oy = other / map.Width;
        Assert.False(Explored(ox, oy));
        Assert.Equal(0u, px.PixelOfCell(px.Territory, px.OverlaySize, ox, oy) >> 24);
        Assert.Equal(0xff000000u, px.PixelOfCell(px.Mask, px.BaseSize, ox, oy));
    }

    // ── the top right bar and the quest log ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void GoodSetsAreReadPerTribeAndTheSelectorWraps()
    {
        var sets = GoodSets.Read(XDocument.Parse("""
            <GoodSets>
              <Set name="a" tribe="Bavarian"><Good name="Wood"/><Good name="Plank"/><Good name="Stone"/><Good name="Tool"/></Set>
              <SET name="b" tribe="Scots"><good name="Fish"/></SET>
              <Other name="c" tribe="Bavarian"/>
              <Set name="d" tribe="Bavarian"><Good name="Coin"/></Set>
            </GoodSets>
            """));
        // children named "set" without regard to case (OnXmlLoaded S 0062a820), goods named "Good" likewise
        Assert.Equal(new[] { "a", "b", "d" }, sets.Select(x => x.Name));
        Assert.Equal(new[] { "Fish" }, sets[1].Goods);
        Assert.Equal(2, GoodSets.CountForTribe(sets, "Bavarian"));
        Assert.Equal("d", GoodSets.NthForTribe(sets, 1, "Bavarian")!.Name);
        // a tribe without sets falls back to the file's first set (GetNthSetForTribe S 00628590)
        Assert.Equal("a", GoodSets.NthForTribe(sets, 0, "Egyptian")!.Name);
        var shipped = GoodSets.Read(Converted("game/ui/layout/goodinfosets.xml"));
        if (shipped.Count == 0) return;
        Assert.Equal(15, shipped.Count);
        foreach (var tribe in new[] { "Bavarian", "Egyptian", "Scots" }) Assert.Equal(5, GoodSets.CountForTribe(shipped, tribe));
        Assert.Equal(new[] { "Wood", "Plank", "Stone", "Tool" }, GoodSets.NthForTribe(shipped, 0, "Bavarian")!.Goods);
    }

    [Fact]
    public void TheGoodsBarReadsTheStockAndTheTrendOfTheWorld()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var players = world.System<Core.Game.PlayerTable>();
        var tribe = players[0].TribeDef!;
        var sets = GoodSets.Read(Converted(GoodSets.File));
        if (sets.Count == 0) return;
        var set = GoodSets.NthForTribe(sets, 0, tribe.Name)!;
        foreach (var name in set.Goods)
        {
            var good = GoodSets.Resolve(tribe, name);
            Assert.NotNull(good);
            int id = good!.OriginalId!.Value;
            var (amount, delta) = world.View<IPlayerStockView>()!.StockAndPending(0, good);
            // the amount is the stock and the mobile stock (S 00533c40); before the first tick nothing is produced or ordered
            Assert.Equal(players[0].Stock.CountOf(id) + players[0].MobileStock.CountOf(id), amount);
            Assert.True(delta <= 0, $"{name}: {delta}");
        }
        Assert.Contains(set.Goods, n => world.View<IPlayerStockView>()!.StockAndPending(0, GoodSets.Resolve(tribe, n)!).Amount > 0);
    }

    [Fact]
    public void TheQuestLogListsMainQuestsFirstThenByTheirStart()
    {
        var book = new QuestBook();
        book.Note(new QuestChanged(3, 1, "sub_late", false, false, MapPos.None, "", true, StartTick: 50), 50);
        book.Note(new QuestChanged(1, 1, "sub_early", true, false, MapPos.None, "", true, StartTick: 10), 50);
        book.Note(new QuestChanged(2, 0, "main", false, false, MapPos.None, "", true, StartTick: 40), 50);
        book.Note(new QuestChanged(4, 0, "hidden", false, false, MapPos.None, "", false, StartTick: 5), 50);
        book.Note(new QuestChanged(5, 2, "free", false, false, MapPos.None, "", true, StartTick: 5), 50);
        Assert.Equal(new[] { "main", "sub_early", "sub_late" }, book.Listed().Select(q => q.Id));
        // a later change carries the slot's start
        book.Note(new QuestChanged(1, 1, "sub_early", true, false, MapPos.None, "1/2", true, StartTick: 10, TextTick: 90), 90);
        Assert.Equal(new[] { "main", "sub_early", "sub_late" }, book.Listed().Select(q => q.Id));
    }

    [Fact]
    public void QuestLinesShowQuestsStartedMoreThanTenTicksAgoInStartOrder()
    {
        // QuestInfoPanel::Update S 00627650: kind != 2, visible, start + 10 < now; by start tick, then slot; main quests not first
        var book = new QuestBook();
        book.Note(new QuestChanged(4, 0, "main_late", false, false, MapPos.None, "", true, StartTick: 30), 30);
        book.Note(new QuestChanged(2, 1, "sub", false, false, MapPos.None, "", true, StartTick: 20), 30);
        book.Note(new QuestChanged(1, 1, "sub_same_tick", false, false, MapPos.None, "", true, StartTick: 20), 30);
        book.Note(new QuestChanged(6, 1, "hidden", false, false, MapPos.None, "", false, StartTick: 0), 30);
        book.Advance(40);
        Assert.Equal(new[] { "sub_same_tick", "sub" }, book.Lines().Select(q => q.Id));
        book.Advance(41);
        Assert.Equal(new[] { "sub_same_tick", "sub", "main_late" }, book.Lines().Select(q => q.Id));
    }

    [Fact]
    public void QuestLineColoursTheProgressAroundItsSlash()
    {
        // QuestInfo::Update S 00627ee0 with l_quest's colours; the panel 400 x 180 bottom right, offset 0 -300, seven lines
        var doc = Converted(UiLayout.IngameFile);
        if (doc is null) return;
        var t = new UiTemplates(Converted(UiLayout.TemplatesFile));
        var info = t.Element(doc.Root!).Child("questInfo");
        Assert.Equal(new Rect2(1024 - 400, 768 - 180 - 300, 400, 180), info.Rect(Screen, Screen));
        var quests = info.Layers.SelectMany(l => l.Elements("quest")).Select(t.Element).ToList();
        Assert.Equal(7, quests.Count);
        Assert.Equal(new Rect2(0, 96, 380, 16), quests[6].Rect(new Vector2(400, 180), Screen));
        var style = QuestLineStyle.Read(quests[0]);
        Assert.Equal(new Color(1, 1, 1, 1), style.Colour);
        Assert.Equal(new Color(0, 1, 0, 1), style.Finished);
        Assert.Equal(new Color(1, 0, 0, 1), style.Unfinished);
        Assert.Equal(0.4f, style.InactiveOpacity);
        Assert.Equal(10, style.InactiveDelay);
        var q = new QuestChanged(0, 1, "Archers", false, false, MapPos.None, "0/50", true);
        var runs = QuestLineText.Runs(q, style, 0.5f, k => k == "Archers" ? "Bogenschützen ausbilden" : k);
        Assert.Equal(new[] { "Bogenschützen ausbilden", " (", "0", "/", "50", ")" }, runs.Select(r => r.Text));
        Assert.Equal(new[] { style.Colour, style.Colour, style.Unfinished, style.Colour, style.Finished, style.Colour }
            .Select(c => new Color(c.R, c.G, c.B, 0.5f)), runs.Select(r => r.Colour));
        // no slash: the text localised, in the finished colour once finished
        var done = QuestLineText.Runs(q with { Text = "!done", Finished = true }, style, 1f, k => k == "!done" ? "fertig" : k);
        Assert.Equal(new[] { "Archers", " (", "fertig", ")" }, done.Select(r => r.Text));
        Assert.Equal(style.Finished, done[2].Colour);
        Assert.Single(QuestLineText.Runs(q with { Text = "" }, style, 1f, k => k));
    }

    [Fact]
    public void AQuestLineFadesInWhenBoundAndOutAfterTheDelay()
    {
        var style = new QuestLineStyle(Colors.White, Colors.Green, Colors.Red, 0.4f, 10);
        var line = new QuestLineState();
        line.Bind(3, style);
        Assert.True(line.Visible);
        Assert.Equal(0f, line.Opacity);
        // the fade-in (1 s, linear) starts on the next update (t = 0 there) and is deleted on the update after its end
        float now = 0f;
        line.Update(now, 0.1f, false, false, style);
        Assert.Equal(0f, line.Opacity);
        now = 0.5f;
        line.Update(now, 0.5f, false, false, style);
        Assert.Equal(0.5f, line.Opacity);
        now = 1f;
        line.Update(now, 0.5f, false, false, style);
        Assert.Equal(1f, line.Opacity);
        Assert.Equal(1, line.Animations);
        Assert.Equal(10f, line.Timer);
        now = 1.5f;
        line.Update(now, 0.5f, false, false, style);
        Assert.Equal(0, line.Animations);
        Assert.Equal(9.5f, line.Timer);
        while (line.Timer > 0f) line.Update(now += 0.5f, 0.5f, false, false, style);
        // the fade to inactiveOpacity: smootherstep of the lerped value (S 006278f0), so it ends at S(0.4) = 0.31744
        Assert.Equal(1, line.Animations);
        line.Update(now += 0.5f, 0.5f, false, false, style);
        Assert.Equal(1f, line.Alpha);
        line.Update(now += 0.5f, 0.5f, false, false, style);
        Assert.Equal(QuestLineState.Smootherstep(0.7f), line.Alpha);
        line.Update(now += 0.5f, 0.5f, false, false, style);
        Assert.Equal(0.31744f, line.Alpha, 5);
        line.Update(now += 0.5f, 0.5f, false, false, style);
        Assert.Equal(0, line.Animations);
        Assert.Equal(0.31744f, line.Alpha, 5);
        // the cursor over it: the timer again, the alpha back from inactiveOpacity, eased, to 1
        line.Update(now += 0.5f, 0.5f, true, false, style);
        Assert.Equal(1, line.Animations);
        line.Update(now += 0.5f, 0.5f, false, false, style);
        Assert.Equal(0.31744f, line.Alpha, 5);
        line.Update(now += 1f, 1f, false, false, style);
        Assert.Equal(1f, line.Alpha);
        // rebinding a bound line keeps its state
        line.Bind(5, style);
        Assert.Equal(5, line.Slot);
        Assert.Equal(1f, line.Opacity);
    }

    [Fact]
    public void AQuestLineBoundAgainStopsItsFirstRunningAnimation()
    {
        // nUi_FadeInObject S 004c3d50: the first owned animation (kind 0, either class), when started and not finished, is
        // stopped and the fade-in starts at the current opacity
        var style = new QuestLineStyle(Colors.White, Colors.Green, Colors.Red, 0.4f, 10);
        var line = new QuestLineState();
        line.Bind(3, style);
        line.Update(0f, 0f, false, false, style);
        line.Update(0.25f, 0.25f, false, false, style);
        Assert.Equal(0.25f, line.Opacity);
        line.Unbind();
        line.Bind(4, style);
        Assert.Equal(0.25f, line.Opacity);
        Assert.Equal(2, line.Animations);
        line.Update(1f, 0.75f, false, false, style);
        Assert.Equal(1, line.Animations);
        Assert.Equal(0.25f, line.Opacity);
        // a fade not yet started is not stopped: the new one starts at 0
        var fresh = new QuestLineState();
        fresh.Bind(1, style);
        fresh.Unbind();
        fresh.Bind(2, style);
        Assert.Equal(0f, fresh.Opacity);
        Assert.Equal(2, fresh.Animations);
    }

    [Theory]
    [InlineData("0.4", 0.4)]
    [InlineData("0.4f", 0.4)]
    [InlineData("  0.4", 0.4)]
    [InlineData("4e-1", 0.4)]
    [InlineData("4D-1", 0.4)]
    [InlineData("1-2", 1.0)]
    [InlineData("1e", 1.0)]
    [InlineData("-.5", -0.5)]
    [InlineData("abc", 0.0)]
    [InlineData("", 0.0)]
    public void XmlFloatsAreReadAsAtofReadsThem(string text, double value) =>
        Assert.Equal(value, CrtNumbers.Atof(text));

    [Theory]
    [InlineData("300", 300)]
    [InlineData(" +12x", 12)]
    [InlineData("-7", -7)]
    [InlineData("4.9", 4)]
    [InlineData("abc", 0)]
    [InlineData("99999999999", int.MaxValue)]
    [InlineData("-99999999999", int.MinValue)]
    public void XmlIntegersAreReadAsAtolReadsThem(string text, int value) =>
        Assert.Equal(value, CrtNumbers.Atol(text));

    // ── the message list ──────────────────────────────────────────────────────────────────────────────────────────

    static MessagePosted Post(string key, int type, int x = -1, int y = -1, string? arg = null, bool refresh = false, int distance = 1) =>
        new(0, key, type, new MapPos(x, y)) { Args = arg is null ? Array.Empty<string>() : new[] { arg }, Refresh = refresh, RefreshDistance = distance };

    // the posters as the simulation emits them: a geologist's find (S 0077b2f0, refreshed within 7 cells) and a blocked flag
    // (S 0064dae0 → PlayerMessages_SendOrRefreshToPlayer S 005c0270: an empty argument, refreshed on the same cell)
    static MessagePosted Found(int x, int y, string good) =>
        Post("!Found Resource", 2, x, y, good, refresh: true, distance: 7);    // S 0077b2f0 (GameConfigDef.Gatherers)

    static MessagePosted Blocked(int x, int y) => Post("!flag blocked", 3, x, y, "", refresh: true);

    [Fact]
    public void MessagesAreListedOldestFirstAndARefreshResetsTheMatch()
    {
        var store = new MessageStore();
        store.Post(Post("!Building constructed", 7, 51, 60, "WoodcutterHut"));
        store.Post(Blocked(46, 55));
        store.Post(Found(40, 40, "Stone"));
        Assert.Equal(new[] { "!Building constructed", "!flag blocked", "!Found Resource" }, store.Messages.Select(m => m.Key));
        Assert.Equal(new[] { 7, 3, 2 }, store.Messages.Select(m => m.Type));
        store.Tick(100f);
        // a find of the same good within hex distance 6 only resets the time (S 005c1e40 with maxDist 7); the message keeps its cell
        var again = store.Post(Found(46, 40, "Stone"));
        Assert.Same(store.Messages[2], again);
        Assert.Equal(new MapPos(40, 40), again.Cell);
        Assert.Equal(MessageStore.Lifetime, again.TimeRemaining);
        Assert.Equal(500f, store.Messages[0].TimeRemaining);
        // the flag still blocked: the same row again (distance 1 = the same cell)
        Assert.Same(store.Messages[1], store.Post(Blocked(46, 55)));
        Assert.Equal(MessageStore.Lifetime, store.Messages[1].TimeRemaining);
        // 7 cells away, another good, or another flag: new rows
        store.Post(Found(47, 40, "Stone"));
        store.Post(Found(41, 40, "IronOre"));
        store.Post(Blocked(47, 55));
        Assert.Equal(6, store.Count);
        // the time runs out: removed at ≤ 0 (the first, never refreshed)
        store.Tick(500f);
        Assert.True(store.RemoveExpired());
        Assert.Equal(new[] { "!flag blocked", "!Found Resource", "!Found Resource", "!Found Resource", "!flag blocked" },
            store.Messages.Select(m => m.Key));
        Assert.False(store.RemoveExpired());
        Assert.True(store.Remove(store.Messages[0].Id));
        Assert.Equal(4, store.Count);
    }

    [Fact]
    public void ListFiltersTypesAndShowsTheNewestSevenUntilScrolledUp()
    {
        BaseSelection.Ensure();
        var store = new MessageStore();
        var list = new MessageListModel(store);
        for (int i = 0; i < 9; i++) store.Post(Post($"!m{i}", 1 + i % 8, i, i));
        list.Refresh();
        Assert.Equal(9, list.FilteredMessages.Count);
        Assert.Equal(2, list.ScrollIndex);                                      // stick to the newest: count − 7
        Assert.Equal(new[] { "!m2", "!m3", "!m4", "!m5", "!m6", "!m7", "!m8" }, list.Shown.Select(m => m.Key));
        Assert.True(list.CanScrollUp);
        Assert.False(list.CanScrollDown);
        list.ScrollUp();
        Assert.Equal(1, list.ScrollIndex);
        Assert.False(list.StickToNewest);
        store.Post(Post("!m9", 3));
        list.Refresh();
        Assert.Equal(1, list.ScrollIndex);                                      // not stuck: the window stays
        list.ScrollDown();
        list.ScrollDown();
        Assert.True(list.StickToNewest);
        Assert.Equal(3, list.ScrollIndex);
        // the filter: a type off leaves the list; letters (8) have no filter entry
        list.SetFilter(1, false);
        Assert.DoesNotContain(list.FilteredMessages, m => m.Type == 1);
        Assert.Contains(list.FilteredMessages, m => m.Type == 8);
        Assert.Null(MessageKinds.Of(8)!.FilterEntry);
        Assert.Equal(0, MessageKinds.Of(1)!.FilterEntry);
        Assert.Equal(6, MessageKinds.Of(7)!.FilterEntry);
        Assert.Equal(1, MessageKinds.TypeOfFilterEntry(0));
        Assert.Equal(7, MessageKinds.TypeOfFilterEntry(6));
        Assert.Null(MessageKinds.TypeOfFilterEntry(7));
        // a type without a kind (the original's ≥ 9) is never listed
        store.Post(Post("!odd", 9));
        list.Refresh();
        Assert.DoesNotContain(list.FilteredMessages, m => m.Key == "!odd");
        // the row's opacity falls with the time
        Assert.Equal(1f, MessageListModel.RowAlpha(store.Messages[0], 0.4f));
        store.Messages[0].TimeRemaining = 300f;
        Assert.Equal(0.7f, MessageListModel.RowAlpha(store.Messages[0], 0.4f), 5);
    }

    [Theory]
    [InlineData(1, 240f, "message1", 1)]
    [InlineData(2, 280f, "message0", 0)]
    [InlineData(3, 360f, "message0", 0)]
    [InlineData(4, 160f, "message0", 0)]
    [InlineData(5, 200f, "message0", 5)]
    [InlineData(6, 320f, "message0", 0)]
    [InlineData(7, 80f, "message0", 0)]
    [InlineData(8, 0f, "message0", 0)]
    [InlineData(0, 80f, "message0", 0)]
    public void MessageKindsGiveTheirIconSoundAndSymbol(int type, float iconX, string sound, int symbol)
    {
        BaseSelection.Ensure();
        var kind = MessageKinds.Of(type)!;
        Assert.Equal("ui_ingame5", kind.IconTexture);
        Assert.Equal(new Godot.Rect2(iconX, 800f, 40f, 37f), kind.Icon);
        Assert.Equal(sound, kind.Sound);
        Assert.Equal(symbol, kind.MinimapSymbol);
    }

    [Fact]
    public void TheOriginalsNineTypesHaveKindsAndNoOther()
    {
        BaseSelection.Ensure();
        for (int type = -1; type < 12; type++) Assert.Equal(type is >= 0 and <= 8, MessageKinds.Of(type) is not null);
    }

    [Fact]
    public void RowTitleCarriesTheArgumentInBrackets()
    {
        var m = new PlayerMessage { Id = 1, Key = "!Building constructed", Arg = "WoodcutterHut", Type = 7 };
        Assert.EndsWith(")", MessageListView.Title(m));
        Assert.Contains(" (", MessageListView.Title(m));
        Assert.DoesNotContain("(", MessageListView.Title(new PlayerMessage { Id = 2, Key = "!flag blocked", Type = 3 }));
    }

    [Fact]
    public void MinimapSymbolsExpireAfterTheirLifetime()
    {
        var s = MinimapSymbols.Read(XDocument.Parse("<mapSymbols><symbol type=\"0\" name=\"Message\" texture=\"ui_ingame4\" mapping=\"852 460 22 18\" center=\"2 3\" lifetime=\"3\"/>"
            + "<symbol type=\"2\" name=\"Quest\" texture=\"ui_ingame4\" mapping=\"902 460 8 19\" center=\"2 3\" lifetime=\"-1\"/></mapSymbols>"));
        s.Add(0, 4, 5);
        s.Add(2, 6, 7);
        s.Add(0, -1, 5);                                                        // a negative cell is ignored
        Assert.Equal(2, s.Symbols.Count);
        for (int i = 0; i < 2; i++) s.TickExpire();
        Assert.Equal(2, s.Symbols.Count);
        s.TickExpire();
        Assert.Single(s.Symbols);
        Assert.Equal(2, s.Symbols[0].Type);
    }

    // ── the statistics curves ─────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0f, 60)]
    [InlineData(1f, 960)]
    [InlineData(0.5f, 510)]
    [InlineData(0.01f, 66)]                                                     // round(69) = 69 → 66
    public void TimeRangeIsTheSlidersSixMinuteSteps(float v, int minutes) => Assert.Equal(minutes, StatisticsCurves.TimeRange(v));

    [Fact]
    public void CurvesAreSmoothedFromTheOldPointsAndAnchoredRight()
    {
        var points = StatisticsCurves.Points(new[] { 0, 10, 0, 10 }, 10, 4);
        Assert.Equal(new[] { new Vector2(0, 0), new Vector2(1 / 3f, 1), new Vector2(2 / 3f, 0), new Vector2(1, 1) }, points);
        var once = StatisticsCurves.Smooth(points, 0.2f, 1);
        Assert.Equal(new Vector2(1 / 3f, 0.8f), once[1]);                       // 1 + ((0 + 0) / 2 − 1) · 0.2
        Assert.Equal(new Vector2(2 / 3f, 0.2f), once[2]);                       // from the points before the pass
        Assert.Equal(points[0], once[0]);
        Assert.Equal(points[3], once[3]);
        Assert.Equal(StatisticsCurves.Smooth(once, 0.2f, 1), StatisticsCurves.Smooth(points, 0.2f, 2));
        // four samples in a 60-minute range: the curve takes the right 4/60 of the plot
        var (scale, offset) = StatisticsCurves.Horizontal(4, 60, 722);
        Assert.Equal(4 / 60f, scale, 6);
        Assert.Equal(722 - 722 * 4 / 60f, offset, 3);
        // a point list longer than the series is cut to it; max 0 counts as 1
        Assert.Equal(2, StatisticsCurves.Points(new[] { 3, 5 }, 0, 9).Length);
        Assert.Equal(new Vector2(1, 5), StatisticsCurves.Points(new[] { 3, 5 }, 0, 9)[1]);
        Assert.Equal(0, StatisticsCurves.TimeLabel(0, 30, 60));
        Assert.Equal(30, StatisticsCurves.TimeLabel(6, 30, 60));
        Assert.Equal(20, StatisticsCurves.TimeLabel(5, 30, 60));
    }

    [Fact]
    public void TheMinimapsViewFrameIsClippedToTheRoundPicture()
    {
        // DrawCameraFrustum S 005f2a50 with Math_IntersectLineCircle2D S 005f23f0: circle around the centre, radius half the width
        var size = new Vector2(100, 100);
        // both ends inside: drawn as it is
        Assert.Equal((new Vector2(40, 50), new Vector2(60, 50)), MinimapView.ClipToCircle(new Vector2(40, 50), new Vector2(60, 50), size));
        // the end outside moves onto the circle (t1), the start outside too (t2)
        var seg = MinimapView.ClipToCircle(new Vector2(-50, 50), new Vector2(150, 50), size)!.Value;
        Assert.Equal(0f, seg.A.X, 4);
        Assert.Equal(100f, seg.B.X, 4);
        // a line that passes the circle by is dropped
        Assert.Null(MinimapView.ClipToCircle(new Vector2(-50, -10), new Vector2(150, -10), size));
        // an end outside whose crossing lies beyond the segment (t1 > 1) drops it
        Assert.Null(MinimapView.ClipToCircle(new Vector2(-50, 50), new Vector2(-20, 50), size));
        Assert.True(MinimapView.IntersectLineCircle(new Vector2(0, 50), new Vector2(1, 0), new Vector2(50, 50), 50, out float t1, out float t2));
        Assert.Equal((100f, 0f), (t1, t2));
    }
}
