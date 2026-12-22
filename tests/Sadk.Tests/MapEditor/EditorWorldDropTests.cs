using Core.Game.Editing;
using Core.MapEditor;
using Core.MapEditor.Resize;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The map editor lets its worlds go (docs/remake/mod-api.md M4, <see cref="EditorWorldDrops"/>): a world is dropped once no
/// shown or put-aside session's line keeps it, a resize's two worlds stay while its step can undo or redo, and a step given up
/// by a new edit drops the world it alone held.
/// </summary>
public class EditorWorldDropTests
{
    static EditorSession Open(string name) => EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    [Fact]
    public void AWorldIsDroppedWhenNoShownOrPutAsideLineKeepsIt()
    {
        if (!MatchKit.Available) return;
        EditorSession? aside = null;
        var drops = new EditorWorldDrops(() => aside);
        var first = Open("MP_2P_steinfjord");
        drops.Hold(first);

        // a resize: the new session is put aside for the next view and shares the history; the old view closes
        var plan = new ResizePlan(first.Edit.Map.Width, first.Edit.Map.Height, first.Edit.Map.Width + 8, first.Edit.Map.Height + 8)
            { OffsetX = 4, OffsetY = 3 };
        var step = ResizeStep.Commit(first, MapResize.Run(first, plan, MatchKit.Catalog(), MatchKit.Registry), null, null, plan, null);
        var resized = step.After;
        aside = resized;
        drops.Let(first);
        Assert.False(first.World.Dropped);
        Assert.False(resized.World.Dropped);

        // the next view takes it; the resize undone: the old session put aside, the new one's view closes, both kept for redo
        drops.Hold(resized);
        aside = null;
        Assert.Same(step, resized.History.UndoEntry()?.Step);
        aside = first;
        drops.Let(resized);
        Assert.False(first.World.Dropped);
        Assert.False(resized.World.Dropped);

        // a new edit on the old map gives the redo up: the resized world is dropped, the shown one kept
        drops.Hold(first);
        aside = null;
        var v = new FinePos(60, 60);
        first.Edit.Begin("raise");
        first.Edit.SetHeight(v, first.Edit.Map.HeightAt(v) + 300);
        first.History.Add(first.Edit.End());
        Assert.True(resized.World.Dropped);
        Assert.False(first.World.Dropped);

        // the editor left with nothing put aside: the last world goes; a second release changes nothing
        drops.Let(first);
        Assert.True(first.World.Dropped);
        drops.Forget(first);
        Assert.True(first.World.Dropped);
    }

    [Fact]
    public void ASessionPutAsideIsKeptUntilItIsForgotten()
    {
        if (!MatchKit.Available) return;
        EditorSession? aside = null;
        var drops = new EditorWorldDrops(() => aside);
        var shown = Open("MP_2P_steinfjord");
        drops.Hold(shown);
        // test play: the shown session put aside while the match runs, then another map opened instead of coming back
        aside = shown;
        drops.Let(shown);
        Assert.False(shown.World.Dropped);
        aside = null;
        drops.Forget(shown);
        Assert.True(shown.World.Dropped);
    }
}
