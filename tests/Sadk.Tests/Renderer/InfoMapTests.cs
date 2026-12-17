using System.Xml.Linq;
using Core.Game.Rendering.InfoMaps;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine.Content;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The info maps 2 and 3 without a scene tree (the original's <c>OverlayPanel</c>, ingame-ui.md §3.8.6, hud-panels.md §3.6.1):
/// the layers, the categories, the placement and what a building's overlay shows (<c>OverlayBuilding::UpdateFromBuilding</c>
/// S 006403c0) for each kind of building state.
/// </summary>
public sealed class InfoMapTests
{
    [Fact]
    public void LayersTwoToFourAreOnAndTheButtonsToggleZeroAndOne()
    {
        // OverlayPanel::LoadFromXml S 0061fc60 turns on 2, 3, 4; btInfoMap2 / btInfoMap3 toggle 0 / 1
        Assert.Equal(new[] { false, false, true, true, true }, InfoMapRules.StartLayers());
        Assert.Equal(0, InfoMapRules.Productivity);
        Assert.Equal(1, InfoMapRules.Military);
    }

    [Fact]
    public void MilitaryTypesAreCategoryOne()
    {
        var plain = new BuildingDef();
        Assert.Equal(0, InfoMapRules.BuildingCategory(plain));
        var tower = new BuildingDef { Health = 100 };
        Assert.Equal(1, InfoMapRules.BuildingCategory(tower));
        var barracks = new BuildingDef();
        barracks.Military.Casern = true;
        Assert.Equal(1, InfoMapRules.BuildingCategory(barracks));
    }

    [Fact]
    public void PlacementCentresOnTheAnchorAndLiftsBySize()
    {
        // S 0063e770: the first of bit 0, 1, 2 of the size mask; none for a mine or harbour mask
        Assert.Equal(0.02f, InfoMapRules.Lift(7, 0.02f, 0.045f, 0.1f));
        Assert.Equal(0.045f, InfoMapRules.Lift(6, 0.02f, 0.045f, 0.1f));
        Assert.Equal(0.1f, InfoMapRules.Lift(4, 0.02f, 0.045f, 0.1f));
        Assert.Equal(0f, InfoMapRules.Lift(8, 0.02f, 0.045f, 0.1f));
        // S 0063d870: anchor − size / 2, lifted by the fraction of the screen height
        Assert.Equal(new Vector2(450, 300 - 50 - 76.8f), InfoMapRules.Corner(new Vector2(500, 300), new Vector2(100, 100), 0.1f, 768));
        // ProjectToScreen: 0 < x ≤ w, 0 < y ≤ h, in front
        Assert.True(InfoMapRules.OnScreen(new Vector2(1024, 768), new Vector2(1024, 768), true));
        Assert.False(InfoMapRules.OnScreen(new Vector2(0, 10), new Vector2(1024, 768), true));
        Assert.False(InfoMapRules.OnScreen(new Vector2(10, 10), new Vector2(1024, 768), false));
    }

    /// <summary>
    /// A shown overlay asks in every frame: its state is made without garbage (the percent texts made once), and two states of
    /// the same building are equal, which is how the view finds that it has nothing to change.
    /// </summary>
    [Fact]
    public void AnOverlaysStateAllocatesNothingAndComparesByValue()
    {
        var site = new BuildingOverlayInput { Name = "Woodcutter", RemainingA = 0.5f, RemainingB = 0.2f };
        var tower = new BuildingOverlayInput { Name = "Tower", TerritoryBuilding = true, HitpointRatio = 0.75f, Swordsmen = 2 };
        InfoMapRules.Building(site);
        InfoMapRules.Building(tower);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            InfoMapRules.Building(site);
            InfoMapRules.Building(tower);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(InfoMapRules.Building(tower), InfoMapRules.Building(tower));
        Assert.NotEqual(InfoMapRules.Building(tower), InfoMapRules.Building(tower with { HitpointRatio = 0.5f }));
    }

    [Fact]
    public void ConstructionShowsHammersAndTheGreenProgress()
    {
        var s = InfoMapRules.Building(new BuildingOverlayInput { Name = "Woodcutter", RemainingA = 0.5f, RemainingB = 0.2f });
        Assert.True(s.Hammers);
        Assert.Equal(OverlayBar.Green, s.Bar);
        Assert.Equal(0.65f, s.BarValue, 5);
        // the float 0.65f is 0.6499999762; times the double 100 and truncated it is 64 (S 006403c0, InfoMapRules.Percent)
        Assert.Equal("64%", s.Text);
        Assert.Equal(LabelTint.Keep, s.Label);
        Assert.False(s.Soldiers);
        Assert.Equal(OverlayGoodsLayout.Construction, s.GoodsLayout);
        Assert.True(s.MissingGoods);
        // paused: production stopped instead of no worker
        var p = InfoMapRules.Building(new BuildingOverlayInput { RemainingA = 1, Paused = true, BuilderMissing = true });
        Assert.False(p.NoWorker);
        Assert.True(p.ProductionStopped);
        var w = InfoMapRules.Building(new BuildingOverlayInput { RemainingA = 1, BuilderMissing = true });
        Assert.True(w.NoWorker);
        Assert.False(w.MissingGoods);
    }

    [Theory]
    // productivity in percent: strictly above 66 green, above 33 orange, else red; no entry (−1) red
    [InlineData(0.67f, LabelTint.Green)]
    [InlineData(0.66f, LabelTint.Orange)]
    [InlineData(0.34f, LabelTint.Orange)]
    [InlineData(0.33f, LabelTint.Red)]
    [InlineData(0f, LabelTint.Red)]
    public void ProducersAreColouredByProductivity(float productivity, LabelTint tint)
    {
        var s = InfoMapRules.Building(new BuildingOverlayInput { Produces = true, HasProductivity = true, WorkerLimit = 1, Workers = 1, Productivity = productivity });
        Assert.Equal(tint, s.Label);
        Assert.True(s.LabelRgbOnly);
        Assert.Equal(OverlayBar.None, s.Bar);
        Assert.False(s.Hammers);
        Assert.Equal(LabelTint.Red, InfoMapRules.Building(new BuildingOverlayInput { Produces = true, HasProductivity = true }).Label);
    }

    [Fact]
    public void IdleAndStoppedProducersShowTheirIcons()
    {
        var idle = InfoMapRules.Building(new BuildingOverlayInput { Produces = true, HasProductivity = true, WorkerLimit = 1, Workers = 0, ProductionEnabled = false });
        Assert.True(idle.NoWorker);
        // no worker hides the stopped icon and the missing goods
        Assert.False(idle.ProductionStopped);
        Assert.False(idle.MissingGoods);
        var stopped = InfoMapRules.Building(new BuildingOverlayInput { Produces = true, HasProductivity = true, WorkerLimit = 1, Workers = 1, ProductionEnabled = false });
        Assert.True(stopped.ProductionStopped);
        var catapult = InfoMapRules.Building(new BuildingOverlayInput { Catapult = true, ProductionEnabled = false });
        Assert.True(catapult.NotShooting);
    }

    [Fact]
    public void MilitaryBuildingsShowTheirSoldiersAndHitPoints()
    {
        var tower = InfoMapRules.Building(new BuildingOverlayInput { TerritoryBuilding = true, Swordsmen = 3, Bowmen = 1, HitpointRatio = 0.755f });
        Assert.True(tower.Soldiers);
        Assert.Equal((3, 1), (tower.Swordsmen, tower.Bowmen));
        Assert.Equal(OverlayBar.Red, tower.Bar);
        Assert.Equal("75%", tower.Text);
        Assert.Equal(LabelTint.Green, tower.Label);
        Assert.Equal(LabelTint.Red, InfoMapRules.Building(new BuildingOverlayInput { TerritoryBuilding = true, UnderAttack = true }).Label);
        // a barracks: the counts, no bar, its own goods layout; the coin icon when its upgrade is off (not the headquarters)
        var barracks = InfoMapRules.Building(new BuildingOverlayInput { Casern = true, CoinUpgradeOff = true });
        Assert.True(barracks.Soldiers);
        Assert.Equal(OverlayBar.None, barracks.Bar);
        Assert.True(barracks.NoCoins);
        Assert.Equal(OverlayGoodsLayout.Casern, barracks.GoodsLayout);
        Assert.False(InfoMapRules.Building(new BuildingOverlayInput { Casern = true, Depot = true, TerritoryBuilding = true, CoinUpgradeOff = true }).NoCoins);
    }

    [Fact]
    public void TemplateIsReadFromTheOriginalsFiles()
    {
        if (MatchKit.Conversion is not { } c || !File.Exists(Path.Combine(c, "data", "game/ui/layout/templates.xml"))) return;
        var doc = XDocument.Load(Path.Combine(c, "data", "game/ui/layout/templates.xml"));
        var l = new BuildingOverlayLayout(new UiTemplates(doc), doc);
        Assert.Equal(new Color(0.26f, 0.94f, 0.21f, 1), l.Green);
        Assert.Equal(new Color(1, 0, 0, 1), l.Red);
        Assert.Equal((0.02f, 0.045f, 0.1f), l.Lift);
        Assert.Equal((new Vector2(14, -6), new Vector2(-22, 0), 3), l.Goods[OverlayGoodsLayout.Production]);
        Assert.Equal((new Vector2(0, -24), new Vector2(22, 0), 1), l.Goods[OverlayGoodsLayout.Casern]);
        // the bar in its two looks: the green bar's picture and the red one's
        Assert.Equal("52 888 121 8", l.Bars.Green.Child("bar").Child("shape").Attr("mapping"));
        Assert.Equal("52 904 121 8", l.Bars.Red.Child("bar").Child("shape").Attr("mapping"));
        Assert.Equal(new Vector2(100, 100), l.Element.Rect(Vector2.Zero, new Vector2(1024, 768)).Size);
    }

    [Fact]
    public void BuildingOverlayMembersStandInTheirParents()
    {
        if (MatchKit.Conversion is not { } c || !File.Exists(Path.Combine(c, "data", "game/ui/layout/templates.xml"))) return;
        var doc = XDocument.Load(Path.Combine(c, "data", "game/ui/layout/templates.xml"));
        var l = new BuildingOverlayLayout(new UiTemplates(doc), doc);
        var screen = new Vector2(1024, 768);
        // InitAndAttachToParent S 0063f550: labelBG (ov_bar, 134 × 21) at the overlay's corner
        var bg = l.Element.Child("labelBG").Rect(new Vector2(100, 100), screen);
        Assert.Equal(new Rect2(0, 0, 134, 21), bg);
        // on labelBG: the bar centred under it ((134 − 129) / 2 − 1), the hammers and the icons at its right end, centred on its
        // height; the name at 6, 8
        Assert.Equal(new Rect2(1.5f, 20, 129, 15), l.Bars.Green.Rect(bg.Size, screen));
        Assert.Equal(new Rect2(1.5f, 20, 129, 15), l.Bars.Red.Rect(bg.Size, screen));
        Assert.Equal(new Rect2(113, 2, 14, 12), l.Element.Child("hammers").Rect(bg.Size, screen));
        Assert.Equal(new Rect2(107, -10.5f, 31, 34), l.Element.Child("noWorker").Rect(bg.Size, screen));
        Assert.Equal(new Rect2(103, -10.5f, 39, 32), l.Element.Child("notShooting").Rect(bg.Size, screen));
        Assert.Equal(new Rect2(110, -5.5f, 28, 30), l.Element.Child("productionStopped").Rect(bg.Size, screen));
        Assert.Equal(new Rect2(102, -8, 34, 33), l.Element.Child("noCoins").Rect(bg.Size, screen));
        Assert.Equal(new Vector2(6, 8), l.Element.Child("label").Rect(bg.Size, screen).Position);
        // on the overlay: the soldier counts 36 down (21 when the bar is hidden: S 006403c0 subtracts the bar's 15)
        Assert.Equal(new Rect2(0, 36, 20, 18), l.Element.Child("swordsMen").Rect(new Vector2(100, 100), screen));
        Assert.Equal(new Rect2(54, 36, 19, 19), l.Element.Child("bowMen").Rect(new Vector2(100, 100), screen));
    }

    [Fact]
    public void SoldiersAndFightsHaveTheirCategories()
    {
        // CreateSoldierOverlay S 0061f770 stores 1, CreateFightOverlay S 0061f830 4; layer 4 is on from the start
        Assert.Equal(1, InfoMapRules.Military);
        Assert.Equal(4, InfoMapRules.Fights);
        Assert.True(InfoMapRules.StartLayers()[InfoMapRules.Fights]);
        Assert.False(InfoMapRules.StartLayers()[InfoMapRules.Military]);
    }

    [Theory]
    // UpdateHealthAndColor S 0063dd30: life / health as a float, compared with the floats 0.6 (S 007e7ad0) and 0.3 (S 007e2a70):
    // strictly above 0.6 green, strictly above 0.3 yellow, else red
    [InlineData(10, 10, SoldierBar.Green)]
    [InlineData(7, 10, SoldierBar.Green)]
    [InlineData(6, 10, SoldierBar.Yellow)]
    [InlineData(31, 100, SoldierBar.Yellow)]
    [InlineData(3, 10, SoldierBar.Red)]
    [InlineData(0, 10, SoldierBar.Red)]
    [InlineData(61, 100, SoldierBar.Green)]
    public void SoldierBarsFollowTheHealthRatio(int life, int health, SoldierBar bar)
    {
        var ratio = InfoMapRules.HealthRatio(life, health);
        Assert.NotNull(ratio);
        Assert.Equal((float)life / health, ratio!.Value);
        Assert.Equal(bar, InfoMapRules.HealthBar(ratio.Value));
    }

    [Fact]
    public void ASoldierGoodWithoutHealthLeavesTheBars()
    {
        // the bars are written only when the good's health is not 0
        Assert.Null(InfoMapRules.HealthRatio(5, 0));
    }

    [Fact]
    public void PlayerColoursComeFromTheIconConfigAndTheImage()
    {
        // S 0087f8c8: the program image's table, blue red green yellow white black magenta grey
        Assert.Equal(new Color(0, 0, 1, 1), InfoMapRules.ImagePlayerColours[0]);
        Assert.Equal(new Color(1, 0.9f, 0, 1), InfoMapRules.ImagePlayerColours[3]);
        Assert.Equal(new Color(0.1f, 0.7f, 0.7f, 1), InfoMapRules.ImagePlayerColours[7]);
        // IconConfig::LoadFromXml S 00611320: an attribute overrides its entry, a missing one keeps the image's
        var node = new XElement("PlayerColors", new XAttribute("red", "0.5 0 0 1"), new XAttribute("grey", "0.2 0.2 0.2 1"));
        var colours = InfoMapRules.PlayerColours(node);
        Assert.Equal(new Color(0, 0, 1, 1), colours[0]);
        Assert.Equal(new Color(0.5f, 0, 0, 1), colours[1]);
        Assert.Equal(new Color(0.2f, 0.2f, 0.2f, 1), colours[7]);
        Assert.Equal(InfoMapRules.ImagePlayerColours, InfoMapRules.PlayerColours(null));
        if (MatchKit.Conversion is not { } c || !File.Exists(Path.Combine(c, "data", "game/ui/layout/iconconfig.xml"))) return;
        var file = XDocument.Load(Path.Combine(c, "data", "game/ui/layout/iconconfig.xml")).Root!.Element(InfoOverlayPanel.PlayerColors);
        var original = InfoMapRules.PlayerColours(file);
        Assert.Equal(new Color(1, 0.9f, 0, 1), original[3]);
        Assert.Equal(new Color(0.4f, 0.4f, 0.4f, 1), original[5]);
        Assert.Equal(new Color(1, 0, 1, 1), original[6]);
    }

    [Theory]
    // OverlayFight::UpdateDisplay S 0063e190: (ticks + 9) / 10 of the end countdown when the local player attacks and the fight
    // ends, else of the demolition countdown of the local player's target, else hidden
    [InlineData(true, true, 300, true, false, -1, 30)]
    [InlineData(true, true, 291, true, false, -1, 30)]
    [InlineData(true, true, 290, true, false, -1, 29)]
    [InlineData(true, true, 1, true, false, -1, 1)]
    [InlineData(true, true, 0, true, false, -1, 0)]
    [InlineData(true, true, -1, false, false, -1, 0)]
    [InlineData(false, true, 300, true, true, 150, 15)]
    [InlineData(true, false, 300, true, true, 0, 0)]
    [InlineData(true, false, 300, true, false, 150, null)]
    [InlineData(false, false, -1, true, true, -1, null)]
    [InlineData(false, false, -1, false, true, 150, null)]
    public void TheFightClockCountsTheLocalPlayersCountdown(bool attacks, bool ending, int end, bool target, bool owns, int destroy, int? shown)
    {
        Assert.Equal(shown, InfoMapRules.FightClock(attacks, ending, end, target, owns, destroy));
    }

    [Theory]
    // ClockSymbol::Update S 0062ecd0: int(elapsed × aniSpeed) & 7; the fight overlay's clock turns at 8 pictures a second
    [InlineData(0.0, 0)]
    [InlineData(0.124, 0)]
    [InlineData(0.125, 1)]
    [InlineData(0.9, 7)]
    [InlineData(1.0, 0)]
    [InlineData(2.3, 2)]
    public void TheClockTurns(double seconds, int frame) => Assert.Equal(frame, InfoMapRules.ClockFrame(seconds, 8));

    [Theory]
    // ClockSymbol::Update S 0062ecd0: start + (end − start) × t / duration, truncated, kept between start and end
    [InlineData(0, 10, 100f, 0f, 0)]
    [InlineData(0, 10, 100f, 55f, 5)]
    [InlineData(0, 10, 100f, 250f, 10)]
    [InlineData(30, 0, 30f, 10f, 20)]
    [InlineData(30, 0, 30f, 45f, 0)]
    public void TheClockCountsItsNumber(int start, int end, float duration, float seconds, int shown) =>
        Assert.Equal(shown, InfoMapRules.ClockNumber(start, end, duration, seconds));

    [Fact]
    public void ThePercentTextIsTheDoubleProductTruncated()
    {
        // S 006406b7: the float ratio times the double 100, truncated; a float product would round 0.29f × 100 up to 29
        Assert.Equal("28%", InfoMapRules.Percent(0.29f));
        Assert.Equal("100%", InfoMapRules.Percent(1f));
        Assert.Equal("0%", InfoMapRules.Percent(0.009f));
        // the construction's text is that of its progress
        var s = InfoMapRules.Building(new BuildingOverlayInput { RemainingA = 0.5f, RemainingB = 0.92f });
        Assert.Equal(0.29f, s.BarValue);
        Assert.Equal("28%", s.Text);
    }

    [Fact]
    public void AProducerWithoutProductivityIsGreenInRgbOnly()
    {
        // the tail of S 006403c0 pushes keepAlpha 1 for the plain green as for the productivity colours (S 00640fba)
        var s = InfoMapRules.Building(new BuildingOverlayInput { Produces = true, HasProductivity = false, WorkerLimit = 1, Workers = 1 });
        Assert.Equal(LabelTint.Green, s.Label);
        Assert.True(s.LabelRgbOnly);
        // a military building that produces nothing keeps its full colour
        Assert.False(InfoMapRules.Building(new BuildingOverlayInput { TerritoryBuilding = true }).LabelRgbOnly);
    }

    [Fact]
    public void SoldierAndFightTemplatesAreReadFromTheOriginalsFiles()
    {
        if (MatchKit.Conversion is not { } c || !File.Exists(Path.Combine(c, "data", "game/ui/layout/templates.xml"))) return;
        var doc = XDocument.Load(Path.Combine(c, "data", "game/ui/layout/templates.xml"));
        var t = new UiTemplates(doc);
        var screen = new Vector2(1024, 768);
        // overlaySoldier: 100 × 100, the three bars (progressbarSmallest*, 35 × 8) centred 20 down, the colour dot right of them
        var soldier = t.Element(doc.Root!.Element(InfoOverlayPanel.SoldierTemplate)!);
        var size = soldier.Rect(Vector2.Zero, screen).Size;
        Assert.Equal(new Vector2(100, 100), size);
        Assert.False(soldier.Bool("visible", true));
        foreach (var bar in new[] { "progressRed", "progressYellow", "progressGreen" })
            Assert.Equal(new Rect2(31.5f, 20, 35, 8), soldier.Child(bar).Rect(size, screen));
        Assert.Equal("7 883 29 2", soldier.Child("progressRed").Child("bar").Child("shape").Attr("mapping"));
        Assert.Equal("7 875 29 2", soldier.Child("progressYellow").Child("bar").Child("shape").Attr("mapping"));
        Assert.Equal("7 867 29 2", soldier.Child("progressGreen").Child("bar").Child("shape").Attr("mapping"));
        Assert.Equal(new Rect2(68.5f, 20, 8, 8), soldier.Child("colorIcon").Rect(size, screen));
        // overlayFight: no size of its own; the bar, the label, the clock (template clock, 29 × 30) turning at 8 a second
        var fight = t.Element(doc.Root!.Element(InfoOverlayPanel.FightTemplate)!);
        Assert.Equal(Vector2.Zero, fight.Rect(Vector2.Zero, screen).Size);
        Assert.Equal((0.02f, 0.045f, 0.1f), (fight.Float("offsetSmall", 0), fight.Float("offsetMedium", 0), fight.Float("offsetLarge", 0)));
        Assert.Equal(new[] { "labelBG", "label", "clocksymbol" }, fight.Created().Select(e => e.Name).ToArray());
        Assert.Equal(new Rect2(0, 0, 134, 21), fight.Child("labelBG").Rect(Vector2.Zero, screen));
        var clock = fight.Child("clocksymbol");
        Assert.Equal("clocksymbol", clock.ControlType);
        Assert.Equal(new Rect2(76, -6, 29, 30), clock.Rect(Vector2.Zero, screen));
        Assert.Equal(8f, clock.Float("aniSpeed", 1));
        Assert.Equal("860 108 29 30", clock.Child("pic0").Child("shape").Attr("mapping"));
        Assert.Equal("Body_Arial", fight.Child("label").Child("text").Attr("font"));
    }
}
