using System.Globalization;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// A building, ship or chest of a copy (<see cref="MapCopy.Placed"/>): its layer (<see cref="PasteLayer.Buildings"/>,
/// <see cref="PasteLayer.Ships"/>, <see cref="PasteLayer.Chests"/>), its cell's sample vertex as the offset from the copy's centre, the
/// registry key of its type (a chest's: the good in it), the player slot it belongs to (−1: none) and a chest's amount.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct CopyPlaced(PasteLayer Layer, int X, int Y, string Key, int Slot = -1, int Amount = 0);

/// <summary>
/// How a paste puts the buildings, ships and chests of a copy down (<see cref="MapCopy.Placed"/>), and what it left out.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class PlacedPaste
{
    /// <summary>
    /// Off in the Original format, whose map file holds none of them.
    /// </summary>
    public bool Allowed { get; init; } = true;

    /// <summary>
    /// The player slot an object of a slot goes to, by the cell it lands on; null: <see cref="PasteOptions.Owner"/> decides.
    /// </summary>
    public Func<int, MapPos, int>? Owner { get; init; }

    /// <summary>
    /// What was left out: a text key (taking the cell's x and y) and the cell.
    /// </summary>
    public List<(string Text, MapPos Cell)> LeftOut { get; } = new();
}

/// <remarks>
/// The buildings, ships and chests of a copy (docs/remake/map-editor.md §6).
/// </remarks>
public sealed partial class MapCopy
{
    /// <summary>
    /// The copied buildings (by their anchor's cell), ships and chests, in the order they were placed on the map.
    /// </summary>
    public List<CopyPlaced> Placed { get; } = new();

    // the objects standing on the copied cells, each at every place its cell is kept at
    void CapturePlaced(World world, ILookup<MapPos, (int X, int Y)> places)
    {
        if (!world.System<MapSystem>().IsForEditing) return;
        var edit = new MapEditing(world);
        foreach (var b in edit.Buildings)
            if (b.Type is { } type)
                foreach (var (x, y) in places[b.Cell]) Placed.Add(new CopyPlaced(PasteLayer.Buildings, x, y, type.Key, b.Owner));
        foreach (var s in edit.Ships)
            foreach (var (x, y) in places[s.Cell]) Placed.Add(new CopyPlaced(PasteLayer.Ships, x, y, BaseKinds.ShipConfigKey, s.Owner));
        foreach (var c in edit.Chests)
            if (world.Registry is { } r && r.TryGetById(BaseKinds.Good, c.GoodId, out var good))
                foreach (var (x, y) in places[c.Cell]) Placed.Add(new CopyPlaced(PasteLayer.Chests, x, y, good.Key, -1, c.GoodCount));
    }

    static string KindOf(PasteLayer layer) => layer switch
    {
        PasteLayer.Buildings => BaseKinds.Building,
        PasteLayer.Ships => BaseKinds.Config,
        _ => BaseKinds.Good,
    };

    /// <summary>
    /// Puts the copied buildings, ships and chests down, after the heights and before the deposits, each where its rule allows
    /// (<see cref="MapEditing.CheckBuilding"/>, <see cref="MapEditing.CanPlaceShip"/>, <see cref="MapEditing.CanPlaceChest"/>) and
    /// listed where it does not. The buildings that hold land go first, so the others find their player's.
    /// <para>
    /// A building stands with its cells and its flag on fixed sides of its anchor, so one that was turned or mirrored covers
    /// other cells than its picture would: it goes on the anchor, its own place or one beside it, whose cells match best and where
    /// it fits. When they are the same cells on copied heights the ground stays as it was copied, levelled already; else it is
    /// levelled anew. A building for a player of another tribe is that tribe's of the same name
    /// (<see cref="MapEditing.BuildingTypeFor"/>).
    /// </para>
    /// <para>
    /// The original's paste (<c>MapEditor_PasteCell</c> S 00601300, <c>useBuilding</c>, read 2026-12-12) places the copied building of
    /// a cell without one through <c>PlaceBuilding</c>. [original-bug] S 00601300: it gives every building to player entry 0, asks
    /// no placement rule and pastes outside batch editing, so a building comes out as a site, on any ground.
    /// </para>
    /// </summary>
    int PutPlaced(MapEditing edit, PasteOptions o, PlacedPaste how, Func<int, int, FinePos> target, HashSet<MapPos> reached)
    {
        if (Placed.Count == 0 || !how.Allowed || edit.World.Registry is not { } registry) return 0;
        int done = 0;
        var landing = new List<(CopyPlaced From, RegistryEntry Type, MapPos Cell)>();
        foreach (var p in Placed)
        {
            if (!o.Uses(p.Layer) || !registry.TryGet(KindOf(p.Layer), p.Key, out var type) || !o.Takes(type)) continue;
            var cell = HexGrid.CellOfVertex(target(p.X, p.Y));
            if (reached.Contains(cell) && edit.Map.InMap(cell)) landing.Add((p, type, cell));
        }
        static bool HoldsLand(RegistryEntry t) => t.Definition is BuildingDef { Military.TerritoryBuilding: true };
        foreach (var (from, type, cell) in landing.OrderBy(l => l.From.Layer != PasteLayer.Buildings ? 2 : HoldsLand(l.Type) ? 0 : 1))
        {
            string? refused = from.Layer switch
            {
                PasteLayer.Buildings => PutBuilding(from, type, cell),
                PasteLayer.Ships => edit.TribeOf(OwnerAt(from.Slot, cell)) is not null && edit.AddShip(OwnerAt(from.Slot, cell), cell).IsValid
                    ? null : "!core.mapeditor.placed.left.ship",
                _ => edit.AddChest(type, from.Amount, cell).IsValid ? null : "!core.mapeditor.placed.left.chest",
            };
            if (refused is null) done++;
            else how.LeftOut.Add((refused, cell));
        }
        return done;

        int OwnerAt(int slot, MapPos cell) => how.Owner?.Invoke(slot, cell) ?? o.OwnerOf(edit, slot, cell);

        string? PutBuilding(CopyPlaced from, RegistryEntry type, MapPos cell)
        {
            int slot = OwnerAt(from.Slot, cell);
            if (edit.TribeOf(slot) is not { } tribe) return "!core.mapeditor.placed.left.notribe";
            if (MapEditing.BuildingTypeFor(tribe, type) is not { } own) return "!core.mapeditor.placed.left.tribe";
            int size = own.As<BuildingDef>().Size;
            // where the building's cells and its flag land; an offset on an even cell row, as every copy's centre is kept
            var anchor = HexGrid.CellOfVertex(new FinePos(from.X, from.Y));
            MapPos Landed(MapPos c) => HexGrid.CellOfVertex(target(c.SampleVertex.X + from.X - anchor.SampleVertex.X, c.SampleVertex.Y + from.Y - anchor.SampleVertex.Y));
            var cells = Footprint.Cells(anchor, size).Select(Landed).ToHashSet();
            var flag = Landed(HexGrid.Step(anchor, 1));
            int Matching(MapPos at) => Footprint.Cells(at, size).Count(cells.Contains) * 2 + (HexGrid.Step(at, 1) == flag ? 1 : 0);
            foreach (var at in HexGrid.Spiral(cell, 1).OrderByDescending(Matching).ThenBy(c => HexGrid.Distance(c, cell)))
            {
                if (edit.CheckBuilding(own, slot, at) != BuildingCheck.Ok) continue;
                bool same = o.Height == HeightPaste.Copy && Matching(at) == cells.Count * 2 + 1;
                return edit.AddBuilding(own, slot, at, level: !same).IsValid ? null : "!core.mapeditor.placed.left.building";
            }
            return "!core.mapeditor.placed.left.building";
        }
    }

    // Replace what is there: a building with a cell among the copy's, the ships and chests on them
    static int ClearPlaced(MapEditing edit, PasteOptions o, IReadOnlySet<MapPos> cells)
    {
        int done = 0;
        var registry = edit.World.Registry;
        if (o.Buildings)
            foreach (var b in edit.Buildings.Where(b => b.FootprintCells.Any(cells.Contains)).ToList())
                if ((b.Type is null || o.Takes(b.Type)) && edit.Remove(b.Id)) done++;
        return done + ClearShipsAndChests(edit, o, cells.Contains, registry);
    }

    /// <summary>
    /// Takes away what a mirrored part's buildings (by their anchor), ships and chests replace (Mirror's second step).
    /// </summary>
    internal static void ClearPlaced(MapEditing edit, PasteOptions o, Func<MapPos, bool> inTarget)
    {
        if (o.Buildings)
            foreach (var b in edit.Buildings.Where(b => inTarget(b.Cell)).ToList())
                if (b.Type is null || o.Takes(b.Type)) edit.Remove(b.Id);
        ClearShipsAndChests(edit, o, inTarget, edit.World.Registry);
    }

    static int ClearShipsAndChests(MapEditing edit, PasteOptions o, Func<MapPos, bool> among, Registry? registry)
    {
        int done = 0;
        bool Takes(string kind, int? id, string? key) =>
            registry is null || !(id is { } i ? registry.TryGetById(kind, i, out var e) : registry.TryGet(kind, key!, out e)) || o.Takes(e);
        if (o.Ships && Takes(BaseKinds.Config, null, BaseKinds.ShipConfigKey))
            foreach (var s in edit.Ships.Where(s => among(s.Cell)).ToList())
                if (edit.Remove(s.Id)) done++;
        if (o.Chests)
            foreach (var c in edit.Chests.Where(c => among(c.Cell)).ToList())
                if (Takes(BaseKinds.Good, c.GoodId, null) && edit.Remove(c.Id)) done++;
        return done;
    }

    // ── Kept copies ──────────────────────────────────────────────────────────────────────────────────────────────────

    IEnumerable<XElement> PlacedXml()
    {
        foreach (var p in Placed)
        {
            var e = new XElement("O", new XAttribute("layer", p.Layer), new XAttribute("x", p.X), new XAttribute("y", p.Y), new XAttribute("type", p.Key));
            if (p.Slot >= 0) e.Add(new XAttribute("slot", p.Slot));
            if (p.Amount > 0) e.Add(new XAttribute("amount", p.Amount));
            yield return e;
        }
    }

    void ReadPlaced(XElement root)
    {
        static int I(XElement e, string name, int none) => int.TryParse((string?)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : none;
        foreach (var e in root.Elements("O"))
            if (Enum.TryParse<PasteLayer>((string?)e.Attribute("layer"), out var layer) && layer >= PasteLayer.Buildings)
                Placed.Add(new CopyPlaced(layer, I(e, "x", 0), I(e, "y", 0), (string?)e.Attribute("type") ?? "", I(e, "slot", -1), I(e, "amount", 0)));
    }
}
