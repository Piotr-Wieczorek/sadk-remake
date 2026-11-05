using System.Xml.Linq;
using Core.Game.Net;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Selection;
using Core.Game.Transport;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Lua;
using Sadk.Tests.Simulation;
using CoreRemoveFlag = Core.Game.Net.RemoveFlag;
using CoreRemoveStreet = Core.Game.Net.RemoveStreet;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The world click's selection without a scene tree (sadk-resurrected docs/sim/ingame-ui.md §3.5-§3.7, game-commands.md §3.4,
/// §5.1): what a click selects per kind, the actions of each kind, the command each button sends, the street placement mode's
/// transitions from the simulation's planner events and its preview, the info boxes' contents and the layouts read from the
/// original's files. The world cases need the converted installation (MP_2P_steinfjord: the local castle at (46, 56) with its
/// flag at (46, 55), the enemy castle at (68, 56)).
/// </summary>
public sealed class SelectionTests
{
    const string MapName = "MP_2P_steinfjord";
    static readonly MapPos CastleFlag = new(46, 55), Castle = new(46, 56), EnemyCastle = new(68, 56);

    sealed class Session
    {
        public required World World { get; init; }
        public List<IGameCommand> Sent { get; } = new();
        public List<CommandResult> Results { get; } = new();
        public MenuSelection Selection { get; set; } = null!;

        // the planner events and refusals of the executed commands, as the match's tick records would bring them
        public void Publish()
        {
            foreach (var e in World.TakeEvents()) Selection.Apply(e);
        }
    }

    static Session? Open()
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(MapName);
        var world = MatchKit.Build(map);
        world.TakeEvents();
        var s = new Session { World = world };
        s.Selection = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c =>
            {
                s.Sent.Add(c);
                var r = world.Execute(c, 0);
                s.Results.Add(r);
                return r.Accepted;
            });
        return s;
    }

    static IStreetNetQueries Queries(World w) => w.View<IStreetNetQueries>()!;

    // a free cell at hex distance d of the castle's flag where a flag fits and a land street reaches
    static MapPos Target(World w, int d)
    {
        var cells = new List<MapPos>();
        foreach (var c in HexGrid.Ring(CastleFlag, d))
            if (w.Map!.InMap(c) && Queries(w).CanPlaceFlagAt(0, c) && Queries(w).PreviewStreet(0, StreetType.Land, new[] { CastleFlag }, c, cells))
                return c;
        throw new InvalidOperationException($"no street target at distance {d}");
    }

    // ── what a click selects ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ClickSelectsTheOwnFlagAndOpensItsBox()
    {
        if (Open() is not { } s) return;
        Assert.True(s.Selection.SelectAt(CastleFlag));
        Assert.Equal(GameSelection.Flag, s.Selection.Target.Kind);
        Assert.Equal(SelectionKind.Flag, s.Selection.Kind);
        Assert.Equal(new string?[] { GameActions.FlagDestroy, GameActions.FlagBuildStreet, null, null }, s.Selection.Actions);
        Assert.Equal("infoboxFlag", InfoBoxes.ElementOf(s.Selection.Kind));
    }

    [Fact]
    public void ClickOnACastleSelectsItsBuildingByOwner()
    {
        if (Open() is not { } s) return;
        // the own castle: a territory building and a store → the store's box (0xd) with destroy
        Assert.True(s.Selection.SelectAt(Castle));
        Assert.Equal(GameSelection.Building, s.Selection.Target.Kind);
        Assert.Equal(SelectionKind.Depot, s.Selection.Kind);
        Assert.Equal(new string?[] { GameActions.BuildingDestroy, null, null, null }, s.Selection.Actions);
        // the enemy's castle: a territory building of an enemy → the attack (6), no box
        Assert.True(s.Selection.SelectAt(EnemyCastle));
        Assert.Equal(SelectionKind.Attack, s.Selection.Kind);
        Assert.Null(InfoBoxes.ElementOf(s.Selection.Kind));
        Assert.Equal(GameActions.AttackBegin, s.Selection.Actions[0]);
        // the enemy's flag is not selectable (only the local player's flags are)
        Assert.NotEqual(GameSelection.Flag, SelectionRules.Pick(s.World, 0, new MapPos(68, 55)).Kind);
    }

    [Fact]
    public void ClickOnEmptyLandSelectsNothing()
    {
        if (Open() is not { } s) return;
        var free = Target(s.World, 4);
        Assert.False(s.Selection.SelectAt(free));
        Assert.Equal(SelectionKind.None, s.Selection.Kind);
        Assert.Equal(new string?[] { null, null, null, null }, s.Selection.Actions);
    }

    [Fact]
    public void SiteSelectsTheConstructionBoxAndItsActions()
    {
        if (Open() is not { } s) return;
        Assert.True(MatchKit.Registry.TryGet(BaseKinds.Building, "woodCutter", out var wood));
        Assert.True(s.World.Execute(new PlaceBuilding(wood.OriginalId!.Value, 51, 60), 0).Accepted);
        Assert.True(s.Selection.SelectAt(new MapPos(51, 60)));
        Assert.Equal(SelectionKind.Construction, s.Selection.Kind);
        Assert.Equal(new string?[] { GameActions.BuildingDestroy, GameActions.ConstructionPause, null, null }, s.Selection.Actions);
        // the content: the box's headline, the building, a fresh site at 0 %
        var content = BaseSelection.Read<ConstructionBoxPart>(s.World, s.Selection.Kind, s.Selection.Target, "!WORKINGPLACE");
        Assert.Equal("!WORKINGPLACE", content.Headline);
        Assert.Same(wood.Definition, content.Building);
        Assert.Equal(0f, content.Progress);
        Assert.Equal("0%", InfoBoxContent.Percent(content.Progress!.Value));
    }

    [Fact]
    public void OwnStreetIsSelectedBetweenItsFlags()
    {
        if (Open() is not { } s) return;
        var to = Target(s.World, 4);
        Assert.True(s.World.Execute(new StartStreet(CastleFlag.X, CastleFlag.Y, false), 0).Accepted);
        Assert.True(s.World.Execute(new ExtendStreet(to.X, to.Y), 0).Accepted);
        Assert.True(s.World.Execute(new CreateFlag(to.X, to.Y), 0).Accepted);
        var street = s.World.View<IStreetNetView>()!.StreetsOf(0)[^1];
        var middle = street.Path[street.Path.Count / 2];
        Assert.True(s.Selection.SelectAt(middle));
        Assert.Equal(GameSelection.Street, s.Selection.Target.Kind);
        Assert.Equal(street.Id, s.Selection.Target.Id);
        Assert.Equal(SelectionKind.Street, s.Selection.Kind);
        Assert.Equal(new string?[] { GameActions.StreetDestroy, GameActions.FlagCreate, null, null }, s.Selection.Actions);
        // the street's remove button asks first, then sends 0x20009 with the street's id
        Assert.Equal(GameActions.StreetDestroy, s.Selection.Press(0));
        Assert.Empty(s.Sent);
        Assert.Equal(GameActions.StreetDestroy, s.Selection.PendingConfirmation);
        s.Selection.Confirm(true);
        Assert.Equal(new CoreRemoveStreet(street.Id.Value), Assert.Single(s.Sent));
        Assert.Equal(0x20009u, s.World.Catalog.Commands.Of(s.Sent[0]).Original);
        Assert.True(s.Results[0].Accepted);
    }

    // ── the buttons' commands ────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void FlagButtonsSendTheirCommands()
    {
        if (Open() is not { } s) return;
        // the castle's flag cannot be removed: block reason 2 (headquarters), its failure text from the layout
        s.Selection.SelectAt(CastleFlag);
        var (available, code) = s.Selection.Availability(GameActions.FlagDestroy);
        Assert.False(available);
        Assert.Equal(2, code);
        Assert.Null(s.Selection.Press(0));
        Assert.Empty(s.Sent);
        // a flag of its own: removal asks, then 0x20005 with the flag's id
        var cell = Target(s.World, 4);
        Assert.False(s.Selection.SelectAt(cell));
        s.Selection.SelectCell(cell);
        Assert.Equal(new string?[] { GameActions.FlagCreate, null, null, null }, s.Selection.Actions);
        Assert.True(s.Selection.Availability(GameActions.FlagCreate).Available);
        Assert.Equal(GameActions.FlagCreate, s.Selection.Press(0));
        Assert.Equal(new CreateFlag(cell.X, cell.Y), s.Sent[^1]);
        Assert.Equal(0x20004u, s.World.Catalog.Commands.Of(s.Sent[^1]).Original);
        var flag = s.World.Map!.ObjectAt(cell, CellLayer.Flag);
        Assert.True(flag.IsValid);
        s.Selection.SelectAt(cell);
        Assert.Equal(SelectionKind.Flag, s.Selection.Kind);
        Assert.Equal(GameActions.FlagDestroy, s.Selection.Press(0));
        s.Selection.Confirm(true);
        Assert.Equal(new CoreRemoveFlag(flag.Value), s.Sent[^1]);
        Assert.Equal(0x20005u, s.World.Catalog.Commands.Of(s.Sent[^1]).Original);
        Assert.False(s.World.Map!.ObjectAt(cell, CellLayer.Flag).IsValid);
    }

    [Fact]
    public void ConfirmationNoSendsNothing()
    {
        if (Open() is not { } s) return;
        var cell = Target(s.World, 4);
        s.World.Execute(new CreateFlag(cell.X, cell.Y), 0);
        s.Selection.SelectAt(cell);
        s.Selection.Press(0);
        s.Selection.Confirm(false);
        Assert.Empty(s.Sent);
        Assert.Null(s.Selection.PendingConfirmation);
    }

    [Fact]
    public void BuildingButtonsSendTheirTypedCommands()
    {
        if (Open() is not { } s) return;
        s.Selection.SelectAt(Castle);
        // the castle is a headquarters type: block reason 1, nothing sent
        Assert.Equal((false, 1), s.Selection.Availability(GameActions.BuildingDestroy));
        Assert.Null(s.Selection.Press(0));
        Assert.Empty(s.Sent);
        // a site of its own: destroy asks, then sends 0x20003 with its id; pause sends 0x20029
        Assert.True(MatchKit.Registry.TryGet(BaseKinds.Building, "woodCutter", out var wood));
        Assert.True(s.World.Execute(new PlaceBuilding(wood.OriginalId!.Value, 51, 60), 0).Accepted);
        s.Selection.SelectAt(new MapPos(51, 60));
        var site = s.Selection.Target.Id;
        Assert.Equal(GameActions.ConstructionPause, s.Selection.Press(1));
        Assert.Equal(0x20029u, s.World.Catalog.Commands.Of(Assert.Single(s.Sent)).Original);
        // paused: the second button shows resume (S 00622f10)
        Assert.Equal(GameActions.ConstructionResume, s.Selection.ShownAction(1));
        Assert.Equal(GameActions.BuildingDestroy, s.Selection.Press(0));
        s.Selection.Confirm(true);
        Assert.Equal(0x20003u, s.World.Catalog.Commands.Of(s.Sent[^1]).Original);
        Assert.Equal(new DestroyBuilding(site.Value), s.Sent[^1]);
        Assert.Equal(new PauseConstruction(site.Value), s.Sent[0]);
        // an action that is not registered is unavailable and does nothing
        Assert.Equal((false, -1), s.Selection.Availability("no.such.action"));
    }

    // ── street placement ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void StreetModeFollowsThePlannerToAFlag()
    {
        if (Open() is not { } s) return;
        var sel = s.Selection;
        var to = Target(s.World, 5);
        s.World.Execute(new CreateFlag(to.X, to.Y), 0);
        s.World.TakeEvents();
        // the flag's "build street" action: mode 3 at the flag, the selection reset, nothing sent
        sel.SelectAt(CastleFlag);
        Assert.Equal(GameActions.FlagBuildStreet, sel.Press(1));
        Assert.Equal(3, sel.Mode);
        Assert.Equal(SelectionKind.None, sel.Kind);
        Assert.Equal(new[] { CastleFlag }, sel.Street!.Waypoints);
        Assert.Empty(s.Sent);
        // a click on the other flag: 0x20006 at the start, then 0x20008 to the flag; the plan can be completed
        Assert.Equal(StreetClick.Accepted, sel.ClickInStreetMode(to));
        Assert.Equal(new IGameCommand[] { new StartStreet(CastleFlag.X, CastleFlag.Y, false), new ExtendStreet(to.X, to.Y) }, s.Sent);
        Assert.Equal(0x20006u, s.World.Catalog.Commands.Of(s.Sent[0]).Original);
        Assert.Equal(0x20008u, s.World.Catalog.Commands.Of(s.Sent[1]).Original);
        Assert.True(sel.Street.PlanCanComplete);
        var plan = sel.Street.Plan.ToList();
        Assert.Equal(CastleFlag, plan[0]);
        Assert.Equal(to, plan[^1]);
        // the simulation built it: planner state 5, then 4; the mode ends and the next update leaves mode 3
        s.Publish();
        Assert.True(sel.Street.Ended);
        var built = s.World.View<IStreetNetView>()!.StreetsOf(0)[^1];
        Assert.Equal(plan, built.Path);
        sel.Update();
        Assert.Equal(1, sel.Mode);
        Assert.Null(sel.Street);
        Assert.Equal(2, s.Sent.Count);
    }

    [Fact]
    public void StreetModeEndsOnAFreeCellWithTheCreateFlagButton()
    {
        if (Open() is not { } s) return;
        var sel = s.Selection;
        var to = Target(s.World, 4);
        sel.SelectAt(CastleFlag);
        sel.Press(1);
        Assert.Equal(StreetClick.Accepted, sel.ClickInStreetMode(to));
        s.Publish();
        Assert.False(sel.Street!.Ended);
        Assert.False(sel.Street.PlanCanComplete);
        Assert.Equal(sel.Street.Plan, s.World.View<IStreetNetView>()!.StreetsOf(0)[^1].Path);
        // the last waypoint again: the street box (0x12) for the cell, with destroy (cancel) and create flag
        Assert.Equal(StreetClick.LastWaypoint, sel.ClickInStreetMode(to));
        Assert.Equal(3, sel.Mode);
        Assert.Equal(SelectionKind.Street, sel.Kind);
        Assert.Equal(new string?[] { GameActions.StreetDestroy, GameActions.FlagCreate, null, null }, sel.Actions);
        // create flag: 0x20004 at the cell, then the placement cancelled without 0x20007 (deferred)
        Assert.Equal(GameActions.FlagCreate, sel.Press(1));
        Assert.Equal(new CreateFlag(to.X, to.Y), s.Sent[^1]);
        Assert.Equal(1, sel.Mode);
        Assert.DoesNotContain(s.Sent, c => c is CancelStreet);
        s.Publish();
        Assert.True(sel.Street.Ended);
        var built = s.World.View<IStreetNetView>()!.StreetsOf(0)[^1];
        Assert.True(built.Attached);
        Assert.Equal(to, built.Path[^1]);
    }

    [Fact]
    public void ARightClickInStreetPlacementWithoutAStreetModeIsConsumedAndChangesNothing()
    {
        if (Open() is not { } s) return;
        var sel = s.Selection;
        sel.SelectAt(CastleFlag);
        int closed = 0;
        sel.PanelClosed += () => closed++;
        sel.Mode = 3;
        // S 00617bc0 case 3: no street mode → consumed; no cancel, no reset, the panel stays
        Assert.True(sel.RightClick());
        Assert.Equal(3, sel.Mode);
        Assert.Equal(0, closed);
        Assert.NotEqual(SelectionKind.None, sel.Kind);
    }

    [Fact]
    public void ARightClickOutsideStreetPlacementResetsTheSelectionAndIsNotConsumed()
    {
        if (Open() is not { } s) return;
        var sel = s.Selection;
        sel.SelectAt(CastleFlag);
        int closed = 0;
        sel.PanelClosed += () => closed++;
        Assert.False(sel.RightClick());
        Assert.Equal(1, closed);
        Assert.Equal(SelectionKind.None, sel.Kind);
    }

    [Fact]
    public void ARightClickOnACompletablePlanKeepsTheModeAndClosesThePanel()
    {
        if (Open() is not { } s) return;
        var sel = s.Selection;
        var to = Target(s.World, 5);
        s.World.Execute(new CreateFlag(to.X, to.Y), 0);
        s.World.TakeEvents();
        sel.SelectAt(CastleFlag);
        sel.Press(1);
        Assert.Equal(StreetClick.Accepted, sel.ClickInStreetMode(to));
        Assert.True(sel.Street!.PlanCanComplete);
        int closed = 0;
        sel.PanelClosed += () => closed++;
        int sent = s.Sent.Count;
        // S 00617bc0 case 3, the plan can be completed: no cancel, the mode stays, the panel closes, not consumed
        Assert.False(sel.RightClick());
        Assert.Equal(3, sel.Mode);
        Assert.Equal(1, closed);
        Assert.Equal(sent, s.Sent.Count);
        Assert.False(sel.Street.Cancelled);
    }

    [Fact]
    public void StreetModeCancelSendsCancelOnlyAfterAWaypoint()
    {
        if (Open() is not { } s) return;
        var sel = s.Selection;
        sel.SelectAt(CastleFlag);
        sel.Press(1);
        // a right click with only the start: the mode ends, no command; consumed (S 00617bc0)
        Assert.True(sel.RightClick());
        Assert.Equal(1, sel.Mode);
        Assert.Empty(s.Sent);
        Assert.True(sel.Street!.Ended);
        // with a waypoint: 0x20007, and the planner's answer ends the mode
        sel.SelectAt(CastleFlag);
        sel.Press(1);
        var to = Target(s.World, 4);
        sel.ClickInStreetMode(to);
        s.Publish();
        Assert.True(sel.RightClick());
        Assert.IsType<CancelStreet>(s.Sent[^1]);
        Assert.Equal(0x20007u, s.World.Catalog.Commands.Of(s.Sent[^1]).Original);
        Assert.Equal(1, sel.Mode);
        s.Publish();
        Assert.True(sel.Street!.Ended);
        Assert.Empty(s.World.View<IStreetNetView>()!.StreetsOf(0));
    }

    [Fact]
    public void StreetModeRefusesUnreachableCellsAndCancelsOnTheStart()
    {
        if (Open() is not { } s) return;
        var sel = s.Selection;
        sel.SelectAt(CastleFlag);
        sel.Press(1);
        // the enemy's castle cell lies outside the own territory: no route
        Assert.Equal(StreetClick.Refused, sel.ClickInStreetMode(EnemyCastle));
        Assert.Empty(s.Sent);
        Assert.Single(sel.Street!.Waypoints);
        // the start: cancel
        Assert.Equal(StreetClick.Start, sel.ClickInStreetMode(CastleFlag));
        Assert.Equal(1, sel.Mode);
    }

    [Fact]
    public void PreviewShowsTheHoveredExtensionAndTheCutBack()
    {
        if (Open() is not { } s) return;
        var sel = s.Selection;
        sel.SelectAt(CastleFlag);
        sel.Press(1);
        var mode = sel.Street!;
        // before the first click: the hovered route alone, as the tail
        var near = Target(s.World, 3);
        Assert.True(mode.UpdatePreview(near));
        Assert.Empty(mode.Preview.Street);
        Assert.Equal(near, mode.Preview.Tail[0]);
        Assert.Equal(CastleFlag, mode.Preview.Tail[^1]);
        Assert.False(mode.Preview.TailRed);
        // the same cell again changes nothing
        Assert.False(mode.UpdatePreview(near));
        sel.ClickInStreetMode(near);
        s.Publish();
        var plan = mode.Plan.ToList();
        // a cell farther on: the plan as the street, the extension as the alpha tail from the hovered cell back to the plan's end
        var cells = new List<MapPos>();
        var far = HexGrid.Spiral(near, 4).First(c => c != near && !plan.Contains(c) && s.World.Map!.InMap(c)
            && Queries(s.World).PreviewStreet(0, StreetType.Land, plan, c, cells) && cells.Count > 2);
        Assert.True(mode.UpdatePreview(far));
        Assert.Equal(plan, mode.Preview.Street);
        Assert.False(mode.Preview.TailRed);
        Assert.Equal(far, mode.Preview.Tail[0]);
        Assert.Equal(plan[^1], mode.Preview.Tail[^1]);
        // a cell on the plan: a click there would cut it back; the cut part is the red tail
        var on = plan[plan.Count / 2];
        Assert.True(mode.UpdatePreview(on));
        Assert.True(mode.Preview.TailRed);
        Assert.Equal(plan.Take(plan.IndexOf(on) + 1), mode.Preview.Street);
        Assert.Equal(plan[^1], mode.Preview.Tail[0]);
        Assert.Equal(on, mode.Preview.Tail[^1]);
    }

    // ── info boxes and layouts ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void FlagBoxShowsItsHelpAndGoods()
    {
        if (Open() is not { } s) return;
        var target = SelectionRules.Pick(s.World, 0, CastleFlag);
        var content = BaseSelection.Read<FlagBoxPart>(s.World, SelectionKind.Flag, target, "!FLAG");
        Assert.Equal("!FLAG", content.Headline);
        Assert.Equal("!Infobox_Flag_Help", content.Help);
        var stacks = new List<FlagStackView>();
        Assert.True(s.World.View<IStreetNetView>()!.StacksOf(target.Id, stacks));
        Assert.Equal(stacks.Count(t => t.Good is not null && t.Count > 0), content.Goods.Count);
        Assert.Equal(stacks.Sum(t => t.Count), content.List.Count);
        Assert.Null(content.Building);
    }

    [Fact]
    public void FlagBoxShowsOneIconPerPackageWithoutCounts()
    {
        if (Open() is not { } s) return;
        var transport = s.World.System<TransportSystem>();
        var flag = s.World.System<StreetNetSystem>().FindFlagAt(0, CastleFlag)!;
        var goods = transport.Village.Depots.SelectMany(b => b.OutputStock.Entries).Select(e => e.Key).Distinct().Take(2).ToList();
        Assert.Equal(2, goods.Count);
        // three of one good, one of another: four buttons, one per package, amount 1, the package as the unit
        var put = new[] { goods[0], goods[1], goods[0], goods[0] }.Select(g => transport.PutPackageOnFlag(flag, g)).ToList();
        var target = SelectionRules.Pick(s.World, 0, CastleFlag);
        var list = BaseSelection.Read<FlagBoxPart>(s.World, SelectionKind.Flag, target, "!FLAG").List;
        Assert.Equal(4, list.Count);
        Assert.All(list, e => Assert.Equal(1, e.Amount));
        Assert.Equal(put.Select(p => p.Id).OrderBy(i => i.Value), list.Select(e => e.Unit!.Value).OrderBy(i => i.Value));
        // stack by stack, as the flag's six stacks hold them (GoodList::SetFromFlagGoods S 0064a9b0)
        var stacks = new List<FlagStackView>();
        Assert.True(s.World.View<IStreetNetView>()!.StacksOf(target.Id, stacks));
        Assert.Equal(stacks.SelectMany(t => Enumerable.Repeat(t.Good, t.Count)), list.Select(e => e.Good));
        // each stack's packages in push order, unsorted (sort flag +0x1ac clear, S 00649543)
        Assert.Equal(stacks.SelectMany(t => t.Packages), list.Select(e => e.Unit!.Value));
        Assert.Equal(3, list.Count(e => e.Good == goods[0]));
        // the box: contGoods, the caption and the list on it, 12 buttons, counts off (InfoBoxFlag::ctor S 00638850)
        var members = BaseSelection.Box(SelectionKind.Flag).Members;
        Assert.Equal(new[] { "contGoods", "textGoods", "listGoods" }, members.Select(m => m.Name));
        Assert.Equal(12, members.Single(m => m.Name == "listGoods").Items);
        Assert.All(members.Skip(1), m => Assert.Equal("contGoods", m.Parent));
    }

    // ── the action panel: its picture per button count, the smart cursor ─────────────────────────────────────────

    [Theory]
    [InlineData(1, 288)]
    [InlineData(2, 192)]
    [InlineData(3, 96)]
    [InlineData(4, 0)]
    [InlineData(0, 0)]
    public void PanelPictureIsTheStripWithAsManyCircles(int visible, float x) => Assert.Equal(x, ActionPanelRules.PictureX(visible));

    [Fact]
    public void EveryKindFillsItsButtonsWithoutGaps()
    {
        // SetSelectionKind S 00616f40 fills from button 1 on; the picture shows exactly the circles of the buttons in use
        BaseSelection.Ensure();
        foreach (var kind in OriginalInfoBoxes.All.Select(b => b.Name).Append(SelectionKind.None))
            foreach (bool inMap in new[] { true, false })
                foreach (bool enabled in new[] { true, false })
                    foreach (bool upgrading in new[] { true, false })
                    {
                        var a = SelectionRules.Actions(kind, inMap, enabled, upgrading);
                        int n = ActionPanelRules.Visible(a);
                        Assert.All(a.Take(n), x => Assert.NotNull(SelectionActions.Find(x)));
                        Assert.All(a.Skip(n), Assert.Null);
                    }
        Assert.Equal(2, ActionPanelRules.Visible(SelectionRules.Actions(SelectionKind.Flag, true)));
        Assert.Equal(1, ActionPanelRules.Visible(SelectionRules.Actions(SelectionKind.CreateBuilding, true)));
        Assert.Equal(0, ActionPanelRules.Visible(SelectionRules.Actions(SelectionKind.CreateBuilding, false)));
        Assert.Equal(0, ActionPanelRules.Visible(SelectionRules.Actions(SelectionKind.Ship, true)));
    }

    [Fact]
    public void SmartCursorGoesToTheBoxesFocusedButton()
    {
        var doc = Converted(UiLayout.IngameFile);
        if (doc is null) return;
        var l = SelectionLayout.Read(doc, Converted(UiLayout.TemplatesFile));
        var panel = l.Panel!;
        // the panel's picture strips of ui_ingame3 (mapping 0 496 96 131)
        Assert.Equal(new Rect2(288, 496, 96, 131), ActionPanelRules.Picture(panel.Picture, 1)!.Region);
        Assert.Equal(new Rect2(0, 496, 96, 131), ActionPanelRules.Picture(panel.Picture, 4)!.Region);
        // the shipped focusedActionButton per box: the flag's "build street", the street's and the cell boxes' "create flag"
        var expected = new Dictionary<string, int>
        {
            [SelectionKind.Flag] = 1, [SelectionKind.Street] = 1, [SelectionKind.CreateBuilding] = 0, [SelectionKind.CreateFlag] = 0,
        };
        BaseSelection.Ensure();
        Assert.Equal(-1, ActionPanelRules.FocusButton(l, SelectionKind.None));
        foreach (var kind in OriginalInfoBoxes.All.Select(b => b.Name))
        {
            int focus = ActionPanelRules.FocusButton(l, kind);
            Assert.Equal(expected.GetValueOrDefault(kind, -1), focus);
            if (focus >= 0) Assert.NotNull(SelectionRules.Actions(kind, true)[focus]);
        }
        Assert.Equal(GameActions.FlagBuildStreet, SelectionRules.Actions(SelectionKind.Flag, true)[ActionPanelRules.FocusButton(l, SelectionKind.Flag)]);
        Assert.Equal(GameActions.FlagCreate, SelectionRules.Actions(SelectionKind.CreateBuilding, true)[ActionPanelRules.FocusButton(l, SelectionKind.CreateBuilding)]);
        // the centre of the button (btAction2 at 4 68, 44 × 45), only with the option on and a button named
        Assert.Equal(new Vector2(26, 90.5f), ActionPanelRules.WarpTarget(panel, 1, smartCursor: true));
        Assert.Equal(new Vector2(26, 43.5f), ActionPanelRules.WarpTarget(panel, 0, smartCursor: true));
        Assert.Null(ActionPanelRules.WarpTarget(panel, 1, smartCursor: false));
        Assert.Null(ActionPanelRules.WarpTarget(panel, -1, smartCursor: true));
        Assert.Null(ActionPanelRules.WarpTarget(panel, 4, smartCursor: true));
    }

    [Fact]
    public void SmartCursorIsACoreGameUserSettingOnByDefault()
    {
        var settings = new Sadk.Engine.Mods.ModSettings();
        Core.Game.Rendering.CoreGameSettings.DeclareAll(settings);
        var d = settings.Find(Core.Game.Rendering.CoreGameSettings.SmartCursorName)!;
        Assert.Equal(Sadk.Engine.Mods.SettingScope.User, d.Scope);
        Assert.Equal(true, d.Default);
        Assert.True(Core.Game.Rendering.CoreGameSettings.SmartCursor);
    }

    [Fact]
    public void SelectionRingIsTheOriginalsMarker()
    {
        // a building: the centre of its box and the larger of its x and z sizes (S 006b0bc0); an enemy's style 2
        var (centre, size) = SelectionRingRules.OfBox(new Aabb(new Vector3(10, 0, 20), new Vector3(6, 9, 8)));
        Assert.Equal(new Vector3(13, 4.5f, 24), centre);
        Assert.Equal(8, size);
        Assert.Equal(1, SelectionRingRules.Style(enemy: false));
        Assert.Equal(2, SelectionRingRules.Style(enemy: true));
        Assert.Equal(4, SelectionRingRules.CellSize);
        Assert.Equal(2 * Math.PI / 250, SelectionRingRules.TurnPerSecond, 8);
        // the turn follows the simulation's accumulated seconds: 125 s is half a turn
        Assert.Equal(MathF.PI, SelectionRingRules.Angle(125.0), 4);
        // the projector's frame (S 004efb60, S 004efe20): unturned, u grows along +x and v toward −z
        Assert.Equal(new Vector2(0.5f, 0f), SelectionRingRules.Uv(0, 2, 0, 4));
        Assert.Equal(new Vector2(1f, 0.5f), SelectionRingRules.Uv(2, 0, 0, 4));
        // a quarter turn: U = (0, 0, −1), V = (1, 0, 0)
        var q = SelectionRingRules.Uv(0, 2, MathF.PI / 2, 4);
        Assert.Equal(0f, q.X, 5);
        Assert.Equal(0.5f, q.Y, 5);
        var r = SelectionRingRules.Uv(2, 0, MathF.PI / 2, 4);
        Assert.Equal(0.5f, r.X, 5);
        Assert.Equal(0f, r.Y, 5);
        // the styles index decals.xml: 1 the green ring, 2 the enemy's
        var decals = Converted(SelectionRing.DecalsFile);
        if (decals is null) return;
        var names = decals.Root!.Elements("Texture").Select(t => (string)t.Attribute("name")!).ToList();
        Assert.EndsWith("buildingselect.dds", names[1]);
        Assert.EndsWith("catapultTarget.dds", names[2]);
    }

    /// <summary>
    /// A ship's marker is the flat square at the sea level only where the drawn ground under its whole square lies below the
    /// sea, on both surfaces (the faithful flat one and the smooth cubic one): every cell centre of MP_6P_ship_ahoi tested, the
    /// ground sampled densely under each square <c>OverSea</c> accepts; the open sea accepts most of the water cells.
    /// </summary>
    [InstallationFact]
    public void AShipMarkerIsFlatOnlyOverTheOpenSea()
    {
        var data = Path.Combine(InstallationFactAttribute.Root, "data");
        var settings = Sadk.Formats.Settings.GameSettings.Load(data);
        var map = Sadk.Formats.Map.S2mReader.Load(Path.Combine(data, "game", "maps", "Freegamemaps", "MP_6P_ship_ahoi.s2m"), _ => false);
        var g = new Core.Game.Rendering.MapGeometry(map, settings.MapScaling!.Value);
        var surface = g.Surface;
        float size = SelectionRingRules.ShipSize, h = size * MathF.Sqrt(2f) / 2;
        int flat = 0, seaBelow = 0;
        var modes = new[] { Core.Game.Rendering.Terrain.SurfaceMode.Flat, Core.Game.Rendering.Terrain.SurfaceMode.Smooth };
        bool Below(Vector3 c) // the ground sampled densely under the square
        {
            for (float dz = -h; dz <= h; dz += h / 12)
                for (float dx = -h; dx <= h; dx += h / 12)
                    foreach (var mode in modes)
                        if (surface.HeightAt(c.X + dx, c.Z + dz, mode) >= g.WaterY) return false;
            return true;
        }
        for (int y = 0; y < map.Height; y += 2)
            for (int x = 0; x < map.Width; x += 2)
            {
                var c = g.CellCenter(new MapPos(x, y));
                bool overSea = SelectionRingRules.OverSea(surface, g.WaterY, c, size), below = Below(c);
                if (below) seaBelow++;
                if (!overSea) continue;
                flat++;
                Assert.True(below, $"cell ({x}, {y}): flat, but ground above the sea under the square");
            }
        // the bound is conservative: most squares wholly over the sea are found
        Assert.True(flat >= seaBelow * 3 / 4, $"{flat} flat markers of {seaBelow} squares wholly over the sea");
    }

    // ── the selection picture's camera ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void PreviewCameraFramesTheBoxAlongTheGameCamerasView()
    {
        // MapCamera::ctor S 00680ef0: the look-at point the box's centre, the eye back along the view by
        // max(size) × 1.725 / tan(fov) with the horizontal 50°
        var box = new Aabb(new Vector3(10, 0, 20), new Vector3(4, 6, 2));
        var forward = new Vector3(0, -1, -1);
        var (eye, target) = Core.Game.Rendering.Hud.SelectionPreviewCamera.Fit(new Vector3(0, 50, 50), forward, 50, box);
        Assert.Equal(new Vector3(12, 3, 21), target);
        float distance = (float)(6 * 1.725 / Math.Tan(50 * Math.PI / 180));
        Assert.Equal(distance, (eye - target).Length(), 3);
        Assert.True((target - eye).Normalized().IsEqualApprox(forward.Normalized()));
        Assert.Equal(256, Core.Game.Rendering.Hud.SelectionPreviewCamera.TextureSize);
    }

    [Theory]
    [InlineData(1f, 1f, 0f)]
    [InlineData(0f, 0f, 1f)]
    [InlineData(0.5f, 1f, 0.25f)]
    [InlineData(0f, 0.5f, 0.75f)]
    public void ConstructionProgressIsTheMeanOfTheDoneFractions(float a, float b, float progress) =>
        Assert.Equal(progress, InfoBoxContent.ProgressOf(a, b));

    [Theory]
    [InlineData(GameActions.FlagDestroy, 960, 336)]
    [InlineData(GameActions.FlagBuildStreet, 672, 384)]
    [InlineData(GameActions.StreetDestroy, 720, 384)]
    [InlineData(GameActions.FlagCreate, 912, 336)]
    [InlineData(GameActions.BuildingDestroy, 960, 384)]
    [InlineData(GameActions.ConstructionPause, 624, 288)]
    [InlineData(GameActions.ConstructionResume, 576, 288)]
    public void ActionIconsComeFromTheOriginalsTable(string action, int x, int y) =>
        Assert.Equal(new Rect2(x, y, 44, 45), GameActions.Original.Single(a => a.Name == action).IconRect(new Vector2(576, 288), new Vector2(48, 48), new Vector2(44, 45)));

    [Fact]
    public void RedAndConfirmationSetsAreTheOriginals()
    {
        var red = GameActions.Original.Where(a => a.Red).Select(a => a.Original!.Value);
        var confirm = GameActions.Original.Where(a => a.Confirm).Select(a => a.Original!.Value);
        Assert.Equal(new[] { 2, 4, 8, 12, 21, 23, 28, 30 }, red);
        Assert.Equal(new[] { 4, 8, 12, 21, 23, 28 }, confirm);
        // the original's actions 1..30 in g_ActionNames order, each with its g_IngameCommandNames tooltip
        Assert.Equal(Enumerable.Range(1, 30), GameActions.Original.Select(a => a.Original!.Value));
        Assert.Equal(30, GameActions.Original.Select(a => a.Name).Distinct().Count());
        Assert.Equal("!REMOVE FLAG", GameActions.Original.Single(a => a.Name == GameActions.FlagDestroy).Tooltip);
        Assert.Equal("Action_Flag_Create", GameActions.Original.Single(a => a.Original == 29).Name);
    }

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void BoxesAndPanelAreReadFromTheOriginalsFiles()
    {
        var doc = Converted(UiLayout.IngameFile);
        if (doc is null) return;
        var l = SelectionLayout.Read(doc, Converted(UiLayout.TemplatesFile));
        Assert.Empty(l.Problems);
        var flag = l.Box("infoboxFlag")!;
        Assert.Equal(new Vector2(340, 184), flag.Size);
        Assert.Equal("!FLAG", flag.Headline);
        Assert.Equal(1, flag.FocusedActionButton);
        Assert.Equal("!GOODS", flag.Text("textGoods"));
        Assert.Equal(new UiPicture("game/gfx/ui_ingame.dds", new Rect2(8, 505, 512, 198), 16), flag.Frame);
        var construction = l.Box("infoboxConstruction")!;
        Assert.Equal(new Vector2(518, 198), construction.Size);
        Assert.Equal("!WORKINGPLACE", construction.Headline);
        Assert.Equal(new UiPicture("game/gfx/ui_ingame.dds", new Rect2(52, 904, 121, 8)), construction.Shape("progress", "bar"));
        Assert.Equal(0, l.Box("infoboxCreateFlag")!.FocusedActionButton);
        Assert.Equal(1, l.Box("infoboxStreet")!.FocusedActionButton);
        Assert.Equal(new Vector2(186, 204), l.Box("infoboxBuildingDefault")!.Size);
        var p = l.Panel!;
        Assert.Equal(new Vector2(96, 131), p.Size);
        Assert.Equal(new[] { new Vector2(4, 21), new Vector2(4, 68), new Vector2(46, 0), new Vector2(46, 89) }, p.ButtonPos);
        Assert.Equal(new Vector2(44, 45), p.ButtonSize);
        Assert.Equal("game/gfx/ui_ingame.dds", p.IconTexture);
        Assert.Equal(new Vector2(576, 288), p.IconStart);
        Assert.Equal(new Vector2(48, 48), p.IconSpacing);
        Assert.Equal("!FlagDestroyFailure_isCastlesFlag", new SelectionAction(GameActions.FlagDestroy).FailureText(p.FailureTexts, 2));
        Assert.Equal("!FlagCreateFailure_InvalidPosition", new SelectionAction(GameActions.FlagCreate).FailureText(p.FailureTexts, 0));
        Assert.NotNull(p.HighlightGreen);
        Assert.NotNull(p.HighlightRed);
        // an unavailable button's marked picture: roundingamebutton's mapping_marked on its shape's texture (S 00623470)
        Assert.Equal(new UiPicture("game/gfx/ui_ingame.dds", new Rect2(530, 284, 44, 45)), p.Marked);
        // every box element a kind names is in the layout
        foreach (var box in OriginalInfoBoxes.All)
            if (box.Element is { } element) Assert.True(l.Box(element) is not null, element);
    }
}
