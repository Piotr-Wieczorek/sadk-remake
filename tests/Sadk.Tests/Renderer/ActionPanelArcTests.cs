using System.Xml.Linq;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The action panel with any number of buttons (idea 4): up to the layout's four the original's places and strips
/// (<c>LayoutVisibleButtons</c> S 005f0df0, jump table S 005f0ef0), past them the remake's grown half circle
/// (<see cref="ActionPanelRules.Geometry"/>), whose rule gives the original's four places on the shipped arc; a mod's actions past
/// the four are on the buttons, pressed by index (<see cref="MenuSelection.SetKind"/>); a sacrifice's icon: its own, the
/// original's by name, else its first cost good's (<see cref="SacrificeIcons"/>). The registries are process-wide, so the
/// tests that register run alone (the harmony collection).
/// </summary>
public sealed class ActionPanelArcTests
{
    static readonly Vector2 ButtonSize = new(44, 45);

    // the shipped <actionbuttonpanel> (menuingame.xml: 96 × 131, btAction1..4 at 4 21, 4 68, 46 0, 46 89)
    static ActionPanelLayout Shipped() => new(new Vector2(96, 131), new UiPicture("game/gfx/ui_ingame3.dds", new Rect2(0, 496, 96, 131)),
        new[] { new Vector2(4, 21), new Vector2(4, 68), new Vector2(46, 0), new Vector2(46, 89) }, ButtonSize, "game/gfx/ui_ingame.dds",
        new Vector2(576, 288), ButtonSize, new Vector2(48, 48), null, null, Vector2.Zero, new Dictionary<string, string>());

    [Fact]
    public void TheLayoutsFourButtonsLieOnOneHalfCircleThatTheArcRuleReproduces()
    {
        var layout = Shipped();
        var arc = ActionPanelRules.Arc(layout)!;
        Assert.Equal(64, arc.Centre.X, 3);
        Assert.Equal(67, arc.Centre.Y, 3);
        Assert.Equal(44.68f, arc.Radius, 2);
        Assert.Equal(190.3f, arc.Span * 180 / MathF.PI, 1);
        Assert.Equal(46.96f, arc.Chord, 2);
        Assert.True(arc.FirstPastMiddle);
        // the rule's four places are the layout's: 1 and 2 by the middle (1 above), 3 at the top, 4 at the bottom
        var (places, radius) = ActionPanelRules.ArcPlaces(arc, 4);
        Assert.Equal(arc.Radius, radius, 3);
        for (int i = 0; i < 4; i++)
        {
            var at = arc.Centre + places[i] - ButtonSize / 2;
            Assert.Equal(layout.ButtonPos[i].X, at.X, 0.05f);
            Assert.Equal(layout.ButtonPos[i].Y, at.Y, 0.05f);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void UpToFourButtonsKeepTheLayoutsPanel(int buttons)
    {
        var layout = Shipped();
        var g = ActionPanelRules.Geometry(layout, buttons);
        Assert.False(g.Generated);
        Assert.Equal(layout.Size, g.Size);
        Assert.Equal(layout.ButtonPos, g.ButtonPos);
        Assert.Equal(layout.Size / 2, g.Anchor);
        // the original's strip and smart cursor (PositionAtCursor S 005f0880)
        Assert.Equal(new Vector2(26, 90.5f), ActionPanelRules.WarpTarget(g, ButtonSize, 1, smartCursor: true));
        Assert.Null(ActionPanelRules.WarpTarget(g, ButtonSize, 4, smartCursor: true));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(30)]
    public void MoreButtonsGrowTheHalfCircleKeepingTheirDistance(int buttons)
    {
        var layout = Shipped();
        var arc = ActionPanelRules.Arc(layout)!;
        var g = ActionPanelRules.Geometry(layout, buttons);
        Assert.True(g.Generated);
        Assert.Equal(buttons, g.ButtonPos.Length);
        var centres = g.ButtonPos.Select(p => p + ButtonSize / 2).ToArray();
        float radius = g.Arc!.Radius;
        float expected = Math.Max(arc.Radius, arc.Chord / (2 * MathF.Sin(arc.Span / (2 * (buttons - 1)))));
        Assert.Equal(expected, radius, 2);
        Assert.All(centres, c => Assert.Equal(radius, (c - g.Arc.Centre).Length(), 2));
        // neighbours on the circle stand at least the layout's distance apart, none closer
        var byAngle = centres.OrderBy(c => Angle(c - g.Arc.Centre, arc.Start)).ToArray();
        for (int i = 0; i + 1 < byAngle.Length; i++) Assert.True((byAngle[i + 1] - byAngle[i]).Length() >= arc.Chord - 0.05f);
        // button 1 by the middle of the span (the arc opens to the right: the middle is the leftmost place)
        float step = arc.Span / (buttons - 1);
        Assert.True(Math.Abs(Angle(centres[0] - g.Arc.Centre, arc.Start) - arc.Span / 2) <= step / 2 + 1e-3f);
        // every button inside the panel; the cursor keeps the layout's place relative to the circle's centre
        Assert.All(g.ButtonPos, p => Assert.True(p.X >= 0 && p.Y >= 0 && p.X + ButtonSize.X <= g.Size.X && p.Y + ButtonSize.Y <= g.Size.Y));
        Assert.Equal(-16, (g.Anchor - g.Arc.Centre).X, 0.01f);
        Assert.Equal(-1.5f, (g.Anchor - g.Arc.Centre).Y, 0.01f);
        Assert.NotNull(ActionPanelRules.WarpTarget(g, ButtonSize, buttons - 1, smartCursor: true));
    }

    static float Angle(Vector2 v, float from)
    {
        float a = MathF.Atan2(v.Y, v.X) - from;
        while (a < 0) a += MathF.Tau;
        return a;
    }

    sealed class EmptyPart : InfoBoxPart { }

    [Fact]
    public void AModsActionsPastTheFourAreOnTheButtons()
    {
        const string box = "test.manyActions";
        var ran = new List<string>();
        SelectionAction Act(string name) => new(name) { Run = _ => ran.Add(name) };
        using var own = new TestScope();
        using var registered = TestRegistrar.To.Register<IInfoBox>(InfoBoxes.Registry, box, new InfoBox(box, null, () => new EmptyPart())
        {
            // a gap among the box's own: SetSelectionKind fills the buttons without gaps
            ActionsOf = _ => new[] { "test.a", null, "test.b", null },
        });
        // a scope of the test's own over the current one, gone with the test
        using var scope = Sadk.Engine.Mods.RegistrySet.Current.OpenScope("test");
        using var used = Sadk.Engine.Mods.RegistrySet.Use(scope);
        var to = scope.For("test");
        SelectionActions.Add(to, Act("test.a"));
        SelectionActions.Add(to, Act("test.b"));
        SelectionActions.Add(scope.For("test.more"), Act("test.c"), box);
        SelectionActions.Add(scope.For("test.more"), Act("test.d"), box);
        SelectionActions.Add(scope.For("test.more"), Act("test.e"), box);
        var s = new MenuSelection(() => null!, 0, _ => 0, _ => true);
        s.SetKind(box, refreshPanel: false);
        Assert.Equal(new[] { "test.a", "test.b", "test.c", "test.d", "test.e" }, s.Actions);
        Assert.Equal("test.e", s.Press(4));
        Assert.Equal(new[] { "test.e" }, ran);
        Assert.Null(s.Press(5));
        // taken away: the box's own on the original's four buttons, padded
        scope.RemoveOwner("test.more");
        s.SetKind(box, refreshPanel: false);
        Assert.Equal(new[] { "test.a", "test.b", null, null }, s.Actions);
        s.Reset();
        Assert.Equal(new string?[] { null, null, null, null }, s.Actions);
    }

    [Fact]
    public void ASacrificesIconIsItsOwnThenTheOriginalsThenItsFirstCostGoods()
    {
        var own = new SacrificeDef { Name = "Rain Dance", IconTexture = "ui_buffs", IconRegion = "400 180 40 40" };
        Assert.Equal(new UiPicture("game/gfx/ui_buffs.dds", new Rect2(400, 180, 40, 40)), SacrificeIcons.Own(own));
        Assert.Equal("game/gfx/mymod_icon.png", SacrificeIcons.Own(new SacrificeDef { IconTexture = "mymod_icon.png", IconRegion = "0 0 64 64" })!.Texture);
        Assert.Null(SacrificeIcons.Own(new SacrificeDef { IconTexture = "ui_buffs", IconRegion = "400 180" }));
        Assert.Null(SacrificeIcons.Own(new SacrificeDef()));
        if (!MatchKit.Available || !MatchKit.Registry.TryGet(BaseKinds.Good, "hammer", out var hammer)) return;
        string goodName = ((GoodDef)hammer.Definition).Name.Replace(' ', '_');
        var icons = Core.Game.Rendering.Panels.IconConfig.Read(XDocument.Parse($"""
            <IconConfig>
              <Goods><{goodName} texture="ui_goods" pos="8 8" size="32 32"/></Goods>
              <Sacrifices><Rain_Dance texture="ui_buffs" pos="4 4" size="40 40"/></Sacrifices>
            </IconConfig>
            """)).Goods;
        // the own icon before the original's of its name
        Assert.Equal(new Rect2(400, 180, 40, 40), SacrificeIcons.Of(own, icons)!.Region);
        // the original's by name
        Assert.Equal(new Rect2(4, 4, 40, 40), SacrificeIcons.Of(new SacrificeDef { Name = "Rain Dance" }, icons)!.Region);
        // a mod's sacrifice without an icon: its first cost good's
        var modded = new SacrificeDef { Name = "mymod.wave" };
        modded.Costs.AddAmount(Ref<GoodDef>.To(hammer), 6);
        Assert.Equal(new Rect2(8, 8, 32, 32), SacrificeIcons.Of(modded, icons)!.Region);
        Assert.Null(SacrificeIcons.Of(new SacrificeDef { Name = "mymod.nothing" }, icons));
    }
}
