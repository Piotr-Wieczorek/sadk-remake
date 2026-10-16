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
        Assert.True(HoverPicks.RayHitsBox(new Vector3(0, 10, 0), Vector3.Down, box));
        Assert.False(HoverPicks.RayHitsBox(new Vector3(0, 10, 0), Vector3.Up, box));
        Assert.False(HoverPicks.RayHitsBox(new Vector3(2, 10, 0), Vector3.Down, box));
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
}
