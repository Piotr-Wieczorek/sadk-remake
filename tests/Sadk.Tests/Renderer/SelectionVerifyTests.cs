using System.Xml.Linq;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Selection;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// Settled facts of the selection interface checked against the original's code: the running sacrifice box's progress bar
/// under its time label (S 006369e0), the icon lookup's exact names (XmlDoc::FindChild S 006e7980), the action button's state
/// picture order (Button::UpdateMapping S 004af080), the sacrifice button's second fan (S 0062f4e0).
/// </summary>
public sealed class SelectionVerifyTests
{
    [Fact]
    public void RunningSacrificeProgressLiesUnderTheTimeLabel()
    {
        var members = BaseSelection.Box(SelectionKind.SacrificeRunning).Members;
        Assert.Equal("time", members.Single(m => m.Name == "progress").Parent);
        Assert.Null(members.Single(m => m.Name == "time").Parent);
        Assert.Equal("contSacrifice", members.Single(m => m.Name == "sacrifice").Parent);
        Assert.Equal("contGoods", members.Single(m => m.Name == "goods").Parent);
    }

    [Fact]
    public void IconNamesAreLookedUpExactly()
    {
        var doc = XDocument.Parse("""
            <IconConfig>
              <Goods><Food_Salt_Scots texture="ui_goods" pos="0 0" size="32 32"/></Goods>
              <Sacrifices><Rain_Dance texture="ui_buffs" pos="4 4" size="41 41"/></Sacrifices>
            </IconConfig>
            """);
        var icons = Core.Game.Rendering.Panels.IconConfig.Read(doc).Goods;
        Assert.NotNull(icons.Of("Food Salt Scots"));
        Assert.Null(icons.Of("food salt scots"));
        Assert.NotNull(icons.OfSacrifice("Rain Dance"));
        Assert.Null(icons.OfSacrifice("RAIN DANCE"));
    }

    [Fact]
    public void ActionButtonStatePictureIsMarkedThenPressedThenHoveredThenNormal()
    {
        var p = new UiPicture("t", new Rect2(530, 284, 44, 45));
        var layout = new ActionPanelLayout(Vector2.Zero, null, Array.Empty<Vector2>(), Vector2.Zero, "", Vector2.Zero, Vector2.Zero, Vector2.Zero,
            null, null, Vector2.Zero, new Dictionary<string, string>())
        {
            Marked = p,
            CursorOverAndPressed = p with { Region = new Rect2(530, 332, 44, 45) },
            CursorOver = null,
            Normal = null,
        };
        Assert.Same(layout.Marked, ActionPanelRules.StatePicture(layout, marked: true, pressed: true, hovered: true));
        Assert.Same(layout.CursorOverAndPressed, ActionPanelRules.StatePicture(layout, marked: false, pressed: true, hovered: true));
        // the shipped cursor-over and normal mappings are 0 × 0: nothing over the icon
        Assert.Null(ActionPanelRules.StatePicture(layout, marked: false, pressed: false, hovered: true));
        Assert.Null(ActionPanelRules.StatePicture(layout, marked: false, pressed: false, hovered: false));
    }

    [Fact]
    public void TheCoolDownFanNeedsAnEnabledHierarchy()
    {
        var look = new SacrificeButtonLook(null!, "x", true, false, null, null, false) { Cooldown = 0.25f, Running = 0.75f };
        Assert.Equal((0.25f, false), look.FanFor(true));
        // a disabled button or ancestor falls through to the running sacrifice, reversed
        Assert.Equal((0.75f, true), look.FanFor(false));
        // the research fan leaves the other one hidden
        Assert.Equal(((float?)null, false), (look with { ResearchFan = 0.5f }).FanFor(true));
    }
}
