using System.Xml.Linq;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The tips and the message box against the original's numbers (sadk-resurrected docs/sim/ingame-ui.md §3.2.2, §3.4): the
/// popup's place at the cursor (<c>UiTip_PlacePopupAtCursor</c> S 004b54b0), its size rule and the template read from
/// <c>templates.xml</c> (S 004c5e30, S 004c6320), the world tooltip's texts (S 005ef740), the pick tests, the sacrifice
/// tooltip's times (S 00647590) and the message box's buttons (S 0062c610).
/// </summary>
public sealed class TooltipTests
{
    static readonly Vector2 Screen = new(1600, 900);

    [Fact]
    public void TipStandsInItsCornerOfTheCursor()
    {
        var size = new Vector2(120, 34);
        var cursor = new Vector2(500, 400);
        Assert.Equal(new Vector2(500, 366), UiTips.Place(cursor, size, Screen, UiTipAlign.TopRight));
        Assert.Equal(new Vector2(380, 366), UiTips.Place(cursor, size, Screen, UiTipAlign.TopLeft));
        Assert.Equal(new Vector2(500, 400), UiTips.Place(cursor, size, Screen, UiTipAlign.BottomRight));
        Assert.Equal(new Vector2(380, 400), UiTips.Place(cursor, size, Screen, UiTipAlign.BottomLeft));
        // pushed back onto the screen at its edges
        Assert.Equal(new Vector2(1480, 0), UiTips.Place(new Vector2(1590, 10), size, Screen, UiTipAlign.TopRight));
        Assert.Equal(new Vector2(0, 866), UiTips.Place(new Vector2(-5, 890), size, Screen, UiTipAlign.BottomLeft));
    }

    [Theory]
    [InlineData("topleft", UiTipAlign.TopLeft)]
    [InlineData("TopRight", UiTipAlign.TopRight)]
    [InlineData("bottomleft", UiTipAlign.BottomLeft)]
    [InlineData("bottomright", UiTipAlign.BottomRight)]
    [InlineData(null, UiTipAlign.TopRight)]
    [InlineData("left", UiTipAlign.TopRight)]
    public void TipAlignmentIsReadAsTheOriginalReadsIt(string? value, UiTipAlign align) => Assert.Equal(align, UiTips.Align(value));

    [Fact]
    public void TipTimesAreTheOriginals()
    {
        Assert.Equal(0.07f, UiTips.HoverSeconds);
        Assert.Equal(0.2f, UiTips.FadeSeconds);
        Assert.Equal(200f, UiTipLayout.WrapWidth);
        Assert.Equal(0f, UiTips.Smootherstep(0f));
        Assert.Equal(1f, UiTips.Smootherstep(1f));
        Assert.Equal(0.5f, UiTips.Smootherstep(0.5f), 5);
    }

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void DefaultTipIsTheTemplatesFrame()
    {
        var doc = Converted(BuildMenuLayout.TemplatesFile);
        if (doc is null) return;
        var tip = UiTipLayout.Read(doc, new UiTemplates(doc))!;
        Assert.Equal(new Vector2(20, 12), tip.Border);
        Assert.Equal(new Vector2(64, 32), tip.MinSize);
        Assert.Equal("Subline_Garamond", tip.Font);
        Assert.Equal(new Vector2(-3, -3), tip.TextOffset);
        var shape = tip.Picture.Child("shape");
        Assert.Equal("ui_ingame5", shape.Attr("texture"));
        Assert.Equal("308 24 126 118", shape.Attr("mapping"));
        Assert.Equal(20, shape.Int("bordertop", 0));
        Assert.Equal(23, shape.Int("borderbottom", 0));
        Assert.Equal(16, shape.Int("borderleft", 0));
        Assert.Equal(22, shape.Int("borderright", 0));
        // the frame is the text plus twice the border, at least minsize
        Assert.Equal(new Vector2(120, 40), tip.SizeFor(new Vector2(80, 16)));
        Assert.Equal(new Vector2(64, 32), tip.SizeFor(new Vector2(10, 4)));
    }

    [Fact]
    public void TipTextBlockIsCentredForEveryText()
    {
        // the castle's flag: the world tip shows "Hauptquartier" and then, without closing, "Fahne" in the same popup; the
        // text block is made for each text alone (S 004c5e30), never wider for the text shown before it
        var doc = Converted(BuildMenuLayout.TemplatesFile);
        if (doc is null) return;
        var tip = UiTipLayout.Read(doc, new UiTemplates(doc))!;
        var fahne = new Vector2(37, 21);
        Assert.Equal(new Vector2(77, 45), tip.SizeFor(fahne));
        // (77 - 38) / 2 - 3 = 16.5 and (45 - 22) / 2 - 3 = 8.5, on whole pixels
        Assert.Equal(new Rect2(16, 8, 38, 22), tip.TextRect(fahne));
        var hq = new Vector2(85, 21);
        Assert.Equal(new Rect2(16, 8, 86, 22), tip.TextRect(hq));
        // the block's centre is the frame's centre moved by the offset, whatever came before
        foreach (var text in new[] { fahne, hq, new Vector2(10, 4) })
        {
            var r = tip.TextRect(text);
            Assert.InRange(r.GetCenter().X - (tip.SizeFor(text).X / 2 + tip.TextOffset.X), -1f, 0f);
        }
    }

    [Fact]
    public void MessageBoxButtonsAreTheModesAndCentred()
    {
        Assert.Equal(new[] { ("!Yes", Key.Enter), ("!No", Key.Escape) }, UiMessageBoxRules.Buttons(UiMessageBoxMode.YesNo));
        Assert.Equal(new[] { ("!Abort", Key.Escape), ("!Retry", Key.Enter), ("!Ignore", Key.I) },
            UiMessageBoxRules.Buttons(UiMessageBoxMode.AbortRetryIgnore));
        Assert.Single(UiMessageBoxRules.Buttons(UiMessageBoxMode.Ok));
        // the answers by mode (GetClickedResult S 0062c150)
        Assert.Equal(UiMessageBoxResult.YesOrOk, UiMessageBoxRules.Result(UiMessageBoxMode.YesNo, 0));
        Assert.Equal(UiMessageBoxResult.No, UiMessageBoxRules.Result(UiMessageBoxMode.YesNo, 1));
        Assert.Equal(UiMessageBoxResult.Cancel, UiMessageBoxRules.Result(UiMessageBoxMode.OkCancel, 1));
        Assert.Equal(UiMessageBoxResult.Abort, UiMessageBoxRules.Result(UiMessageBoxMode.Abort, 0));
        Assert.Equal(UiMessageBoxResult.Retry, UiMessageBoxRules.Result(UiMessageBoxMode.RetryAbort, 0));
        Assert.Equal(UiMessageBoxResult.Abort, UiMessageBoxRules.Result(UiMessageBoxMode.RetryAbort, 1));
        Assert.Equal(UiMessageBoxResult.Ignore, UiMessageBoxRules.Result(UiMessageBoxMode.AbortRetryIgnore, 2));
        Assert.Equal(UiMessageBoxResult.None, UiMessageBoxRules.Result(UiMessageBoxMode.Ok, 1));
        // the shipped box: two buttons of 110 with 24 between them, centred on the container
        Assert.Equal(new[] { -122f, 12f }, UiMessageBoxRules.ButtonX(2, 110, 24));
        Assert.Equal(new[] { -55f }, UiMessageBoxRules.ButtonX(1, 110, 24));
        var doc = Converted(BuildMenuLayout.TemplatesFile);
        if (doc is null) return;
        var box = new UiTemplates(doc).Template(UiMessageBoxRules.Template)!;
        Assert.Equal((int)UiMessageBoxMode.YesNo, box.Int("type", -1));
        Assert.Equal(24, box.Int("buttonspread", 0));
        Assert.Equal(new Rect2(600, 350, 400, 200), box.Rect(Screen, Screen));
        Assert.Equal(new Vector2(110, 32), box.Child("button").Rect(new Vector2(400, 200), Screen).Size);
    }

    [Theory]
    [InlineData(0, "!immediate")]
    [InlineData(99, "!immediate")]
    [InlineData(100, "00:10")]
    [InlineData(6000, "10:00")]
    [InlineData(18050, "30:05")]
    [InlineData(99999, "166:39")]
    [InlineData(100000, "-")]
    public void SacrificeTimesAreTheOriginals(int tenths, string text) => Assert.Equal(text, SacrificeTipRules.Duration(tenths, k => k));

    [Fact]
    public void SacrificeDescriptionIsItsNameWithDesc()
    {
        Assert.Equal("Food Bonus_desc", SacrificeTipRules.DescriptionKey("Food Bonus"));
        Assert.Equal((new Color(0.8f, 0.8f, 0.7f, 1f), Colors.White), SacrificeTipRules.DescriptionColours);
    }

    [Fact]
    public void PickTestsHitWhatTheRayMeets()
    {
        var sphere = HoverPicks.Sphere(new[] { new System.Numerics.Vector3(0, 0, 0), new System.Numerics.Vector3(0, 2, 0) });
        Assert.Equal(new Vector3(0, 1, 0), sphere.Centre);
        Assert.Equal(1f, sphere.Radius);
        Assert.True(HoverPicks.RayHitsSphere(new Vector3(0, 1, -5), Vector3.Back, Vector3.Up, 0.8f));
        Assert.False(HoverPicks.RayHitsSphere(new Vector3(0, 1, -5), Vector3.Forward, Vector3.Up, 0.8f));
        Assert.False(HoverPicks.RayHitsSphere(new Vector3(1, 1, -5), Vector3.Back, Vector3.Up, 0.8f));
        var box = new Aabb(new Vector3(-1, 0, -1), new Vector3(2, 3, 2));
        Assert.True(WorldPicks.RayHitsBox(new Vector3(0, 10, 0), Vector3.Down, box));
        Assert.False(WorldPicks.RayHitsBox(new Vector3(0, 10, 0), Vector3.Up, box));
        Assert.False(WorldPicks.RayHitsBox(new Vector3(2, 10, 0), Vector3.Down, box));
        Assert.Equal(0.8f, HoverPicks.SphereShare);
        Assert.Equal(0.66f, HoverPicks.DonkeyShare);
    }

    [Fact]
    public void WorldTipNamesTheFlagAndTheBuilding()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        string Text(string key) => $"[{key}]";
        // the own castle's flag (46, 55): "!Flag"; an enemy's flag (68, 55) is no flag of the local player
        var flag = HoverTipRules.For(world, 0, new MapPos(46, 55), EntityId.None, EntityId.None, _ => true, Text);
        Assert.Equal("[!Flag]", flag.Text);
        Assert.True(flag.OwnObject);
        // the own castle (46, 56) by its cell: its name alone (a store makes no good)
        var castle = HoverTipRules.For(world, 0, new MapPos(46, 56), EntityId.None, EntityId.None, _ => true, Text);
        Assert.True(castle.OwnObject);
        var id = SelectionRules.BuildingAtOrAdjacent(world, new MapPos(46, 56));
        Assert.True(world.TryGet<IBuildingView>(id, out var b));
        Assert.Equal($"[{((BuildingDef)b.Type!.Definition!).Name}]", castle.Text);
        // the enemy's castle names itself too (any owner), but without a render instance the cell finds none
        Assert.NotEqual("", HoverTipRules.For(world, 0, new MapPos(68, 56), EntityId.None, EntityId.None, _ => true, Text).Text);
        Assert.Equal("", HoverTipRules.For(world, 0, new MapPos(68, 56), EntityId.None, EntityId.None, _ => false, Text).Text);
    }

    // Tip::Update S 004b5a70 driven frame by frame: (hovered, moved, button down, dt)
    static (int Opened, int Closed) Run(UiTipState state, bool active, params (bool Hovered, bool Moved, bool Down, float Dt)[] frames)
    {
        int opened = 0, closed = 0;
        foreach (var f in frames) state.Update(active, f.Hovered, f.Moved, f.Down, f.Dt, () => { opened++; return true; }, () => { }, () => closed++);
        return (opened, closed);
    }

    [Fact]
    public void WidgetTipOpensAfterAStillHoverAndClosesOnAButton()
    {
        var s = new UiTipState();
        // 0.06 s is not yet more than the hover time; the next frame's 0.08 s opens it
        Assert.Equal((0, 0), Run(s, true, (true, false, false, 0.03f), (true, false, false, 0.03f)));
        Assert.False(s.Shown);
        Assert.Equal((1, 0), Run(s, true, (true, false, false, 0.02f)));
        Assert.True(s.Shown);
        // shown, it stays while the cursor moves over its owner (the hover time falls to 0)
        Assert.Equal((0, 0), Run(s, true, (true, true, false, 0.016f)));
        Assert.True(s.Shown);
        Assert.Equal(0f, s.HoverTime);
        // a mouse button closes it and keeps it closed while held
        Assert.Equal((0, 1), Run(s, true, (true, false, true, 0.05f), (true, false, true, 0.05f), (true, false, true, 0.05f)));
        Assert.False(s.Shown);
        // released over the still owner, it opens at once again (the hover time kept growing)
        Assert.Equal((1, 0), Run(s, true, (true, false, false, 0.016f)));
        // the cursor moving off the owner closes it
        Assert.Equal((0, 1), Run(s, true, (false, true, false, 0.016f)));
    }

    [Fact]
    public void WidgetTipWithoutTextOrDataDoesNothing()
    {
        var s = new UiTipState();
        Assert.Equal((0, 0), Run(s, false, (true, false, false, 1f), (true, false, false, 1f)));
        Assert.Equal(0f, s.HoverTime);
        // a moving cursor never opens it
        Assert.Equal((0, 0), Run(s, true, (true, true, false, 1f), (true, true, false, 1f)));
    }

    [Fact]
    public void CancelClosesAShownTipAndForgetsTheHoverTime()
    {
        var s = new UiTipState();
        Run(s, true, (true, false, false, 0.1f));
        Assert.True(s.Shown);
        int closed = 0;
        s.Cancel(() => closed++);
        Assert.Equal(1, closed);
        Assert.False(s.Shown);
        Assert.Equal(0f, s.HoverTime);
        // a tip that is not shown is not closed again
        s.Cancel(() => closed++);
        Assert.Equal(1, closed);
    }

    [Fact]
    public void AnotherProviderClosesTheTipButKeepsTheHoverTime()
    {
        // Tip::SetProvider S 004b5960: the shown popup closes; the cursor still resting, the next frame opens the new one
        var s = new UiTipState();
        Run(s, true, (true, false, false, 0.1f));
        int closed = 0;
        s.Release(() => closed++);
        Assert.Equal(1, closed);
        Assert.False(s.Shown);
        Assert.Equal((1, 0), Run(s, true, (true, false, false, 0.016f)));
    }

    static T Get<T>(string kind, string key) where T : Sadk.Engine.Registry.Def => (T)MatchKit.Registry.Get(kind, key).Definition;

    static IEnumerable<(string, int)> Pairs(IEnumerable<GoodAmount> list) => list.Select(c => (c.Good!.Entry!.Key, c.Amount));

    [Fact]
    public void BuildingTipListsCostsProductionAndNeeds()
    {
        if (!MatchKit.Available) return;
        // buildings.lua: the Scots' sawmill makes planks, frame cost 2 planks, cost 2 Scots stones; Goods.lua: a plank costs a log
        var sawMill = Get<BuildingDef>(BaseKinds.Building, "sawMill");
        Assert.Equal(new[] { ("plank", 2), ("stoneScots", 2) }, Pairs(RichTipRules.AllCosts(sawMill)));
        Assert.Equal(new[] { ("plank", 1) }, Pairs(RichTipRules.Production(sawMill)));
        Assert.Equal(new[] { ("wood", 1) }, Pairs(RichTipRules.Needs(sawMill)));
        var scots = Get<TribeDef>(BaseKinds.Tribe, "scots");
        var plank = Get<GoodDef>(BaseKinds.Good, "plank");
        var wood = Get<GoodDef>(BaseKinds.Good, "wood");
        Assert.Contains(sawMill, RichTipRules.Producers(scots, plank));
        Assert.Contains(sawMill, RichTipRules.Consumers(scots, wood));
        // the sawmill's planks are used by the buildings that make something of planks; each is listed once, in id order
        var dependants = RichTipRules.Dependants(scots, sawMill);
        Assert.Equal(dependants.Distinct().Count(), dependants.Count);
        Assert.All(dependants, d => Assert.True(RichTipRules.ConsumesGood(d, plank)));
        Assert.Equal(dependants.OrderBy(d => d.Entry!.OriginalIdIndex), dependants);
    }

    [Fact]
    public void EitherGroupGoodsAreLookedIntoOnce()
    {
        if (!MatchKit.Available) return;
        // Goods.lua: salt costs the either-group good "Food Salt Scots" (fish or bread)
        var salt = Get<GoodDef>(BaseKinds.Good, "saltScots");
        var bread = Get<GoodDef>(BaseKinds.Good, "bread");
        Assert.True(RichTipRules.CostsContainGood(salt, bread, true));
        Assert.False(RichTipRules.CostsContainGood(salt, bread, false));
        // the producers of an either-group good are its parts' producers, appended in its cost order
        var scots = Get<TribeDef>(BaseKinds.Tribe, "scots");
        var food = Get<GoodDef>(BaseKinds.Good, "foodScots");
        var expected = food.Costs.SelectMany(c => RichTipRules.Producers(scots, (GoodDef)c.Good!.Entry!.Definition)).ToList();
        Assert.Equal(expected, RichTipRules.Producers(scots, food));
        Assert.NotEmpty(expected);
    }

    [Fact]
    public void RichTipTextsAreTheOriginals()
    {
        Assert.Equal("!Produced by:", RichTipRules.ProducedBy);
        Assert.Equal("-", RichTipRules.ProducerList(Array.Empty<BuildingDef>(), k => k));
        Assert.Equal("120 | 120", RichTipRules.Health(120, 120));
        Assert.Equal("20 + 4", RichTipRules.WithBonus(20, 24));
        Assert.Equal("20", RichTipRules.WithBonus(20, 20));
        Assert.Equal("19", RichTipRules.WithBonus(20, 19));
        Assert.Equal("Rang 1", RichTipRules.RankText("Rang", 0));
        Assert.Equal("!WoodcutterHut_tipp_lang", RichTipRules.DescriptionKey(new BuildingDef { Name = "WoodcutterHut" }));
        Assert.Equal((new Color(0.8f, 0.8f, 0.7f, 1f), Colors.White), UiRichTip.LabelValueColours);
    }

    [Fact]
    public void RichTipTemplatesAreInTheLayouts()
    {
        var doc = Converted(BuildMenuLayout.TemplatesFile);
        if (doc is null) return;
        var t = new UiTemplates(doc);
        foreach (var (kind, size) in new[] { (RichTipKinds.Good, new Vector2(260, 134)), (RichTipKinds.Building, new Vector2(246, 200)),
                     (RichTipKinds.InfoboxBuilding, new Vector2(296, 200)), (RichTipKinds.Soldier, new Vector2(246, 60)),
                     (RichTipKinds.Sacrifice, new Vector2(260, 220)) })
        {
            var e = t.Template(kind);
            Assert.NotNull(e);
            Assert.Equal(size, e!.DeploymentPair("size"));
        }
        // the members the ShowFor functions fill
        Assert.True(t.Template(RichTipKinds.Good)!.Child("lbBuildingName").Exists);
        Assert.True(t.Template(RichTipKinds.Building)!.Child("needs4").Exists);
        Assert.True(t.Template(RichTipKinds.InfoboxBuilding)!.Child("lbDepends").Exists);
        Assert.True(t.Template(RichTipKinds.Soldier)!.Child("lbRank").Exists);
    }
}
