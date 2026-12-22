using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A layout element read again (<see cref="UiTemplates.Element"/>, <see cref="UiElement.Child"/>, <see cref="UiElement.Then"/>,
/// <see cref="UiElement.Created"/>) is the one read before while its documents are unchanged, is read anew after a change to
/// its layout or to <c>templates.xml</c> and for other documents (a new mod set's), and the memo keeps no document alive (an
/// unloaded mod's layouts go with their mod).
/// </summary>
public sealed class LayoutMemoTests
{
    const string Templates = """
        <templates>
          <t_button controltype="button" mapping="0 0 64 32"><deployment size="64 32" /></t_button>
        </templates>
        """;

    const string Layout = """
        <menu>
          <panel controltype="container">
            <deployment size="300 200" />
            <title controltype="label" font="small"><deployment pos="10 8" /></title>
            <ok controltype="button" template="t_button"><deployment pos="4 4" /></ok>
          </panel>
          <shared><ok tooltip="shared" /></shared>
        </menu>
        """;

    [Fact]
    public void AnElementOfAnUnchangedLayoutIsTheOneReadBefore()
    {
        var t = new UiTemplates(XDocument.Parse(Templates));
        var layout = XDocument.Parse(Layout);
        var xml = layout.Root!.Element("panel")!;
        var panel = t.Element(xml);
        Assert.Same(panel, t.Element(xml));
        Assert.Same(panel.Child("ok"), t.Element(xml).Child("ok"));
        Assert.Same(panel.Created(), panel.Created());
        var shared = t.Element(layout.Root!.Element("shared")!).Child("ok");
        Assert.Same(shared.Then(panel.Child("ok")), shared.Then(panel.Child("ok")));
        var both = shared.Then(panel.Child("ok"));
        Assert.Equal(new[] { "ok", "t_button", "ok" }, both.Layers.Select(l => l.Name.LocalName));
        Assert.Equal("shared", both.Attr("tooltip"));
    }

    [Fact]
    public void AChangedLayoutIsReadAnew()
    {
        var t = new UiTemplates(XDocument.Parse(Templates));
        var layout = XDocument.Parse(Layout);
        var xml = layout.Root!.Element("panel")!;
        var panel = t.Element(xml);
        var title = panel.Child("title");
        var created = panel.Created();
        Assert.Equal("small", title.Attr("font"));

        // an attribute set in place (as code that edits a loaded layout does)
        xml.Element("title")!.SetAttributeValue("font", "big");
        var again = t.Element(xml);
        Assert.NotSame(panel, again);
        Assert.Equal("big", again.Child("title").Attr("font"));
        // the element read before reads anew as well: it serves nothing stale
        Assert.Equal("big", panel.Child("title").Attr("font"));
        Assert.NotSame(created, panel.Created());

        // a member removed, one added
        xml.Element("ok")!.Remove();
        xml.Add(new XElement("cancel", new XAttribute("controltype", "button")));
        var third = t.Element(xml);
        Assert.False(third.Child("ok").Exists);
        Assert.Equal(new[] { "title", "cancel" }, third.Created().Select(c => c.Name));
        Assert.Same(third, t.Element(xml));
    }

    [Fact]
    public void AChangedTemplatesFileIsReadAnew()
    {
        var templates = XDocument.Parse(Templates);
        var t = new UiTemplates(templates);
        var xml = XDocument.Parse(Layout).Root!.Element("panel")!;
        var ok = t.Element(xml).Child("ok");
        Assert.Equal("0 0 64 32", ok.Attr("mapping"));
        templates.Root!.Element("t_button")!.SetAttributeValue("mapping", "1 1 64 32");
        Assert.NotSame(ok, t.Element(xml).Child("ok"));
        Assert.Equal("1 1 64 32", t.Element(xml).Child("ok").Attr("mapping"));
    }

    [Fact]
    public void OtherDocumentsAndElementsOutsideADocumentAreReadAnew()
    {
        var t = new UiTemplates(XDocument.Parse(Templates));
        // the same layout parsed again: what a new mod set's merged documents are
        var first = t.Element(XDocument.Parse(Layout).Root!.Element("panel")!);
        var second = t.Element(XDocument.Parse(Layout).Root!.Element("panel")!);
        Assert.NotSame(first, second);
        // an element code made, in no document
        var made = new XElement("panel", new XElement("ok", new XAttribute("controltype", "button")));
        Assert.NotSame(t.Element(made), t.Element(made));
        Assert.NotSame(t.Element(made).Child("ok"), t.Element(made).Child("ok"));
        Assert.Equal(new[] { "ok" }, t.Element(made).Created().Select(c => c.Name));
    }

    [Fact]
    public void TheMemoKeepsNoLayoutDocumentAlive()
    {
        var t = new UiTemplates(XDocument.Parse(Templates));
        var gone = ReadAndDrop(t);
        for (int i = 0; i < 3 && gone.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.False(gone.IsAlive);
        GC.KeepAlive(t);
    }

    // a layout read in every way the memo keeps, then dropped (a mod's documents when the mod unloads)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference ReadAndDrop(UiTemplates t)
    {
        var layout = XDocument.Parse(Layout);
        var panel = t.Element(layout.Root!.Element("panel")!);
        _ = panel.Child("title").Then(panel.Child("ok"));
        _ = panel.Created().Count();
        return new WeakReference(layout);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("10 20")]
    [InlineData(" 1.5\t-2e3\n x 7 NaN 8 ")]
    [InlineData("1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21 22 23 24 25 26 27 28 29 30 31 32 33 34 35 36 37 38 39 40 41 42 43 44 45 46 47 48 49 50 51 52 53 54 55 56 57 58 59 60 61 62 63 64 65 66 67 68 69 70")]
    public void AnAttributesNumbersAreItsTokensThatAreNumbers(string text)
    {
        var split = text.Split(UiLayoutBlanks, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN)
            .Where(v => !float.IsNaN(v)).ToArray();
        Assert.Equal(split, UiLayout.Numbers(text));
        Assert.Empty(UiLayout.Numbers(null));
    }

    static readonly char[] UiLayoutBlanks = [' ', '\t', '\n', '\r'];
}
