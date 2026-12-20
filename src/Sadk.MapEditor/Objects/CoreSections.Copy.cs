using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Objects;

// What core.mapeditor's sections of the cells and vertices copy (docs/remake/map-editor.md §4.3, Copy; MapCopy). The paste's passes
// keep the original's order of a cell's objects (MapEditor_PasteCell S 00601300) with the remake's additions: the patterns first,
// then the buildings, ships and chests (BuildingSection), then cell by cell the deposit, the first animal, the ground resource, the
// ambient sound and the animal cave, then vertex by vertex the doodads.

static class CopyRules
{
    /// <summary>The pass of the patterns.</summary>
    public const int Patterns = 100;

    /// <summary>The pass of the cells' objects, cell by cell.</summary>
    public const int CellObjects = 300;

    /// <summary>The pass of the doodads, vertex by vertex.</summary>
    public const int Doodads = 400;

    // a type of an id the options take; an id the registry does not know is not one of a type left out
    public static bool TakesId(CopyPaste paste, string kind, int id) =>
        paste.Registry is not { } r || !r.TryGetById(kind, id, out var e) || paste.Options.Takes(e);

    // Replace takes what has no type; a mirror's part only what is of a type taken
    public static bool Taken(CopyClear clear, RegistryEntry? type) =>
        clear.Whole ? type is not null && clear.Options.Takes(type) : type is null || clear.Options.Takes(type);
}

public sealed partial class TextureSection
{
    public override string? CopyText => "!core.mapeditor.copy.patterns";

    public override PasteOrder PasteOrder => new(CopyRules.Patterns);

    /// <summary>
    /// A cell's pattern (by id when the registry lacks it, <see cref="CopyKeys"/>).
    /// </summary>
    public override void Capture(CopyCapture capture)
    {
        var map = capture.World.System<MapSystem>();
        foreach (var (cell, x, y) in capture.Cells)
            if (map.PatternAt(cell) is var p && p != -1) capture.Add(new CopyObject(x, y, CopyKeys.OfId(capture.Registry, Kind, p)));
    }

    public override bool Put(CopyPaste paste, CopyObject o)
    {
        if (paste.CellOf(o) is not { } cell || CopyKeys.Id(paste.Registry, Kind, o.Key) is not { } id) return false;
        if (paste.Edit.Map.PatternAt(cell) == id || !CopyRules.TakesId(paste, Kind, id)) return false;
        paste.Edit.SetPattern(cell, id);
        return true;
    }
}

public sealed partial class DepositSection
{
    public override string? CopyText => "!core.mapeditor.copy.deposits";

    public override PasteOrder PasteOrder => new(CopyRules.CellObjects, 1);

    public override void Capture(CopyCapture capture)
    {
        var resources = capture.World.System<ResourceSystem>();
        foreach (var (cell, x, y) in capture.Cells)
            if (resources.DepositAt(cell) is { Type.Key: { } key } d) capture.Add(new CopyObject(x, y, key) { Direction = d.Direction });
    }

    public override bool Put(CopyPaste paste, CopyObject o)
    {
        var edit = paste.Edit;
        if (paste.CellOf(o) is not { } cell || CopyKeys.Entry(paste.Registry, Kind, o.Key) is not { } deposit || !paste.Options.Takes(deposit)) return false;
        if (edit.World.System<ResourceSystem>().DepositAt(cell) is not null || !edit.CanPlaceDeposit(cell, deposit)) return false;
        edit.Turn(edit.AddDeposit(deposit, cell), paste.Turn.Of(o.Direction));
        return true;
    }

    public override int Clear(CopyClear clear)
    {
        int n = 0;
        var resources = clear.Edit.World.System<ResourceSystem>();
        foreach (var cell in clear.Cells)
            if (resources.DepositAt(cell) is { } d && CopyRules.Taken(clear, d.Type) && clear.Edit.Remove(d.Id)) n++;
        return n;
    }
}

public sealed partial class AnimalSection
{
    public override string? CopyText => "!core.mapeditor.copy.animals";

    public override PasteOrder PasteOrder => new(CopyRules.CellObjects, 2);

    /// <summary>
    /// A cell's first animal.
    /// </summary>
    public override void Capture(CopyCapture capture)
    {
        var resources = capture.World.System<ResourceSystem>();
        foreach (var (cell, x, y) in capture.Cells)
            if (resources.AnimalsAt(cell) is { Count: > 0 } a && a[0].Type?.Key is { } key) capture.Add(new CopyObject(x, y, key) { Direction = a[0].Direction });
    }

    public override bool Put(CopyPaste paste, CopyObject o)
    {
        var edit = paste.Edit;
        if (paste.CellOf(o) is not { } cell || CopyKeys.Entry(paste.Registry, Kind, o.Key) is not { } animal || !paste.Options.Takes(animal)) return false;
        if (edit.World.System<ResourceSystem>().AnimalsAt(cell).Count != 0 || !edit.Map.Grid.IsWalkable(MapGrid.Of(cell))) return false;
        edit.Turn(edit.AddAnimal(animal, cell), paste.Turn.Of(o.Direction));
        return true;
    }

    /// <summary>
    /// Replace takes the animals of a cell up to the first of a type left out; a mirror's part every animal of a type taken.
    /// </summary>
    public override int Clear(CopyClear clear)
    {
        int n = 0;
        var edit = clear.Edit;
        foreach (var cell in clear.Cells)
            if (clear.Whole)
            {
                foreach (var a in edit.World.System<ResourceSystem>().AnimalsAt(cell).ToList())
                    if (CopyRules.Taken(clear, a.Type) && edit.Remove(a.Id)) n++;
            }
            else
                while (edit.AnimalAt(cell) is { } a && CopyRules.Taken(clear, a.Type) && edit.Remove(a.Id)) n++;
        return n;
    }
}

public sealed partial class ResourceSection
{
    public override string? CopyText => "!core.mapeditor.copy.resources";

    public override PasteOrder PasteOrder => new(CopyRules.CellObjects, 3);

    /// <summary>
    /// A cell's ground resource with its amount (the good by id when the registry lacks it, <see cref="CopyKeys"/>).
    /// </summary>
    public override void Capture(CopyCapture capture)
    {
        var map = capture.World.System<MapSystem>();
        foreach (var (cell, x, y) in capture.Cells)
            if (map.ResourceAt(cell) is { Type: not -1 } r) capture.Add(new CopyObject(x, y, CopyKeys.OfId(capture.Registry, Kind, r.Type)) { Amount = r.Amount });
    }

    public override bool Put(CopyPaste paste, CopyObject o)
    {
        var map = paste.Edit.Map;
        if (paste.CellOf(o) is not { } cell || CopyKeys.Id(paste.Registry, Kind, o.Key) is not { } id) return false;
        var r = new CellResource(o.Amount, id);
        if (map.ResourceAt(cell) == r || !CopyRules.TakesId(paste, Kind, id) || !map.CanHoldResourceAt(cell, id)) return false;
        paste.Edit.SetResource(cell, r);
        return true;
    }

    public override int Clear(CopyClear clear)
    {
        int n = 0;
        var map = clear.Edit.Map;
        foreach (var cell in clear.Cells)
            if (map.ResourceAt(cell) is { Type: not -1 } r
                && (clear.Registry is not { } registry || !registry.TryGetById(Kind, r.Type, out var good) || clear.Options.Takes(good)))
            {
                clear.Edit.SetResource(cell, CellResource.None);
                n++;
            }
        return n;
    }
}

public sealed partial class AmbientSection
{
    public override string? CopyText => "!core.mapeditor.copy.ambients";

    public override PasteOrder PasteOrder => new(CopyRules.CellObjects, 4);

    /// <summary>
    /// A cell's first ambient sound (<c>NLogic::Ambients::FindAt</c> S 00536590).
    /// </summary>
    public override void Capture(CopyCapture capture)
    {
        var ambients = capture.World.System<AmbientSystem>();
        if (capture.Registry is not { } registry) return;
        foreach (var (cell, x, y) in capture.Cells)
            if (ambients.FindAt(cell) is >= 0 and var i && registry.TryGetById(Kind, ambients.Ambients[i].Sound, out var sound))
                capture.Add(new CopyObject(x, y, sound.Key));
    }

    public override bool Put(CopyPaste paste, CopyObject o)
    {
        if (paste.CellOf(o) is not { } cell || CopyKeys.Entry(paste.Registry, Kind, o.Key) is not { } sound || !paste.Options.Takes(sound)) return false;
        if (!paste.Edit.CanPlaceAmbient(cell)) return false;
        paste.Edit.AddAmbient(sound.Id, cell);
        return true;
    }

    /// <summary>
    /// Replace takes a cell's first ambient sound; a mirror's part each of a type taken, up to the first that is not (sixteen at most).
    /// </summary>
    public override int Clear(CopyClear clear)
    {
        int n = 0;
        var ambients = clear.Edit.World.System<AmbientSystem>();
        var registry = clear.Registry;
        foreach (var cell in clear.Cells)
            if (clear.Whole)
                for (int guard = 0; guard < 16 && ambients.FindAt(cell) is var i and >= 0; guard++)
                {
                    if (registry is not null && registry.TryGetById(Kind, ambients.Ambients[i].Sound, out var sound) && !clear.Options.Takes(sound)) break;
                    if (clear.Edit.RemoveAmbientAt(cell)) n++;
                }
            else if (ambients.FindAt(cell) is >= 0 and var i
                     && (registry is null || !registry.TryGetById(Kind, ambients.Ambients[i].Sound, out var sound) || clear.Options.Takes(sound))
                     && clear.Edit.RemoveAmbientAt(cell))
                n++;
        return n;
    }
}

public sealed partial class SpawnSection
{
    /// <summary>
    /// The caves are copied (the remake's); the other spawn points are not.
    /// </summary>
    public override string? CopyText => animals ? "!core.mapeditor.copy.caves" : null;

    public override PasteOrder PasteOrder => new(CopyRules.CellObjects, 5);

    /// <summary>
    /// A cell's animal cave.
    /// </summary>
    public override void Capture(CopyCapture capture)
    {
        var spawns = capture.World.System<SpawnPointSystem>();
        foreach (var (cell, x, y) in capture.Cells)
            if (spawns.FindSpawnAt(cell) is { Type: { Definition: SpawnPointTypeDef { Type: SpawnType.Animal } } type } s)
                capture.Add(new CopyObject(x, y, type.Key) { Direction = s.Direction });
    }

    public override bool Put(CopyPaste paste, CopyObject o)
    {
        var edit = paste.Edit;
        if (paste.CellOf(o) is not { } cell || CopyKeys.Entry(paste.Registry, Kind, o.Key) is not { } cave || !paste.Options.Takes(cave)) return false;
        if (!edit.CanPlaceSpawn(cell) || edit.AddSpawn(cave, cell) is not { IsValid: true } made) return false;
        edit.Turn(made, paste.Turn.Of(o.Direction));
        return true;
    }

    public override int Clear(CopyClear clear)
    {
        int n = 0;
        var spawns = clear.Edit.World.System<SpawnPointSystem>();
        foreach (var cell in clear.Cells)
            if (spawns.FindSpawnAt(cell) is { Type: { Definition: SpawnPointTypeDef { Type: SpawnType.Animal } } cave } s
                && clear.Options.Takes(cave) && clear.Edit.Remove(s.Id))
                n++;
        return n;
    }
}

public sealed partial class DoodadSection
{
    // the two sections clear the doodads of a vertex together: the first doodad there for Replace, every one up to the first that
    // stays for a mirror's part
    const string ClearedKey = "core.mapeditor.doodads.cleared";

    sealed class Cleared;

    public override string? CopyText => blocking ? "!core.mapeditor.copy.blocking" : "!core.mapeditor.copy.doodads";

    public override PasteOrder PasteOrder => new(CopyRules.Doodads, blocking ? 1 : 0, ByVertex: true);

    /// <summary>
    /// The doodad at exactly a vertex (<c>FindDoodadAtFinePos</c>), when it is of the section's class.
    /// </summary>
    public override void Capture(CopyCapture capture)
    {
        var doodads = capture.World.System<DoodadSystem>();
        foreach (var (v, x, y) in capture.Vertices)
            if (doodads.FindAt(v) is { Type: { } type } d && type.Definition is DoodadDef { Blocking: true } == blocking)
                capture.Add(new CopyObject(x, y, type.Key) { Direction = d.Direction });
    }

    /// <summary>
    /// A doodad goes down by its own class's switch, where no doodad stands at exactly its vertex.
    /// </summary>
    public override bool Put(CopyPaste paste, CopyObject o)
    {
        var edit = paste.Edit;
        if (CopyKeys.Entry(paste.Registry, Kind, o.Key) is not { } doodad) return false;
        bool isBlocking = doodad.Definition is DoodadDef { Blocking: true };
        if (!paste.Options.Uses(isBlocking ? BlockingId : SectionId) || !paste.Options.Takes(doodad)) return false;
        if (paste.VertexOf(o) is not { } t || edit.World.System<DoodadSystem>().FindAt(t) is not null) return false;
        edit.Turn(edit.AddDoodad(doodad, t), paste.Turn.Of(o.Direction));
        return true;
    }

    public override int Clear(CopyClear clear)
    {
        var done = clear.Shared(ClearedKey, () => new List<Cleared>());
        if (done.Count > 0) return 0;
        done.Add(new Cleared());
        var o = clear.Options;
        var edit = clear.Edit;
        var doodads = edit.World.System<DoodadSystem>();
        bool On(RegistryEntry? type) => o.Uses(type?.Definition is DoodadDef { Blocking: true } ? BlockingId : SectionId);
        int n = 0;
        foreach (var v in clear.Vertices)
            if (clear.Whole)
                while (doodads.FindAt(v) is { Type: { } type } d && o.Takes(type) && On(type) && edit.Remove(d.Id)) n++;
            else if (edit.DoodadAt(v) is { } dd && On(dd.Type) && CopyRules.Taken(clear, dd.Type) && edit.Remove(dd.Id))
                n++;
        return n;
    }
}
