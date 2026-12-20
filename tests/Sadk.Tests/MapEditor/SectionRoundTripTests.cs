using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Mirror;
using Core.MapEditor.Objects;
using Core.MapEditor.Resize;
using Core.MapEditor.Shaping;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// A section of a mod's goes through the shaping tools as core.mapeditor's own do (docs/remake/map-editor.md §4.3, mods.md §14.5):
/// a test section that keeps marks on cells, beside the world, copies them (a kept copy's file too, with its own values),
/// clears them with Replace, is turned by Rotate, mirrored by Mirror and carried by Resize.
/// </summary>
public sealed class SectionRoundTripTests
{
    /// <summary>
    /// The test's section: a mark (a key and a tone) per cell, kept per world.
    /// </summary>
    sealed class MarkSection() : ObjectSection(Id, "marks", 5000)
    {
        public new const string Id = "test.marks";

        public static readonly ConditionalWeakTable<World, Dictionary<MapPos, (string Key, string Tone)>> Store = new();

        public static Dictionary<MapPos, (string Key, string Tone)> Of(World w) => Store.GetOrCreateValue(w);

        public override IEnumerable<ObjectEntry> Entries(EditorContext c) => [];

        public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace) => false;

        public override string? CopyText => "marks";

        public override PasteOrder PasteOrder => new(350);

        public override int Count(EditorContext c) => Of(c.Session.World).Count;

        public override void Capture(CopyCapture capture)
        {
            foreach (var (cell, x, y) in capture.Cells)
                if (Of(capture.World).TryGetValue(cell, out var m))
                    capture.Add(new CopyObject(x, y, m.Key) { Values = new Dictionary<string, string> { ["tone"] = m.Tone } });
        }

        public override bool Put(CopyPaste paste, CopyObject o)
        {
            if (paste.CellOf(o) is not { } cell) return false;
            Of(paste.Edit.World)[cell] = (o.Key, o.Values?.GetValueOrDefault("tone") ?? "");
            return true;
        }

        public override int Clear(CopyClear clear) => clear.Cells.Count(c => Of(clear.Edit.World).Remove(c));

        public override void Carry(MapCarry carry)
        {
            foreach (var (cell, m) in Of(carry.From.World))
                if (carry.Plan.CellToNew(cell) is var to && carry.Plan.InNew(to)) Of(carry.Edit.World)[to] = m;
        }
    }

    static (EditorSession Session, IDisposable Scope) Open()
    {
        var scope = new RegistrySet("test");
        var used = RegistrySet.Use(scope);
        new MapEditorMod().RegisterEntries(scope.For("core.mapeditor"));
        scope.For("testmod").Register(ObjectParts.Sections, new MarkSection());
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        return (s, new Both(used, scope));
    }

    sealed class Both(IDisposable a, IDisposable b) : IDisposable
    {
        public void Dispose()
        {
            a.Dispose();
            b.Dispose();
        }
    }

    [Fact]
    public void ACopyCarriesTheSectionAndItsKeptFileToo()
    {
        if (!MatchKit.Available) return;
        var (s, scope) = Open();
        using var _ = scope;
        var marks = MarkSection.Of(s.World);
        var (a, b) = (new MapPos(20, 20), new MapPos(60, 40));
        marks[a] = ("beacon", "7");
        marks[HexGrid.Step(b, 0)] = ("old", "1");
        var copy = MapCopy.Capture(s.World, WholeDisc.Instance, a.SampleVertex, 6);
        Assert.Equal("beacon", Assert.Single(copy.ObjectsOf(MarkSection.Id)).Key);
        Assert.Contains(ObjectParts.Sections.All(), x => x.Id == MarkSection.Id);
        var kept = MapCopy.FromXml(XElement.Parse(copy.ToXml().ToString()));
        Assert.Equal("7", Assert.Single(kept.ObjectsOf(MarkSection.Id)).Values!["tone"]);

        s.Edit.Begin("paste");
        kept.Paste(s.Edit, WholeDisc.Instance, b, new PasteOptions { Replace = true, Height = HeightPaste.Off });
        s.Edit.End();
        Assert.Equal(("beacon", "7"), marks[b]);
        Assert.False(marks.ContainsKey(HexGrid.Step(b, 0)));

        // the section switched off: nothing of it goes down
        var off = new PasteOptions { Height = HeightPaste.Off };
        off.Use(MarkSection.Id, false);
        var c = new MapPos(40, 60);
        s.Edit.Begin("paste");
        kept.Paste(s.Edit, WholeDisc.Instance, c, off);
        s.Edit.End();
        Assert.False(marks.ContainsKey(c));
    }

    [Fact]
    public void RotateMirrorAndResizeCarryTheSection()
    {
        if (!MatchKit.Available) return;
        var (s, scope) = Open();
        using var _ = scope;
        var map = s.Edit.Map;
        var marks = MarkSection.Of(s.World);

        // Rotate: a mark in the source triangle lands on each of the five other triangles
        var centre = new MapPos(map.Width / 2, map.Height / 2 & ~1);
        var turn = new MapTurn { Centre = centre.SampleVertex, Angle = 0.4, Size = Math.Min(map.Width, map.Height) * 0.8 };
        var at = HexGrid.Spiral(centre, 12).First(c => HexGrid.Distance(c, centre) == 10
            && turn.InSource(c.SampleVertex.X - centre.SampleVertex.X, c.SampleVertex.Y - centre.SampleVertex.Y));
        marks[at] = ("beacon", "3");
        s.Edit.Begin("rotate");
        turn.Apply(s.Edit, new PasteOptions { Height = HeightPaste.Off }, new PlacedPaste(), s.Cliffs);
        s.Edit.End();
        Assert.Equal(6, marks.Count(m => m.Value.Key == "beacon"));
        foreach (var (cell, _) in marks) Assert.Equal(10, HexGrid.Distance(cell, centre));

        // Mirror: the copy's part loses its own marks and gets the original part's, mirrored
        marks.Clear();
        var plan = new MirrorPlan(map.Width, map.Height, MirrorPreset.LeftRight);
        var (left, right) = (new MapPos(map.Width / 4, map.Height / 2), new MapPos(3 * map.Width / 4, map.Height / 2));
        marks[left] = ("left", "1");
        marks[right] = ("right", "2");
        s.Edit.Begin("mirror");
        MirrorApply.Run(s.Edit, plan.Make(map.VertexWidth, map.VertexHeight), new PasteOptions { Height = HeightPaste.Off }, new MirrorRows(), s.Cliffs);
        s.Edit.End();
        Assert.Equal(2, marks.Count);
        Assert.Single(marks.Values.Select(m => m.Key).Distinct());

        // Resize: placed freely, every mark moves with its cell
        var before = marks.ToDictionary();
        var grow = new ResizePlan(map.Width, map.Height, map.Width + 20, map.Height + 14) { OffsetX = 7, OffsetY = 5 };
        var outcome = MapResize.Run(s, grow, MatchKit.Catalog(), MatchKit.Registry);
        var moved = MarkSection.Of(outcome.Session.World);
        Assert.Equal(before.Count, moved.Count);
        foreach (var (cell, m) in before) Assert.Equal(m, moved[grow.CellToNew(cell)]);
    }
}
