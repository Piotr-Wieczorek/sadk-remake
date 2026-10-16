using System.Xml.Linq;
using Core.Game;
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

    [Fact]
    public void ConstructionShowsHammersAndTheGreenProgress()
    {
        var s = InfoMapRules.Building(new BuildingOverlayInput { Name = "Woodcutter", RemainingA = 0.5f, RemainingB = 0.2f });
        Assert.True(s.Hammers);
        Assert.Equal(OverlayBar.Green, s.Bar);
        Assert.Equal(0.65f, s.BarValue, 5);
        Assert.Equal("65%", s.Text);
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
}
