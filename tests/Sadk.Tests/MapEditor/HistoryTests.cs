using Core.Game.Map;
using Sadk.Engine.Simulation;
using Core.MapEditor;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The editor's history (map-editor.md §5, <see cref="EditHistory"/>): the world's edits and the other steps
/// (<see cref="IHistoryStep"/>: the environment, a resize) in one order, undone and made again in turn, counted against the
/// memory limit.
/// </summary>
public sealed class HistoryTests
{
    sealed class Step(string name, List<string> log) : IHistoryStep
    {
        public string Name => name;
        public long Bytes => 100;
        public void Undo() => log.Add("undo " + name);
        public void Redo() => log.Add("redo " + name);
    }

    [Fact]
    public void StepsAndEditsAreUndoneInTheirOrder()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = s.World.System<MapSystem>();
        var v = new FinePos(40, 40);
        int height = map.HeightAt(v);
        var log = new List<string>();

        s.History.Add(new Step("first", log));
        s.Edit.Begin("raise");
        s.Edit.SetHeight(v, height + 500);
        s.History.Add(s.Edit.End());
        s.History.Add(new Step("last", log));
        Assert.True(s.History.Unsaved);
        Assert.Equal("last", s.History.UndoName);

        Assert.Equal("last", s.History.UndoEntry()?.Name);
        var edit = s.History.UndoEntry();
        Assert.NotNull(edit?.Record);
        Assert.Equal(height, map.HeightAt(v));
        Assert.Null(s.History.UndoEntry()?.Record);
        Assert.Equal(["undo last", "undo first"], log);
        Assert.False(s.History.CanUndo);

        Assert.Equal("first", s.History.RedoEntry()?.Name);
        Assert.NotNull(s.History.RedoEntry()?.Record);
        Assert.Equal(height + 500, map.HeightAt(v));
        Assert.Equal("last", s.History.RedoEntry()?.Step?.Name);
        Assert.Equal(["undo last", "undo first", "redo first", "redo last"], log);

        // a new step drops what could be redone, and the steps count against the limit
        s.History.UndoEntry();
        s.History.Add(new Step("new", log));
        Assert.False(s.History.CanRedo);
        s.History.Limit = 150;
        s.History.Add(new Step("newest", log));
        Assert.Equal(100, s.History.Bytes);
        Assert.Equal("newest", s.History.UndoName);
    }

    /// <summary>
    /// A step made while an edit of the world is open (a Mirror's zones) joins that edit's entry: one Undo takes both back, in the
    /// reverse order, and one Redo makes both again.
    /// </summary>
    [Fact]
    public void AStepMadeInsideAnEditJoinsIt()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = s.World.System<MapSystem>();
        var v = new FinePos(40, 40);
        int height = map.HeightAt(v);
        var log = new List<string>();

        s.Edit.Begin("mirror");
        s.Edit.SetHeight(v, height + 500);
        s.History.Add(new Step("zones", log));
        s.History.Add(new Step("more zones", log));
        Assert.False(s.History.CanUndo);
        s.History.Add(s.Edit.End());
        Assert.Equal("mirror", s.History.UndoName);

        var undone = s.History.UndoEntry();
        Assert.NotNull(undone?.Record);
        Assert.NotNull(undone?.Step);
        Assert.Equal(height, map.HeightAt(v));
        Assert.Equal(["undo more zones", "undo zones"], log);
        Assert.False(s.History.CanUndo);
        s.History.RedoEntry();
        Assert.Equal(height + 500, map.HeightAt(v));
        Assert.Equal(["undo more zones", "undo zones", "redo zones", "redo more zones"], log);

        // an edit that changed nothing in the world keeps its joined step alone
        s.Edit.Begin("zones only");
        s.History.Add(new Step("alone", log));
        s.History.Add(s.Edit.End());
        Assert.Null(s.History.UndoEntry()?.Record);
        Assert.Equal("undo alone", log[^1]);
    }
}
