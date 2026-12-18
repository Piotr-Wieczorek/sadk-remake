using System.Xml.Linq;
using Core.Game;
using Core.Game.Map;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Hud.Sacrifices;
using Core.Game.Rendering.Panels;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The HUD's sacrifice bar (sadk-resurrected docs/sim/ingame-ui.md §3.8.9; <c>nMenu::SacrificePanel</c>, read in the binary): which
/// buildings and sacrifices fill its two rows and in what order, what each state shows, where the buttons stand and how large the
/// panel becomes (<see cref="SacrificeBarModel"/>), the places of the shipped layout, and the sacrifice effect's rule. The layout and
/// world cases need the converted installation.
/// </summary>
public sealed class SacrificeBarTests
{
    static readonly SacrificeBarLayout Shipped = new(5, 5, 40, 40, 10, 21, 5, 90, 50);

    static RegistryEntry Def(string name, int id, int duration = 3000)
    {
        var r = new Sadk.Engine.Registry.Registry();
        r.DefineKind<SacrificeDef>(BaseKinds.Sacrifice, "test");
        return r.Define(BaseKinds.Sacrifice, name, new SacrificeDef { Name = name, Duration = duration }, "test", id);
    }

    static EntityId B(long id) => new(id);

    /// <summary>
    /// A view with set answers; buildings not in <see cref="States"/> are no sacrifice buildings.
    /// </summary>
    sealed class FakeView : ISacrificesView
    {
        public int ModifiersVersion => 0;
        public List<RunningSacrificeInfo> Running { get; } = new();
        public List<RunningSacrificeInfo> Incoming { get; } = new();
        public List<(RegistryEntry, float)> Cooldowns { get; } = new();
        public (RegistryEntry, EntityId, float)? Research { get; set; }
        public Dictionary<EntityId, (int State, RegistryEntry? Def, float Delivered)> States { get; } = new();
        public Dictionary<EntityId, int> StartCodes { get; } = new();
        public Dictionary<EntityId, RunningSacrificeInfo> Active { get; } = new();
        public List<EntityId> Buildings { get; } = new();
        public bool IsPaused { get; set; }

        // refilled, so that the allocation test measures the bar alone
        readonly List<RunningSacrificeInfo> ofPlayer = new();
        public IReadOnlyList<RunningSacrificeInfo> RunningOf(int player)
        {
            ofPlayer.Clear();
            foreach (var r in Running)
                if (r.Owner == player) ofPlayer.Add(r);
            return ofPlayer;
        }
        public IReadOnlyList<RunningSacrificeInfo> IncomingOf(int player) => Incoming;
        public IReadOnlyList<(RegistryEntry Definition, float Progress)> CooldownsOf(int player) => Cooldowns;
        public (RegistryEntry Definition, EntityId Building, float Progress)? ResearchOf(int player) => Research;
        public IReadOnlyList<RegistryEntry> Offers(int player) => Array.Empty<RegistryEntry>();
        public bool IsResearched(int player, RegistryEntry definition) => false;
        public (int State, RegistryEntry? Definition, float Delivered)? BuildingState(EntityId building) =>
            States.TryGetValue(building, out var s) ? s : null;
        public int CheckCanOrder(EntityId building, RegistryEntry definition) => 0;
        public int CheckCanStart(EntityId building) => StartCodes.GetValueOrDefault(building, 1);
        public int AbortOrCancelBlockReason(EntityId building) => 0;
        public int ResearchState(EntityId building, RegistryEntry definition) => 0;
        public float Effective(int player, int type) => 1f;
        public int Flag(int player, int type) => 0;
        public bool Paused => IsPaused;
        public IReadOnlyList<EntityId> SacrificeBuildings => Buildings;
        public RunningSacrificeInfo? ActiveAt(EntityId building) => Active.GetValueOrDefault(building);
    }

    // buildings 1..9 belong to player 0, 10.. to player 1
    static int? Owner(EntityId id) => id.Value is >= 1 and < 10 ? 0 : id.Value >= 10 ? 1 : null;

    static RunningSacrificeInfo Running(long id, long building, RegistryEntry def, int remaining, int owner = 0, int target = 0) =>
        new(B(id), B(building), owner, target, def, 0, 0f, remaining);

    static SacrificeBarFrame Frame(FakeView v, float width = 50, float height = 61) =>
        SacrificeBarModel.Update(v, Owner, 0, Shipped, width, height);

    // ── the time ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(9, "0:00")]
    [InlineData(10, "0:01")]
    [InlineData(3000, "5:00")]
    [InlineData(36000, "60:00")]
    [InlineData(36599, "60:59")]
    [InlineData(36600, "-")]
    [InlineData(-1, "-")]
    public void TheTimeIsWrittenAsTheOriginalWritesIt(int ticks, string text) =>
        Assert.Equal(text, SacrificeBarModel.Time(ticks));

    // ── the rows ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheRowTakesRunningSourcesThenOrderedSitesThenTheResearch()
    {
        var fire = Def("Fire", 1);
        var rain = Def("Rain", 2);
        var luck = Def("Luck", 3);
        var v = new FakeView();
        v.Running.Add(Running(100, 3, fire, 1234));
        v.States[B(3)] = (1, fire, 0f);
        v.Active[B(3)] = v.Running[0];
        // the village's order: 2 ordered (goods on the way), 4 idle (not shown), 5 ready, 11 another player's
        v.Buildings.AddRange(new[] { B(2), B(4), B(5), B(11) });
        v.States[B(2)] = (3, rain, 0.25f);
        v.StartCodes[B(2)] = 3;
        v.States[B(4)] = (2, null, 0f);
        v.States[B(5)] = (3, luck, 1f);
        v.StartCodes[B(5)] = 0;
        v.States[B(11)] = (3, luck, 1f);
        v.StartCodes[B(11)] = 0;
        v.States[B(6)] = (2, null, 0f);
        v.Research = (rain, B(6), 0.5f);
        Assert.Equal(new[] { B(3), B(2), B(5), B(6) }, SacrificeBarModel.SacrificeRow(v, Owner, 0));
        var f = Frame(v);
        var shown = f.Sacrifices.Where(s => s is not null).Select(s => s!.Value).ToList();
        Assert.Equal(new SacrificeSlotState?[] { SacrificeSlotState.Running, SacrificeSlotState.Ordered, SacrificeSlotState.Ready,
            SacrificeSlotState.Researching }, shown.Select(s => s.State));
        // left to right from the first buff's place, 50 apart
        Assert.Equal(new[] { 5f, 55f, 105f, 155f }, shown.Select(s => s.X));
        Assert.All(shown, s => Assert.Equal(5f, s.Y));
        // the running one: its definition's icon, the time and !running, nothing else
        Assert.Equal((fire, "2:03", "!running"), (shown[0].Icon, shown[0].Text, shown[0].Tip));
        Assert.Equal(SacrificeGauge.Hidden, shown[0].Bar);
        // the ordered one: the delivered share on the bar, no fans while its definition does not regenerate
        Assert.Equal((rain, "", "!ordered"), (shown[1].Icon, shown[1].Text, shown[1].Tip));
        Assert.Equal(SacrificeGauge.Showing(0.25f), shown[1].Bar);
        Assert.Equal(SacrificeGauge.Hidden, shown[1].RegenFan);
        Assert.Equal((luck, "!ready"), (shown[2].Icon, shown[2].Tip));
        // the research: the research fan with its progress
        Assert.Equal((rain, "!researching"), (shown[3].Icon, shown[3].Tip));
        Assert.Equal(SacrificeGauge.Showing(0.5f), shown[3].ResearchFan);
        // 4 buttons: 40 + 50 × 3 + 10 wide, 40 + 21 high; no incoming row
        Assert.Equal((200f, 61f, true), (f.Width, f.Height, f.Visible));
        Assert.All(f.Incoming, Assert.Null);
    }

    [Fact]
    public void AnOrderedSiteShowsItsStartCode()
    {
        var rain = Def("Rain", 2);
        var v = new FakeView();
        v.Buildings.Add(B(2));
        v.States[B(2)] = (3, rain, 0.5f);
        v.Cooldowns.Add((rain, 0.75f));
        SacrificeSlot Look(int code)
        {
            v.StartCodes[B(2)] = code;
            return SacrificeBarModel.Look(v, Owner, 0, B(2))!.Value;
        }
        // 3: still gathering, regenerating at the same time: bar and the cool-down's fan
        var ordered = Look(3);
        Assert.Equal((SacrificeGauge.Showing(0.5f), SacrificeGauge.Showing(0.75f)), (ordered.Bar!.Value, ordered.RegenFan!.Value));
        // 6: blocked, the cool-down's fan, no bar
        var blocked = Look(6);
        Assert.Equal(("!blocked", SacrificeGauge.Hidden, SacrificeGauge.Showing(0.75f)), (blocked.Tip, blocked.Bar!.Value, blocked.RegenFan!.Value));
        Assert.Equal("!samestillrunning", Look(5).Tip);
        Assert.Equal("!noEnemy", Look(7).Tip);
        // any other code: the icon and an empty text; the tooltip, bar and fans stay as they were
        foreach (int code in new[] { 1, 2, 4, 8 })
        {
            var other = Look(code);
            Assert.Equal((SacrificeSlotState.OrderedOther, rain, ""), (other.State!.Value, other.Icon, other.Text));
            Assert.Null(other.Tip);
            Assert.Null(other.Bar);
            Assert.Null(other.RegenFan);
            Assert.Null(other.ResearchFan);
        }
    }

    [Fact]
    public void ARunningSiteWhileThePauseShowsPausedAndKeepsItsText()
    {
        var fire = Def("Fire", 1);
        var v = new FakeView { IsPaused = true };
        v.Running.Add(Running(100, 3, fire, 50));
        v.States[B(3)] = (1, fire, 0f);
        v.Active[B(3)] = v.Running[0];
        var slot = SacrificeBarModel.Look(v, Owner, 0, B(3))!.Value;
        Assert.Equal((SacrificeSlotState.Paused, "!paused"), (slot.State!.Value, slot.Tip));
        Assert.Null(slot.Text);
        // its running sacrifice gone: hidden
        v.Active.Clear();
        Assert.Null(SacrificeBarModel.Look(v, Owner, 0, B(3)));
    }

    [Fact]
    public void HiddenSlotsTakeNoPlaceAndTheRowsAreCappedAt15()
    {
        var fire = Def("Fire", 1);
        var v = new FakeView();
        // 20 running sacrifices of player 0 at buildings 1..9 and a gone one: 15 slots, the gone one hidden without a place
        for (int i = 0; i < 20; i++)
        {
            long building = i == 1 ? 0 : 1 + i % 9;
            v.Running.Add(Running(100 + i, building, fire, 600));
        }
        for (long b = 1; b <= 9; b++)
        {
            v.States[B(b)] = (1, fire, 0f);
            v.Active[B(b)] = v.Running[0];
        }
        var f = Frame(v);
        Assert.Equal(15, f.Sacrifices.Count);
        Assert.Null(f.Sacrifices[1]);
        Assert.Equal(14, f.Sacrifices.Count(s => s is not null));
        Assert.Equal(55f, f.Sacrifices[2]!.Value.X);
        Assert.Equal(40 + 50 * 13 + 10, f.Width);
    }

    /// <summary>
    /// The bar asks in every frame: refilling a frame it keeps, with running, ordered and incoming sacrifices, makes no garbage.
    /// </summary>
    [Fact]
    public void RefillingAFrameAllocatesNothing()
    {
        var fire = Def("Fire", 1);
        var curse = Def("Curse", 7, duration: 1000);
        var v = new FakeView();
        for (long b = 1; b <= 3; b++)
        {
            var r = Running(100 + b, b, fire, 600 + (int)b);
            v.Running.Add(r);
            v.States[B(b)] = (1, fire, 0f);
            v.Active[B(b)] = r;
        }
        v.Buildings.Add(B(4));
        v.States[B(4)] = (3, fire, 0.5f);
        v.StartCodes[B(4)] = 3;
        v.Cooldowns.Add((fire, 0.25f));
        v.Incoming.Add(Running(200, 10, curse, 400, owner: 1));
        Func<EntityId, int?> owner = Owner;
        var frame = new SacrificeBarFrame();
        for (int i = 0; i < 5; i++) SacrificeBarModel.Update(v, owner, 0, Shipped, 50, 61, frame);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) SacrificeBarModel.Update(v, owner, 0, Shipped, 50, 61, frame);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(4, frame.Sacrifices.Count(s => s is not null));
        Assert.Equal(SacrificeSlotState.Ordered, frame.Sacrifices[3]!.Value.State);
        Assert.Single(frame.Incoming, s => s is not null);
    }

    [Fact]
    public void TheIncomingRowStandsRightToLeftAndTheEmptyBarHides()
    {
        var curse = Def("Curse", 7, duration: 1000);
        var v = new FakeView();
        Assert.False(Frame(v).Visible);
        // two aimed at player 0, one expired
        v.Incoming.Add(Running(200, 10, curse, 400, owner: 1));
        v.Incoming.Add(Running(201, 10, curse, 0, owner: 1));
        v.Incoming.Add(Running(202, 11, curse, 999, owner: 1));
        // the bar was 150 wide: the row starts at 150 − 5 − 40 and goes left
        var f = Frame(v, width: 150);
        var shown = f.Incoming.Where(s => s is not null).Select(s => s!.Value).ToList();
        Assert.Null(f.Incoming[1]);
        Assert.Equal(new[] { 105f, 55f }, shown.Select(s => s.X));
        Assert.All(shown, s => Assert.Equal(90f, s.Y));
        Assert.Equal(("0:40", "Curse", curse), (shown[0].Text, shown[0].Tip, shown[0].TooltipSacrifice));
        // max(10 + 40 + 50, 150) wide, 2 × 40 + 2 × 21 + 21 / 1.5 high
        Assert.Equal((150f, 136f, true), (f.Width, f.Height, f.Visible));
        // with an empty sacrifice row the width it had last stays when it is wider than the row needs
        Assert.Equal(100f, Frame(v, width: 50).Width);
    }

    [Fact]
    public void ALongerIncomingRowThanTheSacrificeRowHangsLeftOfThePanel()
    {
        var fire = Def("Fire", 1);
        var curse = Def("Curse", 7);
        var v = new FakeView();
        v.Running.Add(Running(100, 3, fire, 600));
        v.States[B(3)] = (1, fire, 0f);
        v.Active[B(3)] = v.Running[0];
        for (int i = 0; i < 3; i++) v.Incoming.Add(Running(200 + i, 10, curse, 600, owner: 1));
        // the sacrifice row sets the width to 50 first; the incoming row starts at 5 and goes left; then the panel widens to 150
        var f = Frame(v, width: 400);
        Assert.Equal(new[] { 5f, -45f, -95f }, f.Incoming.Where(s => s is not null).Select(s => s!.Value.X));
        Assert.Equal((150f, 136f), (f.Width, f.Height));
    }

    // ── the effect ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheEffectPlaysForTheLocalPlayersOwnAndIncomingStarts()
    {
        SacrificeState Started(int owner, int target) => new(B(3), SacrificeStateKind.Started) { Owner = owner, Target = target };
        Assert.True(SacrificeStartedEffect.Concerns(Started(0, 1), 0));
        Assert.True(SacrificeStartedEffect.Concerns(Started(1, 0), 0));
        Assert.False(SacrificeStartedEffect.Concerns(Started(1, 2), 0));
        Assert.False(SacrificeStartedEffect.Concerns(new SacrificeState(B(3), SacrificeStateKind.Ordered) { Owner = 0 }, 0));
        Assert.Equal(1.1, SacrificeStartedEffect.FadeSeconds);
    }

    // ── the layout ───────────────────────────────────────────────────────────────────────────────────────────────

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void TheShippedLayoutGivesTheBarsPlaces()
    {
        var doc = Converted(UiLayout.IngameFile);
        if (doc is null) return;
        var t = new UiTemplates(Converted(UiLayout.TemplatesFile));
        var root = t.Element(doc.Root!);
        var panel = root.Child("sacrificePanel");
        Assert.Equal(Shipped, SacrificeBarLayout.From(panel));
        // top right, 50 × 61, offset −30 52; its nine-slice; the buttons' members
        var screen = new Vector2(1024, 768);
        Assert.Equal(new Rect2(1024 - 50 - 30, 52, 50, 61), panel.Rect(screen, screen));
        Assert.Equal(("ui_ingame", "480 872 40 40", "16"), (panel.Child("shape").Attr("texture"), panel.Child("shape").Attr("mapping"),
            panel.Child("shape").Attr("border")));
        var buff = panel.Child("buff");
        Assert.Equal(new Rect2(-3, -12, 46, 11), buff.Child("progress").Rect(new Vector2(40, 40), screen));
        Assert.Equal("52 904 121 8", buff.Child("progress").Child("bar").Child("shape").Attr("mapping"));
        Assert.Equal(new Vector2(40, 7), buff.Child("progress").Child("bar").DeploymentPair("size"));
        Assert.Equal("4 268 41 41", buff.Child("alphafanResearch").Attr("timedtexturemapping"));
        Assert.Null(buff.Child("alphafanRegen").Attr("timedtexture"));
        Assert.Equal(("Mini_Silk", new Vector2(0, 27)), (buff.Text()!.Font, buff.Text()!.Offset));
        // questionmarkalpha stands on the research fan, where SacrificePanelButton::LoadFromXml S 00645a20 does not read it
        Assert.Null(buff.Attr("questionmarkalpha"));
        Assert.False(panel.Child("antibuff").Child("alphafanResearch").Exists);
        var effect = root.Child("sacrificestartedeffect");
        Assert.False(effect.Bool("visible", true));
        Assert.Equal(("opferung_frame", "0 0 1024 1024"), (effect.Child("shape").Attr("texture"), effect.Child("shape").Attr("mapping")));
        Assert.Equal(new Rect2(0, 0, 1024, 768), effect.Rect(screen, screen));
    }

    // ── the world ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AnOrderedThenStartedSacrificeOfTheWorldGoesThroughTheBar()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var view = world.View<ISacrificesView>()!;
        var site = PlaceSite(world);
        Assert.Contains(site.Id, view.SacrificeBuildings);
        int? OwnerOf(EntityId id) => world.TryGet<IBuildingView>(id, out var b) ? b.Owner : null;
        SacrificeBarFrame Bar() => SacrificeBarModel.Update(view, OwnerOf, 0, Shipped, 50, 61);
        Assert.False(Bar().Visible);
        // an order of a sacrifice on the owner: the site shows as ordered with nothing delivered
        var def = view.Offers(0).First(d => ((SacrificeDef)d.Definition).Target == SacrificeTarget.Owner
            && view.CheckCanOrder(site.Id, d) == 0);
        Assert.True(world.Execute(new OrderSacrifice(site.Id.Value, def.OriginalId!.Value), 0).Accepted);
        var ordered = Assert.Single(Bar().Sacrifices, s => s is not null)!.Value;
        Assert.Equal((site.Id, SacrificeSlotState.Ordered, def), (ordered.Building, ordered.State!.Value, ordered.Icon));
        Assert.Equal(SacrificeGauge.Showing(0f), ordered.Bar);
        // the goods there: ready; started: running with the whole duration, and the start concerns player 0
        site.Requests.ClearAll();
        var sd = (SacrificeDef)def.Definition;
        foreach (var cost in sd.Costs) site.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        Assert.Equal(SacrificeSlotState.Ready, Bar().Sacrifices[0]!.Value.State);
        world.TakeEvents();
        Assert.True(world.Execute(new StartOrderedSacrifice(site.Id.Value, 0), 0).Accepted);
        var running = Bar().Sacrifices[0]!.Value;
        Assert.Equal((SacrificeSlotState.Running, SacrificeBarModel.Time(sd.Duration)), (running.State!.Value, running.Text));
        Assert.Contains(world.TakeEvents(), e => e is SacrificeState s && SacrificeStartedEffect.Concerns(s, 0));
        Assert.Equal(running.Building, site.Id);
        Assert.NotNull(view.ActiveAt(site.Id));
    }

    // an olympic flame of player 0 placed as SacrificeBoxTests places it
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
}
