using System.Xml.Linq;
using Core.Game;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Core.Game.Rendering.Selection;
using Core.Game.Military;
using Core.Game.Statistics;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The in-match information panels without a scene tree (sadk-resurrected docs/sim/ingame-ui.md §3.1, §3.6, §3.8.2;
/// hud-panels.md §3.3): the layout reader's templates and deployments against the original's files, the boxes' contents from
/// the world's views, the good buttons' count texts, the settings panel's priority copy and the commands each control sends.
/// The world cases need the converted installation (MP_2P_steinfjord: the local castle at (46, 56)).
/// </summary>
public sealed class PanelTests
{
    static readonly MapPos Castle = new(46, 56);

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    // ── the layout reader ─────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, "right", null, 0, 0, -60, 0, 458, 20, 0)]          // the production box's percent: right-aligned, pos y kept
    [InlineData(null, "center", "center", 40, 40, 0, 0, 239, 79, 40)]     // a worker centred in a 518 × 198 box
    [InlineData(null, "none", "bottom", 0, 0, 0, -3, 7, 195, 0)]          // none keeps pos.x; bottom takes parent − own + offset
    [InlineData("bottom", "center", null, 0, 10, 0, -3, 0, 185, 518)]     // a dock wins over the alignment and takes the width
    public void DeploymentDocksAlignsOrKeepsThePosition(string? anchor, string? alignX, string? alignY, float w, float h, float ox, float oy,
        float x, float y, float width)
    {
        var r = UiElement.Resolve(new Vector2(7, 20), new Vector2(ox, oy), new Vector2(w, h), anchor, alignX, alignY, new Vector2(518, 198));
        Assert.Equal(new Vector2(x, y), r.Position);
        Assert.Equal(width, r.Size.X);
    }

    [Fact]
    public void TemplatesComeFromTemplatesXmlThenTheAncestorScope()
    {
        var templates = XDocument.Parse("<templates><button mapping=\"1 2 3 4\"><deployment size=\"122 20\"/></button></templates>");
        var layout = XDocument.Parse("<root><t_slot template=\"button\"><deployment pos=\"261 5\"/></t_slot>"
            + "<slots><slot0 controltype=\"picturebutton\" template=\"t_slot\"><deployment pos=\"5 29\"/></slot0></slots></root>");
        var t = new UiTemplates(templates);
        var slot = t.Element(layout.Root!.Element("slots")!.Element("slot0")!);
        Assert.Equal(new[] { "button", "t_slot", "slot0" }, slot.Layers.Select(l => l.Name.LocalName));
        Assert.Equal("1 2 3 4", slot.Attr("mapping"));
        Assert.Equal(new Rect2(5, 29, 122, 20), slot.Rect(new Vector2(306, 482), new Vector2(1024, 768)));
        var root = t.Element(layout.Root!);
        Assert.Equal(new[] { "slots" }, root.Child("slots").Layers.Select(l => l.Name.LocalName));
        Assert.Empty(root.Created());
        Assert.Equal(new[] { "slot0" }, root.Child("slots").Created().Select(c => c.Name));
    }

    [Fact]
    public void BoxMembersAreReadFromTheOriginalsLayout()
    {
        var doc = Converted(UiLayout.IngameFile);
        if (doc is null) return;
        var t = new UiTemplates(Converted(UiLayout.TemplatesFile));
        var screen = new Vector2(1024, 768);
        var selection = doc.Root!.Element("selection")!;
        var production = t.Element(selection.Element("infoboxProduction")!);
        var box = new Vector2(518, 198);
        // percent: alignx right, pos 0 20, offset −60; the bar under it: progressbarBlue 129 × 15, right-aligned −42, y −7
        var percent = production.Child("percent").Rect(box, screen);
        Assert.Equal(new Rect2(458, 20, 0, 0), percent);
        var bar = production.Child("productivity");
        Assert.Equal(new Rect2(-171, -7, 129, 15), bar.Rect(percent.Size, screen));
        Assert.Equal("52 920 121 8", bar.Child("bar").Child("shape").Attr("mapping"));     // progressbarBlue's blue bar
        // the box without inputs (S 00635312): 518 − 286 + 15
        Assert.Equal(247, InfoBoxView.NoEntryWidth(production, 518));
        Assert.Equal(new Vector2(0, 176), production.Pair("noEntryPercentPos"));
        var entry = production.Child("entryGoods");
        Assert.Equal(6, entry.Int("itemsPerLine", 0));
        Assert.Equal(42, entry.Int("itemsSpreadX", 0));
        Assert.Contains(entry.Child("items").Layers, l => l.Name.LocalName == "goodIngameButton");
        var construction = t.Element(selection.Element("infoboxConstruction")!);
        Assert.Equal(new Rect2(296, 12, 129, 15), construction.Child("progress").Rect(box, screen));
        Assert.Equal("!MATERIAL", construction.Child("textMaterial").Text()!.Content);
        Assert.Equal("Subline_Garamond", construction.Child("textMaterial").Text()!.Font);
        var depot = t.Element(selection.Element("infoboxDepot")!);
        Assert.True(depot.Child("goods").Bool("collapse", false));
        Assert.Equal(11, depot.Child("goods").Int("itemsPerLine", 0));
        Assert.Equal(2, depot.Child("tab").Int("count", 0));
        Assert.Equal("241 873 82 20", depot.Child("tab").Attr("mappingTabActive"));
        Assert.Equal("!GOODS", depot.Child("tab").Child("tabButton0").Text()!.Content);
        // every member the view builds is in the layout, except the construction box's two the shipped file leaves out
        var missing = new List<string>();
        foreach (var kind in new[] { SelectionKind.Construction, SelectionKind.Production, SelectionKind.Mine, SelectionKind.Depot, SelectionKind.BuildingDefault })
        {
            var e = t.Element(selection.Element(InfoBoxes.ElementOf(kind)!)!);
            missing.AddRange(BaseSelection.Box(kind).Members.Where(m => !e.Child(m.Name).Exists).Select(m => $"{e.Name}.{m.Name}"));
        }
        Assert.Equal(new[] { "infoboxConstruction.textInProgress", "infoboxConstruction.verticalBar" }, missing);
    }

    [Fact]
    public void SettingsPanelIsReadFromTheOriginalsLayout()
    {
        var doc = Converted(IngameSettingsPanel.LayoutFile);
        if (doc is null) return;
        var t = new UiTemplates(Converted(UiLayout.TemplatesFile));
        var root = t.Element(doc.Root!);
        Assert.Equal(new Rect2(0, 0, 1024, 768), root.Rect(new Vector2(1024, 768), new Vector2(1024, 768)));
        Assert.Equal(new[] { "closeButton", "tab" }, root.Created().Select(c => c.Name));
        var tab = root.Child("tab");
        Assert.Equal("tabcontrol", tab.ControlType);
        Assert.Equal(2, tab.Int("count", 0));
        // the slots: goodprioslot<N> through the local template t_slot to goodIngameButton, 40 × 40 at their own places
        var slots = tab.Child("tab1").Child("contGoodPriority").Child("container").Child("container").Child("slots");
        var names = slots.Created().Select(c => c.Name).ToList();
        Assert.Equal(Enumerable.Range(0, SettingsRules.PrioritySlots).Select(i => $"goodprioslot{i}").Append("dragslot"), names);
        Assert.Equal(new Rect2(5, 125, 40, 40), slots.Child("goodprioslot5").Rect(new Vector2(306, 482), new Vector2(1024, 768)));
        Assert.Equal(new Rect2(261, 437, 40, 40), slots.Child("goodprioslot18").Rect(new Vector2(306, 482), new Vector2(1024, 768)));
        Assert.Equal("ui_ingame.dds", root.Attr("texturePrioNotUsed"));
        Assert.Equal("688 856 40 40", root.Attr("mappingPrioNotUsed"));
        // the distribution: ten group buttons and six nested building / slider pairs
        var spreading = root.Child("contGoodSpreading").Child("container");
        Assert.Equal(SettingsRules.GroupButtons, spreading.Created().Count(c => c.Name.StartsWith("waregroup", StringComparison.Ordinal)));
        var pair = spreading.Child("building0");
        for (int i = 1; i < SettingsRules.EntryPairs; i++)
        {
            Assert.Equal("slider2", pair.Child($"slider{i - 1}").ControlType);
            pair = pair.Child($"building{i}");
            Assert.True(pair.Exists, $"building{i}");
        }
        var slider = root.Child("contSettings").Child("contSpreadingBright").Child("contSpreading").Child("picNear").Child("sliderNear");
        Assert.Equal(0.5f, slider.Float("value", -1));                  // the template slider's value
        Assert.True(slider.Child("throttle").Exists);
    }

    [Fact]
    public void GoodIconsAreFoundByTheNameWithUnderscores()
    {
        var doc = Converted(UiLayout.IconConfigFile);
        if (doc is null) return;
        var icons = IconConfig.Read(doc).Goods;
        Assert.Equal(new UiPicture("game/gfx/ui_ingame.dds", new Rect2(640, 856, 40, 40)), icons.Of("Food Salt Scots"));
        Assert.NotNull(icons.Of("Wood"));
        Assert.NotNull(icons.Of(InfoBoxContent.ForesterTreeIcon));
        Assert.Null(icons.Of("No Such Good"));
    }

    // ── good buttons ──────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(5, 0, 0, "5", CountColour.Normal)]
    [InlineData(0, 0, 0, "0", CountColour.Empty)]
    [InlineData(3, 6, 0, "3/6", CountColour.Empty)]
    [InlineData(6, 6, 0, "6/6", CountColour.Full)]
    [InlineData(4, 0, 2, "4+2", CountColour.Normal)]
    [InlineData(0, 0, 1, "0+1", CountColour.Normal)]
    public void GoodButtonCountsAreTheOriginals(int amount, int max, int extra, string text, CountColour colour)
    {
        var (t, c) = new GoodSlot(null, Amount: amount, Max: max, Extra: extra).Count();
        Assert.Equal(text, t);
        Assert.Equal(colour, c);
    }

    [Theory]
    [InlineData(0f, "0%")]
    [InlineData(0.125f, "13%")]
    [InlineData(0.994f, "99%")]
    [InlineData(1f, "100%")]
    public void ConstructionPercentIsRounded(float progress, string text) => Assert.Equal(text, InfoBoxContent.Percent(progress));

    [Theory]
    [InlineData(0.5f, "50%")]
    [InlineData(0.999f, "99%")]
    [InlineData(-1f, "-100%")]
    public void ProductivityPercentIsTruncated(float productivity, string text) => Assert.Equal(text, InfoBoxContent.ProductivityPercent(productivity));

    // ── the priority copy and the settings commands ───────────────────────────────────────────────────────────────

    [Fact]
    public void PriorityCopyMovesARankAndShiftsTheOnesBetween()
    {
        var copy = new PriorityCopy(new[] { new GoodRank(10, 0), new GoodRank(11, 1), new GoodRank(12, 2), new GoodRank(13, 3) });
        Assert.Equal(12, copy.GoodAtRank(2));
        Assert.Equal(-1, copy.GoodAtRank(7));
        copy.MoveRank(0, 2);                                            // down the list: the ones between move up
        Assert.Equal(new[] { new GoodRank(10, 2), new GoodRank(11, 0), new GoodRank(12, 1), new GoodRank(13, 3) }, copy.Entries);
        copy.MoveRank(3, 0);                                            // up the list: the ones between move down
        Assert.Equal(new[] { new GoodRank(10, 3), new GoodRank(11, 1), new GoodRank(12, 2), new GoodRank(13, 0) }, copy.Entries);
        // the original moves every entry of the from rank (S 005c27c0)
        var shared = new PriorityCopy(new[] { new GoodRank(1, 0), new GoodRank(2, 0), new GoodRank(3, 1) });
        shared.MoveRank(0, 1);
        Assert.Equal(new[] { new GoodRank(1, 1), new GoodRank(2, 1), new GoodRank(3, 0) }, shared.Entries);
        Assert.Equal(3, shared.GoodAtRank(0));
    }

    [Fact]
    public void ConfirmSendsTheSlidersAndTheListInTheOriginalsOrder()
    {
        var copy = new PriorityCopy(new[] { new GoodRank(7, 0), new GoodRank(8, 1) });
        var sent = SettingsRules.Confirm(0.1f, 0.2f, 0.3f, copy, 0.4f);
        Assert.Equal(new IGameCommand[]
        {
            new SetNearAllocationFactor(0.1f), new SetMediumAllocationFactor(0.2f), new SetFarAllocationFactor(0.3f),
            new SetTransportPriorities(new[] { new GoodRank(7, 0), new GoodRank(8, 1) }), new SetDefenseFactor(0.4f),
        }, sent);
        var ids = sent.Select(c => (long)((GameCommandAttribute)Attribute.GetCustomAttribute(c.GetType(), typeof(GameCommandAttribute))!).Original);
        Assert.Equal(new long[] { 0x20013, 0x20014, 0x20015, 0x20021, 0x20011 }, ids);
    }

    [Fact]
    public void DistributionOffersGroupsWithMoreThanOneUnlockedEntryAndSendsTheirWeights()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var groups = SettingsRules.Groups(world.View<IPlayerSettingsView>()!.ArrangementOf(0), world.Registry!);
        Assert.NotEmpty(groups);
        Assert.True(groups.Count <= SettingsRules.GroupButtons);
        foreach (var g in groups)
        {
            var entries = SettingsRules.Unlocked(g, world.Registry!).ToList();
            Assert.True(entries.Count > 1 && entries.Count <= SettingsRules.EntryPairs);
            Assert.All(entries, e => Assert.False(e.Building!.Production.ArrangementLocked));
        }
        var first = groups[0];
        var (index, _, _) = SettingsRules.Unlocked(first, world.Registry!).Last();
        var command = SettingsRules.Weight(first, index, 0.75f);
        Assert.Equal(new SetDistributionWeight(first.GroupId, index, 0.75f), command);
        Assert.True(world.Execute(command, 0).Accepted);
        Assert.Equal(0.75f, first.Entries[index].Weight);
        // the remake's reset button: 0x20020 for the group takes the default back
        Assert.True(world.Execute(new ResetDistribution(first.GroupId), 0).Accepted);
        Assert.NotEqual(0.75f, first.Entries[index].Weight);
    }

    /// <summary>
    /// Every offered group is found again from its marked button, whatever the sign of its good id: C01's Bavarian groups
    /// have hashed ids below 0 (the food group, the first one shown, among them), which the original's "none marked" −1
    /// test turned away, so the pairs kept the layout's picture (the kilt sewing's) and no tip (the maintainer's C01
    /// play-test, 2026-11-27).
    /// </summary>
    [Fact]
    public void EveryDistributionGroupIsFoundFromItsButtonWhateverItsIdsSign()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.BuildScripted(MatchKit.Map("C01"));
        var arrangement = world.View<IPlayerSettingsView>()!.ArrangementOf(0);
        var groups = SettingsRules.Groups(arrangement, world.Registry!);
        Assert.Contains(groups, g => g.GroupId < 0);
        for (int i = 0; i < groups.Count; i++)
        {
            var group = SettingsRules.GroupOf(arrangement, SettingsRules.SelectedGood(groups, i));
            Assert.Same(groups[i], group);
            Assert.All(SettingsRules.Unlocked(group!, world.Registry!), e => Assert.NotNull(e.Building));
        }
        Assert.Null(SettingsRules.GroupOf(arrangement, SettingsRules.SelectedGood(groups, -1)));
        Assert.Equal(0, SettingsRules.SelectedGood(groups, groups.Count));
    }

    // ── box contents from the world ───────────────────────────────────────────────────────────────────────────────

    static (World World, MenuSelection Selection, List<IGameCommand> Sent)? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var sent = new List<IGameCommand>();
        var selection = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c =>
            {
                sent.Add(c);
                return world.Execute(c, 0).Accepted;
            });
        return (world, selection, sent);
    }

    [Fact]
    public void CastleBoxShowsTheTribesWaresWithTheirStockAndTogglesAFlag()
    {
        if (Open() is not var (world, selection, sent)) return;
        Assert.True(selection.SelectAt(Castle));
        Assert.Equal(SelectionKind.Depot, selection.Kind);
        var content = BaseSelection.Read<DepotBoxPart>(world, selection.Kind, selection.Target);
        Assert.True(world.TryGet<IBuildingView>(selection.Target.Id, out var castle));
        var tribe = (TribeDef)world.System<PlayerTable>()[0].Tribe!.Definition!;
        var wares = tribe.Goods.Select(r => r.Entry!).Where(e => e.Definition is GoodDef { Type: GoodType.Ware }).ToList();
        Assert.Equal(wares, content.List.Select(e => e.Good));
        var stock = castle.OutputStock.ToDictionary(kv => kv.Key, kv => kv.Value);
        Assert.All(content.List, e => Assert.Equal(stock.GetValueOrDefault(e.Good!), e.Amount));
        Assert.Contains(content.List, e => e.Amount > 0);
        // a click on a good button sends 0x2001E for the castle and the good; its flag turns
        var good = content.List.First(e => e.Amount > 0).Good!;
        bool before = castle.GoodFlags.FirstOrDefault(kv => kv.Key == good).Value;
        selection.ToggleGoodFlag(good);
        Assert.Equal(new ToggleGoodFlag(selection.Target.Id.Value, good.OriginalId!.Value), Assert.Single(sent));
        Assert.NotEqual(before, castle.GoodFlags.FirstOrDefault(kv => kv.Key == good).Value);
        var after = BaseSelection.Read<DepotBoxPart>(world, selection.Kind, selection.Target);
        Assert.Equal(!before, after.Flags.TryGetValue(good, out var on) && on);
    }

    /// <summary>
    /// The "+N" of a soldier button counts the soldiers whose home is the building, on their way to it (<c>Building+0x108</c>,
    /// <c>ReferencesSettler::CountByPropertyId</c> S 0053d840, in <c>InfoBoxCasern::Update</c> S 0063b590 and
    /// <c>InfoBoxDepot::Update</c> S 00633b60), not the carriers a store sent out (the maintainer's C01 play-test, 2026-11-27: a
    /// barracks importing soldiers showed no "+N").
    /// </summary>
    [Fact]
    public void ASoldierOnItsWayCountsAfterThePlusOfItsLevel()
    {
        if (Open() is not var (world, selection, _)) return;
        Assert.True(selection.SelectAt(Castle));
        Assert.True(world.TryGet<Building>(selection.Target.Id, out var castle));
        var before = BaseSelection.Read<DepotBoxPart>(world, selection.Kind, selection.Target);
        var good = before.DepotSoldiers[0][0].Good!;
        int Plus(IReadOnlyList<GoodSlot?> slots) => slots.Where(e => e?.Good == good).Sum(e => e!.Value.Extra);
        Assert.Equal(0, Plus(before.DepotSoldiers.SelectMany(l => l).Select(e => (GoodSlot?)e).ToList()));
        // a soldier of the first level sent to the castle (Settler_LinkDestinationReference S 0053bf50)
        var soldier = world.System<Core.Game.Settlers.SettlerSystem>().CreateSettler(0, castle.Entrance, good, false)!;
        soldier.Home = castle.Id;
        castle.HomeSettlers.Add(soldier.Id);
        var after = BaseSelection.Read<DepotBoxPart>(world, selection.Kind, selection.Target);
        Assert.Equal(1, Plus(after.DepotSoldiers.SelectMany(l => l).Select(e => (GoodSlot?)e).ToList()));
        var casern = InfoBoxMilitary.Casern(world, castle, castle.Type!.Definition as BuildingDef);
        Assert.Equal(1, Plus(casern.Company));
    }

    [Fact]
    public void SiteBoxListsItsRequestsAsNotAvailableAndTheTribesBuilder()
    {
        if (Open() is not var (world, selection, _)) return;
        Assert.True(MatchKit.Registry.TryGet(BaseKinds.Building, "woodCutter", out var wood));
        Assert.True(world.Execute(new PlaceBuilding(wood.OriginalId!.Value, 51, 60), 0).Accepted);
        Assert.True(selection.SelectAt(new MapPos(51, 60)));
        Assert.Equal(SelectionKind.Construction, selection.Kind);
        var content = BaseSelection.Read<ConstructionBoxPart>(world, selection.Kind, selection.Target, "!WORKINGPLACE");
        var site = world.System<VillageSystem>().BuildingAt(new MapPos(51, 60))!;
        // nothing delivered and no street: one entry per open request, amount 0, "not available"
        Assert.Equal(site.Requests.All.Select(r => r.Good), content.List.Select(e => e.Good));
        Assert.NotEmpty(content.List);
        Assert.All(content.List, e => Assert.True(e is { Amount: 0, NotAvailable: true, Arrow: false }));
        var tribe = (TribeDef)world.System<PlayerTable>()[0].Tribe!.Definition!;
        Assert.Equal(tribe.Constructor!.Entry, content.Worker!.Value.Good);
        Assert.Equal("0%", InfoBoxContent.Percent(content.Progress!.Value));
    }

    [Fact]
    public void ProductionBoxShowsInputSlotsWorkerProductAndProductivity()
    {
        if (Open() is not var (world, _, _)) return;
        var tribe = (TribeDef)world.System<PlayerTable>()[0].Tribe!.Definition!;
        var village = world.System<VillageSystem>();
        // a workshop with inputs, placed by the village without a placement test
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Production: { StockLimit: > 0, Product.Good.Entry.Definition: GoodDef { Costs.Count: > 0 } } });
        var def = (BuildingDef)type.Definition!;
        var b = village.PlaceBuilding(world.System<PlayerTable>()[0], type, new MapPos(30, 30));
        var content = BaseSelection.Read<ProductionBoxPart>(world, SelectionKind.Production, new SelectionTarget(GameSelection.Building, b.Id));
        var inputs = InfoBoxContent.ProductInputs(((GoodDef)def.Production.Product.Good!.Entry!.Definition!).Costs);
        Assert.Equal(def.Production.StockLimit * inputs.Count, content.ListSlots);
        Assert.Equal(def.Production.Product.Good!.Entry, content.Product0!.Value.Good);
        Assert.Equal(def.Production.Worker?.Entry, content.Worker?.Good);
        Assert.True(content.Worker is null || content.Worker.Value is { Amount: 0, NotAvailable: true });
        Assert.False(content.NoEntry);
        float expected = world.System<StatisticsSystem>().Productivity.TryGet((ulong)b.Id.Value, out var p) ? p : -1f;
        Assert.Equal(expected, content.Productivity);
        // every listed good is one of the inputs
        Assert.All(content.List, e => Assert.Contains(inputs, i => i.Good == e.Good));
    }
}
