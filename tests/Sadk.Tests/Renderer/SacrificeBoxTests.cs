using Core.Game;
using Core.Game.Map;
using Core.Game.Rendering.Selection;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The sacrifice site's boxes and actions (sadk-resurrected docs/sim/ingame-ui.md §3.6, §3.7; quests-sacrifices-stats.md §3.2):
/// the offers of each tribe's site as the map file lists them, the select box's rows and button looks, the running box's
/// headline, costs and time, the availability of actions 21 / 22 / 23, and the commands a sacrifice button and action 22 send
/// (0x20024, 0x20027, 0x20026) reaching the simulation. The world cases need the converted installation (MP_2P_steinfjord).
/// </summary>
public sealed class SacrificeBoxTests
{
    sealed class Session
    {
        public required World World { get; init; }
        public MenuSelection Selection { get; set; } = null!;
        public List<IGameCommand> Sent { get; } = new();
        public List<CommandResult> Results { get; } = new();
        public ISacrificesView View => World.View<ISacrificesView>()!;
    }

    static Session? Open(string map = "MP_2P_steinfjord", int? tribe = null)
    {
        if (!MatchKit.Available) return null;
        var loaded = MatchKit.Map(map);
        var setup = tribe is { } t ? MatchKit.Setup(loaded, (_, s) => s.Kind == SlotKind.Closed ? s : s with { Tribe = t }) : null;
        var world = MatchKit.Build(loaded, setup);
        world.TakeEvents();
        var session = new Session { World = world };
        session.Selection = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c =>
            {
                session.Sent.Add(c);
                var r = world.Execute(c, 0);
                session.Results.Add(r);
                return r.Accepted;
            });
        return session;
    }

    // an olympic flame of player 0 (a sacrifice building that stands finished at once, construction time −1), placed as
    // SacrificeTests places it
    static Building PlaceSite(World world)
    {
        var village = world.System<VillageSystem>();
        var type = world.Registry!.Get(BaseKinds.Building, "sacrificeOlympicFlame");
        var def = (BuildingDef)type.Definition;
        var castle = village.Buildings.First(b => b.Owner == 0);
        var map = world.System<MapSystem>();
        bool Free(MapPos c) => HexGrid.Distance(c, castle.Cell) >= 4 && map.InMap(c) && map.TerritoryAt(c) == 0
            && HexGrid.Spiral(c, 2).All(n => map.InMap(n) && map.TerritoryAt(n) == 0
                && !map.HasBits(n, GridBits.Blocked | GridBits.Building | GridBits.Water)
                && !map.ObjectAt(n, CellLayer.Flag).IsValid && !map.ObjectAt(n, CellLayer.Street).IsValid)
            && !map.ObjectAt(HexGrid.Step(c, 1), CellLayer.Flag).IsValid;
        var spiral = HexGrid.Spiral(castle.Cell, 16).ToList();
        var cell = spiral.FirstOrDefault(c => map.Query.CanPlaceBuildingTypeAt(def, c, 0), MapPos.None);
        if (cell.IsNone) cell = spiral.FirstOrDefault(Free, MapPos.None);
        var site = village.PlaceBuilding(world.System<PlayerTable>()[0], type, cell);
        world.TakeEvents();
        return site;
    }

    static SacrificeBoxContent Box(Session s, Building site) =>
        BaseSelection.Read<SacrificeBoxPart>(s.World, s.Selection.Kind, new SelectionTarget(GameSelection.Building, site.Id)).Content!;

    // ── the offers ───────────────────────────────────────────────────────────────────────────────────────────────

    [Heavy]
    [Fact]
    public void EachTribesSiteOffersTheMapsListForThatTribe()
    {
        if (!MatchKit.Available) return;
        foreach (var name in new[] { "MP_2P_steinfjord", "MP_6P_ship_ahoi" })
        {
            var map = MatchKit.Map(name);
            foreach (var tribe in MatchKit.Registry.Entries(BaseKinds.Tribe))
            {
                int id = tribe.OriginalId!.Value;
                if (Open(name, id) is not { } s) return;
                var offered = s.View.Offers(0).Select(e => e.OriginalId!.Value).ToArray();
                Assert.True(map.Map.Info.Sacrifices.TryGetValue(id, out var expected), $"{name}: no list for {tribe.Key}");
                Assert.NotEmpty(offered);
                Assert.Equal(expected, offered);
            }
        }
    }

    // ── the select box ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheSelectBoxSplitsTheOffersByResearchAndShowsTheirLooks()
    {
        if (Open() is not { } s) return;
        var site = PlaceSite(s.World);
        Assert.True(s.Selection.SelectAt(site.Cell));
        Assert.Equal(SelectionKind.SacrificeSelect, s.Selection.Kind);
        Assert.Equal("infoboxSacrificeSelect", InfoBoxes.ElementOf(s.Selection.Kind));
        var box = Box(s, site);
        var offers = s.View.Offers(0);
        var plain = offers.Where(e => ((SacrificeDef)e.Definition).ResearchDuration <= 0).Take(InfoBoxSacrifice.PerRow).ToList();
        var research = offers.Where(e => ((SacrificeDef)e.Definition).ResearchDuration > 0).Take(InfoBoxSacrifice.PerRow).ToList();
        Assert.Equal(plain, box.Row0.Select(l => l.Definition));
        Assert.Equal(research, box.Row1.Select(l => l.Definition));
        Assert.NotEmpty(box.Row0);
        Assert.NotEmpty(box.Row1);
        // a fresh game: the plain ones can be ordered unless the order check says otherwise (no question mark, no fan); the
        // research ones show the question mark and can start their research
        foreach (var l in box.Row0)
        {
            Assert.False(l.QuestionMark);
            Assert.Null(l.Fan);
            Assert.Equal(s.View.CheckCanOrder(site.Id, l.Definition) == 0, l.Enabled);
        }
        foreach (var l in box.Row1)
        {
            Assert.True(l.QuestionMark);
            Assert.True(l.Enabled);
            Assert.Equal(((SacrificeDef)l.Definition.Definition).Name, l.Name);
        }
        // nothing ordered, no research: 21 (code 1), 22 (CheckCanStart's code) and 23 unavailable
        Assert.Equal((false, 1), s.Selection.Availability(GameActions.SacrificeAbortResearch));
        Assert.Equal((false, s.View.CheckCanStart(site.Id)), s.Selection.Availability(GameActions.SacrificeStart));
        Assert.False(s.Selection.Availability(GameActions.SacrificeAbortSacrifice).Available);
    }

    [Fact]
    public void AResearchButtonStartsTheResearchAndTheButtonShowsItsFan()
    {
        if (Open() is not { } s) return;
        var site = PlaceSite(s.World);
        s.Selection.SelectAt(site.Cell);
        var look = Box(s, site).Row1[0];
        s.Selection.SacrificeButtonClicked(look.Definition);
        var sent = Assert.IsType<StartSacrificeResearch>(Assert.Single(s.Sent));
        Assert.Equal(look.Definition.OriginalId, sent.Sacrifice);
        Assert.True(s.Results[0].Accepted);
        Assert.Equal(look.Definition, s.View.ResearchOf(0)!.Value.Definition);
        // the research runs here: its button shows the research fan instead of the question mark; 21 is available now
        var after = Box(s, site).Row1[0];
        Assert.False(after.QuestionMark);
        Assert.NotNull(after.ResearchFan);
        Assert.Equal((true, 0), s.Selection.Availability(GameActions.SacrificeAbortResearch));
    }

    // ── ordering and starting ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AnOrderSwitchesToTheRunningBoxAndAction22StartsIt()
    {
        if (Open() is not { } s) return;
        var site = PlaceSite(s.World);
        s.Selection.SelectAt(site.Cell);
        var look = Box(s, site).Row0.First(l => l.Enabled && ((SacrificeDef)l.Definition.Definition).Target == SacrificeTarget.Owner);
        var def = (SacrificeDef)look.Definition.Definition;
        // the button: 0x20024 for the selected site and the sacrifice
        s.Selection.SacrificeButtonClicked(look.Definition);
        var order = Assert.IsType<OrderSacrifice>(Assert.Single(s.Sent));
        Assert.Equal((site.Id.Value, look.Definition.OriginalId!.Value), (order.Building, order.Sacrifice));
        Assert.True(s.Results[0].Accepted);
        Assert.Equal(VillageSacrifice.Ordered, site.Sacrifice.State);
        // the select box no longer fits: the selection's kind becomes the running box's (ResetAndRefresh)
        s.Selection.Update();
        Assert.Equal(SelectionKind.SacrificeRunning, s.Selection.Kind);
        Assert.Equal("infoboxSacrificeRunning", InfoBoxes.ElementOf(s.Selection.Kind));
        var preparing = Box(s, site);
        Assert.Equal("!PREPARING SACRIFICE", preparing.Title);
        Assert.Null(preparing.Time);
        Assert.Equal(def.Costs.Select(c => (c.Good!.Entry!, 0, c.Amount)), preparing.Costs.Select(c => (c.Good!, c.Amount, c.Max)));
        Assert.False(s.Selection.Availability(GameActions.SacrificeStart).Available);
        // the goods delivered: ready; action 22 (button 3) sends 0x20026 with the owner's index
        site.Requests.ClearAll();
        foreach (var cost in def.Costs) site.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        var ready = Box(s, site);
        Assert.Equal("!SACRIFICE READY", ready.Title);
        Assert.All(ready.Costs, c => Assert.Equal(c.Max, c.Amount));
        Assert.Equal((true, 0), s.Selection.Availability(GameActions.SacrificeStart));
        Assert.Equal(GameActions.SacrificeStart, s.Selection.Actions[2]);
        Assert.Equal(GameActions.SacrificeStart, s.Selection.Press(2));
        var start = Assert.IsType<StartOrderedSacrifice>(s.Sent[^1]);
        Assert.Equal((site.Id.Value, 0), (start.Building, start.Target));
        Assert.True(s.Results[^1].Accepted);
        Assert.Equal(1, site.Sacrifice.State);
        var runs = Box(s, site);
        Assert.Equal("!SACRIFICE", runs.Title);
        Assert.True(runs.BlankCounts);
        Assert.Equal(InfoBoxSacrifice.TimeOf((uint)def.Duration, def.Duration), (runs.Time!, runs.Progress!.Value));
        // abort (23) asks first, then sends 0x20025
        if (s.Selection.Availability(GameActions.SacrificeAbortSacrifice).Available)
        {
            Assert.Equal(GameActions.SacrificeAbortSacrifice, s.Selection.Press(1));
            Assert.Equal(GameActions.SacrificeAbortSacrifice, s.Selection.PendingConfirmation);
            s.Selection.Confirm(true);
            Assert.IsType<AbortSacrifice>(s.Sent[^1]);
        }
    }

    [Fact]
    public void Action22OnASacrificeAgainstOthersAsksForTheTarget()
    {
        if (Open() is not { } s) return;
        var site = PlaceSite(s.World);
        s.Selection.SelectAt(site.Cell);
        var look = Box(s, site).Row0.Concat(Box(s, site).Row1)
            .FirstOrDefault(l => l.Enabled && ((SacrificeDef)l.Definition.Definition).Target != SacrificeTarget.Owner
                && s.View.CheckCanOrder(site.Id, l.Definition) == 0);
        if (look is null) return;
        var def = (SacrificeDef)look.Definition.Definition;
        s.Selection.SacrificeButtonClicked(look.Definition);
        site.Requests.ClearAll();
        foreach (var cost in def.Costs) site.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        s.Selection.Update();
        Assert.Equal(0, s.View.CheckCanStart(site.Id));
        // without the target chooser the button stays unavailable; with it, the press asks for the target and sends nothing
        Assert.Equal((false, 0), s.Selection.Availability(GameActions.SacrificeStart));
        (EntityId Building, Sadk.Engine.Registry.RegistryEntry Def)? asked = null;
        s.Selection.SacrificeTargetRequested += (b, d) => asked = (b, d);
        Assert.Equal((true, 0), s.Selection.Availability(GameActions.SacrificeStart));
        int sent = s.Sent.Count;
        Assert.Equal(GameActions.SacrificeStart, s.Selection.Press(2));
        Assert.Equal((site.Id, look.Definition), asked);
        Assert.Equal(sent, s.Sent.Count);
        // the chooser's choice: 0x20026 against player 1
        s.Selection.StartSacrificeAgainst(site.Id, 1);
        var start = Assert.IsType<StartOrderedSacrifice>(s.Sent[^1]);
        Assert.Equal((site.Id.Value, 1), (start.Building, start.Target));
    }

    [Fact]
    public void TheBarsClickSelectsTheSiteFromTheGameSelectionAndSetsItsCell()
    {
        // SacrificePanel::OnItemClicked S 00624bd0: ResetAndRefresh(1) S 00617db0 = ResetSelection, then in mode 1
        // RefreshFromGameSelection(1, 0) S 00617800 with the building, then the cell = building +0x20/+0x24
        if (Open() is not { } s) return;
        var site = PlaceSite(s.World);
        var castle = s.World.System<VillageSystem>().Buildings.First(b => b.Owner == 0);
        s.Selection.SelectAt(castle.Cell);
        int panels = 0, closed = 0;
        s.Selection.PanelRequested += () => panels++;
        s.Selection.PanelClosed += () => closed++;
        s.Selection.Reset();
        Assert.Equal(MapPos.None, s.Selection.Cell);
        s.Selection.RefreshFrom(new SelectionTarget(GameSelection.Building, site.Id), refreshPanel: true);
        s.Selection.SetCell(site.Cell);
        Assert.Equal((1, 1), (closed, panels));
        Assert.Equal(new SelectionTarget(GameSelection.Building, site.Id), s.Selection.Target);
        Assert.Equal(SelectionKind.SacrificeSelect, s.Selection.Kind);
        Assert.Equal(site.Cell, s.Selection.Cell);
        Assert.Equal(new string?[] { GameActions.BuildingDestroy, GameActions.SacrificeAbortSacrifice, GameActions.SacrificeStart, GameActions.SacrificeAbortResearch },
            s.Selection.Actions);
    }

    [Fact]
    public void ASpentSiteLeavesTheRunningBoxHeadlineAsItWas()
    {
        // InfoBoxSacrificeRunning::Update S 00636d80 writes the headline only when CanStart (S 00561040), state 1 (S 005352e0) or
        // state 3 (S 00560c10); a spent site (state 0, an order cancelled or a sacrifice ended, until its output stock is empty)
        // writes none, so the box keeps the text written last (the layout's "xxx" before any)
        if (Open() is not { } s) return;
        var site = PlaceSite(s.World);
        s.Selection.SelectAt(site.Cell);
        var look = Box(s, site).Row0.First(l => l.Enabled && ((SacrificeDef)l.Definition.Definition).Target == SacrificeTarget.Owner);
        s.Selection.SacrificeButtonClicked(look.Definition);
        s.Selection.Update();
        Assert.Equal(SelectionKind.SacrificeRunning, s.Selection.Kind);
        Assert.Equal("!PREPARING SACRIFICE", Box(s, site).Title);
        var def = (SacrificeDef)look.Definition.Definition;
        var good = def.Costs[0].Good!.Entry!;
        site.InputStock.AddEntry(good, 1);
        s.World.System<SacrificeSystem>().CancelOrder(site);
        Assert.Equal(VillageSacrifice.Spent, site.Sacrifice.State);
        Assert.Equal(1, site.OutputStock.GetCount(good));
        s.Selection.Update();
        Assert.Equal(SelectionKind.SacrificeRunning, s.Selection.Kind);
        var spent = Box(s, site);
        Assert.Null(spent.Title);
        Assert.Null(spent.Time);
        Assert.False(spent.BlankCounts);
        Assert.Equal(1, spent.Costs.First(c => c.Good == good).Amount);
    }

    // ── the original's numbers ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheRunningBoxWritesItsTimeAsTheOriginal()
    {
        Assert.Equal(("15:00", 0f), InfoBoxSacrifice.TimeOf(9000, 9000));
        Assert.Equal(("1:01", (9000f - 615f) / 9000f), InfoBoxSacrifice.TimeOf(615, 9000));
        Assert.Equal("0:00", InfoBoxSacrifice.TimeOf(9, 9000).Time);
        Assert.Equal(("-", 1f), InfoBoxSacrifice.TimeOf(100001, 200000));
        Assert.Equal("166:40", InfoBoxSacrifice.TimeOf(100000, 200000).Time);
    }

    [Fact]
    public void TheFanSweepsAsTheOriginal()
    {
        // invert (both fans of t_sacrificebutton): the rest of the turn from the progress; reverse: from 1 − progress
        Assert.Equal((256, 1024), UiAlphaFan.Range(0.25f, invert: true, reverse: false));
        Assert.Equal((768, 1024), UiAlphaFan.Range(0.25f, invert: true, reverse: true));
        Assert.Equal((0, 256), UiAlphaFan.Range(0.25f, invert: false, reverse: false));
        Assert.Equal((512, 1024), UiAlphaFan.Range(0.5f, invert: true, reverse: false));
        // five segments from 12 o'clock clockwise: 256 units are 3 o'clock
        var d = UiAlphaFan.Directions(256, 1024);
        Assert.Equal(UiAlphaFan.Segments + 1, d.Length);
        Assert.Equal(1f, d[0].X, 5);
        Assert.Equal(0f, d[0].Y, 5);
        Assert.Equal(0f, d[^1].X, 5);
        Assert.Equal(-1f, d[^1].Y, 5);
    }
}
