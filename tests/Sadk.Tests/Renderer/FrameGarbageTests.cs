using System.Xml.Linq;
using Core.Game.Rendering.Goods;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Messages;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Renderer;

/// <summary>
/// What the interface asks every frame makes no garbage once it has run (docs/remake/performance.md "Garbage on the main
/// thread"): an element's place from its layout, the chat's line places, the quest lines at a new tick, the message list's
/// shown rows, the statistics curves, an item added to a flag's pile by a state. Each is called a few times first, then
/// counted over many calls on this thread.
/// </summary>
public sealed class FrameGarbageTests
{
    const int Calls = 1000;

    static long BytesOf(Action call)
    {
        for (int i = 0; i < 20; i++) call();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Calls; i++) call();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    const string Templates = """
        <templates>
          <t_button controltype="button" mapping="0 0 64 32"><shape texture="ui_test" /><deployment size="64 32" /></t_button>
        </templates>
        """;

    const string Layout = """
        <menu>
          <panel controltype="container">
            <deployment size="300 200" alignx="center" aligny="bottom" offset="0 -10" />
            <title controltype="label"><deployment pos="10 8" /></title>
            <ok controltype="button" template="t_button"><deployment alignx="right" aligny="bottom" offset="-4 -4" /></ok>
          </panel>
        </menu>
        """;

    [Fact]
    public void AnElementsPlaceFromItsLayoutMakesNoGarbage()
    {
        var ui = new UiBuilder(XDocument.Parse(Templates), _ => null);
        var panel = ui.Templates.Element(XDocument.Parse(Layout).Root!.Element("panel")!);
        var title = panel.Child("title");
        var ok = panel.Child("ok");
        var screen = ui.Screen;
        var parent = new Vector2(300, 200);
        Rect2 sum = default;
        Assert.Equal(0, BytesOf(() => sum = panel.Rect(screen, screen)));
        Assert.Equal(0, BytesOf(() => sum = title.Rect(parent, screen)));
        Assert.Equal(0, BytesOf(() => sum = ok.Rect(parent, screen)));
        // the places themselves (LayoutToolkitTests checks the same layout)
        Assert.Equal(new Rect2((1024 - 300) / 2f, 768 - 200 - 10, 300, 200), panel.Rect(screen, screen));
        Assert.Equal(new Rect2(10, 8, 0, 0).Position, title.Rect(parent, screen).Position);
        Assert.Equal(new Rect2(300 - 64 - 4, 200 - 32 - 4, 64, 32), ok.Rect(parent, screen));
    }

    [Fact]
    public void AnElementReadAgainFromAnUnchangedLayoutMakesNoGarbage()
    {
        // a box built again (an info box at every selection) reads its layout as the box before it did
        var ui = new UiBuilder(XDocument.Parse(Templates), _ => null);
        var xml = XDocument.Parse(Layout).Root!.Element("panel")!;
        var panel = ui.Templates.Element(xml);
        _ = panel.Created().Count();
        _ = panel.Child("title").Then(panel.Child("ok"));
        int layers = 0;
        Assert.Equal(0, BytesOf(() =>
        {
            var again = ui.Templates.Element(xml);
            layers += again.Child("ok").Layers.Count;
            layers += again.Child("title").Then(again.Child("ok")).Layers.Count;
            layers += again.Created() is UiElement[] { Length: var n } ? n : -1;
        }));
        Assert.Same(panel, ui.Templates.Element(xml));
    }

    [Fact]
    public void StatisticsCurvesReuseThePointBufferWithoutAllocating()
    {
        int[] players = [0, 2, 4, 6, 8];
        int[] inventory = [4, 2, 0];
        var buffer = new Vector2[players.Length];

        Assert.Equal(0, BytesOf(() =>
        {
            StatisticsCurves.FillPoints(players, 8, buffer);
            StatisticsCurves.FillPoints(inventory, 4, buffer.AsSpan(0, inventory.Length));
        }));
        Assert.Equal(new Vector2(1, 0), buffer[2]);
        Assert.Equal(new Vector2(1, 1), buffer[4]);
    }

    [Fact]
    public void TheChatsLinePlacesFillTheKeptList()
    {
        var shown = new List<(int Index, int Top)>();
        Assert.Equal(0, BytesOf(() =>
        {
            shown.Clear();
            ChatRules.Placement(shown, 10, 0, 30, 100, 12, 2);
        }));
        Assert.Equal(ChatRules.Placement(10, 0, 30, 100, 12, 2), shown);
    }

    [Fact]
    public void TheQuestLinesAtANewTickMakeNoGarbage()
    {
        var book = new QuestBook();
        for (int i = 1; i <= 6; i++)
            book.Note(new QuestChanged(i, 1, $"q{i}", false, false, MapPos.None, "", true, StartTick: 10 * i), 70);
        int now = 100, count = 0;
        Assert.Equal(0, BytesOf(() =>
        {
            book.Advance(++now);
            count += book.Lines().Count;
        }));
        Assert.Equal(new[] { "q1", "q2", "q3", "q4", "q5", "q6" }, book.Lines().Select(q => q.Id));
    }

    [Fact]
    public void TheMessageListsShownRowsAreMadeOncePerRefresh()
    {
        BaseSelection.Ensure();
        var store = new MessageStore();
        var list = new MessageListModel(store);
        for (int i = 0; i < 9; i++)
            store.Post(new MessagePosted(0, $"!m{i}", 1 + i % 8, new MapPos(i, i)) { Args = Array.Empty<string>() });
        list.Refresh();
        int rows = 0;
        Assert.Equal(0, BytesOf(() => rows += list.Shown.Count));
        Assert.Same(list.Shown, list.Shown);
        list.ScrollUp();
        Assert.Equal(new[] { "!m1", "!m2", "!m3", "!m4", "!m5", "!m6", "!m7" }, list.Shown.Select(m => m.Key));
    }

    [Fact]
    public void AnItemAddedByAStateMakesNoClosure()
    {
        var shape = new PileShape(new Vector3(0.2f, 0.2f, 0.2f), new Vector3[ItemPile.Slots], 0.5f);
        Func<PileShape, PileShape> same = static s => s;
        var pile = new ItemPile(Vector3.Zero, (x, z) => 0);
        long next = 0;
        Assert.Equal(0, BytesOf(() =>
        {
            // one item in and out again: the pile's own tables stay at their size
            long id = ++next;
            pile.Add(id, 1, same, shape);
            pile.Remove(id, 1, Transform3D.Identity);
            pile.ClearWritten();
        }));
    }
}
