using System.Xml.Linq;
using Godot;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Ui;

/// <summary>
/// The layout toolkit lives in the engine's presentation (<c>Sadk.Presentation.Ui</c>): a screen of the main menu or of a mod
/// builds its widgets from the original's layout XML with it, without the base game's client. The widgets themselves are Godot
/// nodes, which need the engine running (the Godot runs build them); this checks what precedes the nodes: the builder over its
/// templates, the elements with their templates, places, texts, pictures and the default tip popup.
/// </summary>
public sealed class LayoutToolkitTests
{
    const string Templates = """
        <templates>
          <t_button controltype="button" mapping="0 0 64 32" mapping_cursorover="0 32 64 32">
            <shape texture="ui_test" />
            <deployment size="64 32" />
            <text font="Subline_Garamond" color="1 1 1 1" />
          </t_button>
          <tipDefault border="6 4" minsize="40 20">
            <picture><shape texture="ui_ingame5" mapping="0 0 32 32" border="8" /><textblock font="Subline_Garamond"><deployment offset="-3 -3" /></textblock></picture>
          </tipDefault>
        </templates>
        """;

    const string Layout = """
        <menu>
          <panel controltype="container">
            <deployment size="300 200" alignx="center" aligny="bottom" offset="0 -10" />
            <title controltype="label"><deployment pos="10 8" /><text content="!Title" /></title>
            <ok controltype="button" template="t_button"><deployment alignx="right" aligny="bottom" offset="-4 -4" /><text content="!Ok" /><tip description="!OkTip" /></ok>
          </panel>
        </menu>
        """;

    [Fact]
    public void TheToolkitNeedsNoClient()
    {
        var presentation = typeof(UiTheme).Assembly;
        foreach (var t in new[] { typeof(UiBuilder), typeof(UiElement), typeof(UiTemplates), typeof(UiLayout), typeof(UiTips),
                     typeof(UiTipPopup), typeof(UiButton), typeof(UiCombo), typeof(UiList), typeof(UiSliderEx), typeof(UiRichTip) })
            Assert.Same(presentation, t.Assembly);
        var references = presentation.GetReferencedAssemblies().Select(a => a.Name).ToArray();
        Assert.DoesNotContain("Sadk.Client", references);
        Assert.DoesNotContain("Sadk.Simulation", references);
        Assert.DoesNotContain("Sadk.MainMenu", references);
    }

    [Fact]
    public void ASmallLayoutResolvesThroughTheBuilder()
    {
        var ui = new UiBuilder(XDocument.Parse(Templates), _ => null);
        var panel = ui.Templates.Element(XDocument.Parse(Layout).Root!.Element("panel")!);
        Assert.Equal("container", panel.ControlType);
        var rect = panel.Rect(ui.Screen, ui.Screen);
        Assert.Equal(new Rect2((1024 - 300) / 2f, 768 - 200 - 10, 300, 200), rect);

        var created = panel.Created().ToArray();
        Assert.Equal(new[] { "title", "ok" }, created.Select(c => c.Name));
        var title = created[0].Text(label: true)!;
        Assert.Equal(("!Title", UiElement.LabelFont, "left"), (title.Content, title.Font, title.Align));

        // the button over its template: kind, place against the panel, pictures, text and tip
        var ok = created[1];
        Assert.Equal("button", ok.ControlType);
        Assert.Equal(new Rect2(300 - 64 - 4, 200 - 32 - 4, 64, 32), ok.Rect(rect.Size, ui.Screen));
        Assert.Equal(new UiPicture("game/gfx/ui_test.dds", new Rect2(0, 32, 64, 32)),
            UiLayout.Region(ok.Child("shape").Attr("texture"), ok.Attr("mapping_cursorover")));
        Assert.Equal(("!Ok", "Subline_Garamond"), (ok.Text()!.Content, ok.Text()!.Font));
        Assert.Equal("!OkTip", ok.Tip);

        // the builder's own default tip popup (no global one)
        Assert.NotNull(ui.TipLayout);
        Assert.Equal(new Vector2(6, 4), ui.TipLayout!.Border);
        Assert.Equal(new Vector2(-3, -3), ui.TipLayout.TextOffset);
        Assert.Null(new UiBuilder(null, _ => null).TipLayout);
    }

    [Fact]
    public void AStyleTwelveButtonShowsOnlyItsOwnMappingsNeverTheShapes()
    {
        var t = new UiTemplates(XDocument.Parse(Templates));
        UiButtonMappings Of(string xml) => UiButtonMappings.Of(t.Element(XElement.Parse(xml)));

        // Button::LoadFromXml S 004afed0 copies mapping into every state, UpdateMapping S 004af080 puts it over the shape's
        var full = Of("""<b mapping="1 1 8 8" mapping_cursorover="2 2 8 8"><shape texture="ui_test" mapping="9 9 8 8" /></b>""");
        Assert.Equal(new UiButtonMappings("1 1 8 8", "2 2 8 8", "1 1 8 8", "1 1 8 8", true), full);
        // no mapping: every state without its own shows the zero rectangle (the quest log's rows), never the shape's
        var row = Of("""<b mapping_cursorover="32 784 16 26" mapping_marked="353 937 382 26"><shape texture="ui_menus" mapping="10 10 11 11" /></b>""");
        Assert.Equal(new UiButtonMappings(UiButtonMappings.Zero, "32 784 16 26", UiButtonMappings.Zero, "353 937 382 26", true), row);
        // the original reads no mapping_pressed: the press shows mapping_cursoroverandpressed, else mapping
        Assert.Equal("1 1 8 8", Of("""<b type="12" mapping="1 1 8 8" mapping_pressed="3 3 8 8" />""").Pressed);
        Assert.Equal("4 4 8 8", Of("""<b mapping="1 1 8 8" mapping_cursoroverandpressed="4 4 8 8" />""").Pressed);
        // a template's mapping counts as the button's own (the global button template carries one)
        Assert.Equal("0 0 64 32", Of("""<b template="t_button"><shape mapping="5 5 5 5" /></b>""").Normal);
        // a numbered style keeps the layout's pictures and its marked one only while idle
        var numbered = Of("""<b type="3" mapping_cursorover="2 2 8 8"><shape texture="ui_test" mapping="9 9 8 8" /></b>""");
        Assert.Equal(new UiButtonMappings("9 9 8 8", "2 2 8 8", "2 2 8 8", null, false), numbered);
        // the zero rectangle is the texture's corner texel
        Assert.Equal(new Rect2(0, 0, 1, 1), UiLayout.Region("ui_menus", UiButtonMappings.Zero)!.Region);
    }

    [Fact]
    public void TheLayoutPrimitivesReadTheAttributes()
    {
        Assert.Equal(new[] { 1f, 2.5f, 3f }, UiLayout.Numbers(" 1\t2.5 x\n3 "));
        Assert.Equal(new Vector2(24, 6), UiLayout.Pair("24 6"));
        Assert.Null(UiLayout.Pair("24"));
        Assert.Equal(new Color(1, 0.5f, 0, 1), UiLayout.Colour("1 0.5 0 1"));
        Assert.Equal(GaramondRole.Chapter, UiLayout.Font("Chapter_Garamond"));
        Assert.Equal("game/gfx/techtree_bavaria.dds", UiLayout.TexturePath("techtree_bavaria.dds"));
        Assert.Null(UiLayout.Region("ui_test", "0 0 0 10"));
    }
}
