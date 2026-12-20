using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Objects;

// What the buildings, ships and chests copy (docs/remake/map-editor.md §6): each at its cell's place (a building by its anchor), put
// down after the patterns and before the deposits, which keep clear of them, each where its rule allows it and listed where it does
// not (PlacedPaste.LeftOut); with Replace their objects go after the cells' and vertices' objects.

static class PlacedCopy
{
    public const int Buildings = 200, Ships = 210, Chests = 220;

    // each object of the world on a copied cell, at every place its cell is kept at
    public static ILookup<MapPos, (int X, int Y)> Places(CopyCapture capture) =>
        capture.Cells.ToLookup(c => c.Cell, c => (c.X, c.Y));

    // a copy reads them only from a world made for editing
    public static bool Readable(CopyCapture capture) => capture.World.System<MapSystem>().IsForEditing;

    public static bool Refused(CopyPaste paste, string? refused, MapPos cell)
    {
        if (refused is null) return false;
        paste.Placed.LeftOut.Add((refused, cell));
        return true;
    }
}

public sealed partial class BuildingSection
{
    public override string? CopyText => "!core.mapeditor.objects.buildings";

    public override PasteOrder PasteOrder => new(PlacedCopy.Buildings);

    public override int ClearOrder => 900;

    public override int Count(EditorContext c) => c.Edit.Buildings.Count(b => b.Type is not null);

    public override void Capture(CopyCapture capture)
    {
        if (!PlacedCopy.Readable(capture)) return;
        var at = PlacedCopy.Places(capture);
        foreach (var b in capture.Edit.Buildings)
            if (b.Type is { } type)
                foreach (var (x, y) in at[b.Cell]) capture.Add(new CopyObject(x, y, type.Key) { Slot = b.Owner });
    }

    public override RegistryEntry? TypeOf(Registry registry, CopyObject o) => registry.TryGet(BaseKinds.Building, o.Key, out var e) ? e : null;

    /// <summary>
    /// The buildings that hold land go first, so the others find their player's.
    /// </summary>
    public override IEnumerable<CopyObject> PutOrder(CopyPaste paste, IReadOnlyList<CopyObject> objects) =>
        objects.OrderBy(o => paste.Registry is { } r && TypeOf(r, o)?.Definition is BuildingDef { Military.TerritoryBuilding: true } ? 0 : 1);

    /// <summary>
    /// A building stands with its cells and its flag on fixed sides of its anchor, so one that was turned or mirrored covers other
    /// cells than its picture would: it goes on the anchor, its own place or one beside it, whose cells match best and where it
    /// fits (<see cref="MapEditing.CheckBuilding"/>). When they are the same cells on copied heights the ground stays as it was
    /// copied, levelled already; else it is levelled anew. A building for a player of another tribe is that tribe's of the same
    /// name (<see cref="MapEditing.BuildingTypeFor"/>).
    /// <para>
    /// The original's paste (<c>MapEditor_PasteCell</c> S 00601300, <c>useBuilding</c>, read 2026-12-12) places the copied building of
    /// a cell without one through <c>PlaceBuilding</c>. [original-bug] S 00601300: it gives every building to player entry 0, asks
    /// no placement rule and pastes outside batch editing, so a building comes out as a site, on any ground.
    /// </para>
    /// </summary>
    public override bool Put(CopyPaste paste, CopyObject o)
    {
        if (!paste.Placed.Allowed || paste.Registry is not { } registry || TypeOf(registry, o) is not { } type || !paste.Options.Takes(type)
            || paste.CellOf(o) is not { } cell) return false;
        return !PlacedCopy.Refused(paste, PutBuilding(paste, o, type, cell), cell);
    }

    static string? PutBuilding(CopyPaste paste, CopyObject from, RegistryEntry type, MapPos cell)
    {
        var edit = paste.Edit;
        int slot = paste.OwnerAt(from.Slot, cell);
        if (edit.TribeOf(slot) is not { } tribe) return "!core.mapeditor.placed.left.notribe";
        if (MapEditing.BuildingTypeFor(tribe, type, edit.Map.PlacementClasses) is not { } own) return "!core.mapeditor.placed.left.tribe";
        int size = own.As<BuildingDef>().Size;
        // where the building's cells and its flag land; an offset on an even cell row, as every copy's centre is kept
        var anchor = HexGrid.CellOfVertex(new FinePos(from.X, from.Y));
        MapPos Landed(MapPos c) => HexGrid.CellOfVertex(paste.Target(c.SampleVertex.X + from.X - anchor.SampleVertex.X, c.SampleVertex.Y + from.Y - anchor.SampleVertex.Y));
        var classes = edit.Map.PlacementClasses;
        var cells = classes.Footprint(anchor, size).Select(Landed).ToHashSet();
        var flag = Landed(HexGrid.Step(anchor, 1));
        int Matching(MapPos at) => classes.Footprint(at, size).Count(cells.Contains) * 2 + (HexGrid.Step(at, 1) == flag ? 1 : 0);
        foreach (var at in HexGrid.Spiral(cell, 1).OrderByDescending(Matching).ThenBy(c => HexGrid.Distance(c, cell)))
        {
            if (edit.CheckBuilding(own, slot, at) != BuildingCheck.Ok) continue;
            bool same = paste.Options.Height == Shaping.HeightPaste.Copy && Matching(at) == cells.Count * 2 + 1;
            return edit.AddBuilding(own, slot, at, level: !same).IsValid ? null : "!core.mapeditor.placed.left.building";
        }
        return "!core.mapeditor.placed.left.building";
    }

    /// <summary>
    /// Replace takes a building with a cell among the cleared; a mirror's part one whose anchor lies in it.
    /// </summary>
    public override int Clear(CopyClear clear)
    {
        int n = 0;
        var edit = clear.Edit;
        foreach (var b in edit.Buildings.Where(b => clear.Whole ? clear.Holds(b.Cell) : b.FootprintCells.Any(clear.Holds)).ToList())
            if ((b.Type is null || clear.Options.Takes(b.Type)) && edit.Remove(b.Id)) n++;
        return n;
    }
}

public sealed partial class ShipSection
{
    public override string? CopyText => "!core.mapeditor.objects.ships";

    public override PasteOrder PasteOrder => new(PlacedCopy.Ships);

    public override int ClearOrder => 910;

    public override int Count(EditorContext c) => c.Edit.Ships.Count;

    public override void Capture(CopyCapture capture)
    {
        if (!PlacedCopy.Readable(capture)) return;
        var at = PlacedCopy.Places(capture);
        foreach (var s in capture.Edit.Ships)
            foreach (var (x, y) in at[s.Cell]) capture.Add(new CopyObject(x, y, EntryId) { Slot = s.Owner });
    }

    public override RegistryEntry? TypeOf(Registry registry, CopyObject o) => registry.TryGet(BaseKinds.Config, o.Key, out var e) ? e : null;

    public override bool Put(CopyPaste paste, CopyObject o)
    {
        if (!paste.Placed.Allowed || paste.Registry is not { } registry || TypeOf(registry, o) is not { } type || !paste.Options.Takes(type)
            || paste.CellOf(o) is not { } cell) return false;
        int slot = paste.OwnerAt(o.Slot, cell);
        bool made = paste.Edit.TribeOf(slot) is not null && paste.Edit.AddShip(paste.OwnerAt(o.Slot, cell), cell).IsValid;
        return !PlacedCopy.Refused(paste, made ? null : "!core.mapeditor.placed.left.ship", cell);
    }

    public override int Clear(CopyClear clear)
    {
        if (clear.Registry is { } registry && registry.TryGet(BaseKinds.Config, EntryId, out var e) && !clear.Options.Takes(e)) return 0;
        int n = 0;
        foreach (var s in clear.Edit.Ships.Where(s => clear.Holds(s.Cell)).ToList())
            if (clear.Edit.Remove(s.Id)) n++;
        return n;
    }
}

public sealed partial class ChestSection
{
    public override string? CopyText => "!core.mapeditor.objects.chests";

    public override PasteOrder PasteOrder => new(PlacedCopy.Chests);

    public override int ClearOrder => 920;

    public override int Count(EditorContext c) => c.Edit.Chests.Count;

    /// <summary>
    /// A chest with its good and amount.
    /// </summary>
    public override void Capture(CopyCapture capture)
    {
        if (!PlacedCopy.Readable(capture) || capture.Registry is not { } registry) return;
        var at = PlacedCopy.Places(capture);
        foreach (var c in capture.Edit.Chests)
            if (registry.TryGetById(BaseKinds.Good, c.GoodId, out var good))
                foreach (var (x, y) in at[c.Cell]) capture.Add(new CopyObject(x, y, good.Key) { Amount = c.GoodCount });
    }

    public override bool Put(CopyPaste paste, CopyObject o)
    {
        if (!paste.Placed.Allowed || paste.Registry is not { } registry || TypeOf(registry, o) is not { } good || !paste.Options.Takes(good)
            || paste.CellOf(o) is not { } cell) return false;
        return !PlacedCopy.Refused(paste, paste.Edit.AddChest(good, o.Amount, cell).IsValid ? null : "!core.mapeditor.placed.left.chest", cell);
    }

    public override int Clear(CopyClear clear)
    {
        int n = 0;
        var registry = clear.Registry;
        foreach (var c in clear.Edit.Chests.Where(c => clear.Holds(c.Cell)).ToList())
            if ((registry is null || !registry.TryGetById(BaseKinds.Good, c.GoodId, out var good) || clear.Options.Takes(good)) && clear.Edit.Remove(c.Id)) n++;
        return n;
    }
}
