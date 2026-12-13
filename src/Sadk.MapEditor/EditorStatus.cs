using Core.Game.Map;
using Core.Game.Map.Kernels;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The fields of the status bar (docs/remake/map-editor.md §2): core.mapeditor's own (<see cref="RegisterFields"/>, the draft's
/// table but Zone), and which of the registered fields the bar shows, in which order (<see cref="Shown"/>): the user's choice,
/// kept in the editor's settings (<see cref="EditorSettings.StatusFields"/>), or the fields on at first.
/// </summary>
[ModApi(Since = "0.3")]
public static class EditorStatus
{
    public const string CoordinatesId = "core.mapeditor.status.coordinates";
    public const string HeightId = "core.mapeditor.status.height";
    public const string SlopeId = "core.mapeditor.status.slope";
    public const string GroundId = "core.mapeditor.status.ground";
    public const string ResourceId = "core.mapeditor.status.resource";
    public const string ObjectsId = "core.mapeditor.status.objects";
    public const string SpotId = "core.mapeditor.status.spot";
    public const string AreaId = "core.mapeditor.status.area";
    public const string ContinentId = "core.mapeditor.status.continent";
    public const string ToolId = "core.mapeditor.status.tool";
    public const string SelectionId = "core.mapeditor.status.selection";
    public const string MapId = "core.mapeditor.status.map";
    public const string MessagesId = "core.mapeditor.status.messages";

    static readonly (uint Bit, string Key)[] GroundBits =
    [
        (GridBits.Blocked, "blocked"), (GridBits.Buildable, "building"), (GridBits.Mining, "mining"), (GridBits.ShipGround, "ship"),
        (GridBits.Water, "water"), (GridBits.Shore, "shore"), (GridBits.Cliff, "cliff"),
    ];

    /// <summary>
    /// The kinds of objects the Objects field names, in this order.
    /// </summary>
    static readonly (EntityKind Kind, string Registry)[] ObjectKinds =
    [
        (EntityKind.Deposit, BaseKinds.Deposit), (EntityKind.Doodad, BaseKinds.Doodad), (EntityKind.Animal, BaseKinds.Animal),
        (EntityKind.SpawnPoint, BaseKinds.SpawnPointType), (EntityKind.Harbour, BaseKinds.Harbour),
    ];

    /// <summary>
    /// The fields the bar shows, in their order: the user's choice (<see cref="EditorSettings.StatusFields"/>, the ids the
    /// registry still has), or without one the fields on at first in the registry's order.
    /// </summary>
    public static IReadOnlyList<StatusField> Shown(EditorContext c)
    {
        var chosen = Chosen(c);
        if (chosen is null) return MapEditorParts.StatusFields.All.Where(f => f.OnAtFirst).ToList();
        return chosen.Select(MapEditorParts.StatusFields.Get).OfType<StatusField>().ToList();
    }

    // the user's choice of ids, or null when there is none
    static List<string>? Chosen(EditorContext c)
    {
        var text = EditorSettings.Text(c.Mod.Settings, EditorSettings.StatusFields);
        return text.Length == 0 ? null : text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }

    /// <summary>
    /// Keeps the user's choice and order of fields (an empty list: the fields on at first again).
    /// </summary>
    public static void Choose(EditorContext c, IEnumerable<string> ids) =>
        EditorSettings.Put(c.Mod.Settings, EditorSettings.StatusFields, string.Join(",", ids));

    /// <summary>
    /// Switches a field on (at the end) or off in the user's choice.
    /// </summary>
    public static void Toggle(EditorContext c, string id) => Choose(c, Toggled(Shown(c).Select(f => f.Id), id));

    /// <summary>
    /// The fields <paramref name="ids"/> with <paramref name="id"/> switched: taken out, or added at the end.
    /// </summary>
    public static List<string> Toggled(IEnumerable<string> ids, string id)
    {
        var list = ids.ToList();
        if (!list.Remove(id)) list.Add(id);
        return list;
    }

    /// <summary>
    /// Moves a field of the user's choice before another (<paramref name="before"/> null: to the end).
    /// </summary>
    public static void Move(EditorContext c, string id, string? before) => Choose(c, Moved(Shown(c).Select(f => f.Id), id, before));

    /// <summary>
    /// The fields <paramref name="ids"/> with <paramref name="id"/> moved before <paramref name="before"/> (null or not among
    /// them: to the end); unchanged when <paramref name="id"/> is not among them.
    /// </summary>
    public static List<string> Moved(IEnumerable<string> ids, string id, string? before)
    {
        var list = ids.ToList();
        if (!list.Remove(id)) return list;
        int at = before is null ? -1 : list.IndexOf(before);
        if (at < 0) list.Add(id);
        else list.Insert(at, id);
        return list;
    }

    /// <summary>
    /// core.mapeditor's own fields (§2): Coordinates, Height, Ground, Tool, Map and Messages on at first; Slope, Resource, Objects,
    /// Building spot, Player area, Continent and Selection to choose. Zone (the environment zones at the cursor) is registered by the
    /// environment editor (§3.3, <c>MapEditorMod.ZoneFieldId</c>).
    /// </summary>
    internal static IDisposable RegisterFields()
    {
        var parts = new[]
        {
            Field(CoordinatesId, 100, true, Coordinates),
            Field(HeightId, 200, true, Height),
            Field(SlopeId, 300, false, Slope),
            Field(GroundId, 400, true, Ground),
            Field(ResourceId, 500, false, Resource),
            Field(ObjectsId, 600, false, Objects),
            Field(SpotId, 700, false, Spot),
            Field(AreaId, 800, false, Area),
            Field(ContinentId, 1000, false, Continent),
            Field(ToolId, 1100, true, Tool),
            Field(SelectionId, 1200, false, (c, _) => c.Session.Selection.IsEmpty ? null
                : string.Format(Locale.Fetch("!core.mapeditor.status.selected"), c.Session.Selection.Count)),
            Field(MapId, 1300, true, Map),
            Field(MessagesId, 1400, true, (c, _) => c.Message),
        };
        return new Undo(parts);
    }

    static IDisposable Field(string id, int order, bool atFirst, Func<EditorContext, EditorPoint?, string?> value) =>
        MapEditorParts.StatusFields.Register(new StatusField(id, "!" + id, order, atFirst, value));

    static string? Coordinates(EditorContext c, EditorPoint? at) => at is { } p
        ? string.Format(Locale.Fetch("!core.mapeditor.status.at"), p.Cell.X, p.Cell.Y, p.Vertex.X, p.Vertex.Y)
        : null;

    static string? Height(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p) return null;
        int h = c.Map.HeightAt(p.Vertex);
        return string.Format(Locale.Fetch("!core.mapeditor.status.heightat"), h, h - c.Map.WaterLevel);
    }

    /// <summary>
    /// Slope: the steepest height difference from the cell's sample vertex to its six neighbours' and its slope class
    /// (<c>Elevation_HeightDiffToSlopeClass</c> S 00675d30, <see cref="SlopeRules.SlopeClass"/>: ±1..±4 above 200, 600, 1200 and
    /// 2400; the building rules take ±3 at most, <see cref="GameQuery.CanPlaceBuildingAt"/>).
    /// </summary>
    static string? Slope(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p || !c.Map.InMap(p.Cell)) return null;
        int steepest = Steepest(c.Map, p.Cell);
        return string.Format(Locale.Fetch("!core.mapeditor.status.slopeis"), steepest, SlopeRules.SlopeClass(steepest));
    }

    /// <summary>
    /// The height difference of largest size from a cell's sample vertex to one of its six neighbours' (positive: the neighbour
    /// lies higher).
    /// </summary>
    public static int Steepest(MapSystem map, MapPos cell)
    {
        int h = map.HeightAt(cell.SampleVertex), steepest = 0;
        for (int d = 0; d < 6; d++)
        {
            var n = HexGrid.Step(cell, d);
            if (!map.InMap(n)) continue;
            int diff = map.HeightAt(n.SampleVertex) - h;
            if (Math.Abs(diff) > Math.Abs(steepest)) steepest = diff;
        }
        return steepest;
    }

    static string? Ground(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p || !c.Map.InMap(p.Cell)) return null;
        int pattern = c.Map.PatternAt(p.Cell);
        string name = c.Registry.TryGetById(BaseKinds.Pattern, pattern, out var e) ? e.Key : $"{(uint)pattern:x8}";
        var flags = GroundBits.Where(b => c.Map.HasBits(p.Cell, b.Bit)).Select(b => Locale.Fetch($"!core.mapeditor.status.bit.{b.Key}"));
        return $"{name} {string.Join(" ", flags)}";
    }

    /// <summary>
    /// Resource: the cell's ground resource by its good's name and its amount (1..7; 1000 unlimited).
    /// </summary>
    static string? Resource(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p || !c.Map.InMap(p.Cell)) return null;
        var r = c.Map.ResourceAt(p.Cell);
        if (r.Type == -1 || r.Amount == 0) return Locale.Fetch("!core.mapeditor.status.noresource");
        string amount = r.Amount >= 1000 ? Locale.Fetch("!core.mapeditor.status.unlimited") : r.Amount.ToString(System.Globalization.CultureInfo.CurrentCulture);
        return $"{MapDataLayers.GoodName(c.Registry, r.Type)} × {amount}";
    }

    /// <summary>
    /// Objects: the deposits, doodads, animals, spawn points and harbours of the world on the cell, by name, each with the direction
    /// the map gives it, and the building, ship and chest with their player or content (<see cref="PlacedNames.At"/>).
    /// </summary>
    static string? Objects(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p || !c.Map.InMap(p.Cell)) return null;
        var world = c.Session.World;
        var ids = new List<EntityId>();
        var names = new List<string>();
        foreach (var (kind, registry) in ObjectKinds)
        {
            ids.Clear();
            world.Query(kind, new GridRect(p.Cell.X, p.Cell.Y, p.Cell.X, p.Cell.Y), ids);
            foreach (var id in ids)
            {
                if (!world.TryGet<IEntityView>(id, out var view)) continue;
                names.Add((view.Type is { } type && registry.Length > 0 ? MapDataLayers.Name(c.Registry, registry, type.Id) : view.Type?.Key ?? kind.Name)
                    + (c.Edit.DirectionOf(id) is { } direction ? $" {direction}°" : ""));
            }
        }
        names.AddRange(PlacedNames.At(c, p.Cell));
        return names.Count == 0 ? Locale.Fetch("!core.mapeditor.status.noobjects") : string.Join(", ", names);
    }

    /// <summary>
    /// Building spot: the largest building that fits on the cell, as the View menu's Building spots shows it
    /// (<see cref="EditorOverlays.SpotFlags"/>).
    /// </summary>
    static string? Spot(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p || !c.Map.InMap(p.Cell)) return null;
        uint flags = EditorOverlays.SpotFlags(GameQuery.AllOwnedBy(c.Map, EditorOverlays.AskedPlayer), p.Cell);
        return Locale.Fetch($"!core.mapeditor.status.spot.{SpotKey(flags)}");
    }

    /// <summary>
    /// The largest building the construction flags allow (<c>ConstructionMap_ComputeCellFlags</c> S 00675610: 7, 3, 1, 8 or
    /// 0x10, +0x20 for a flag): <c>large</c>, <c>medium</c>, <c>small</c>, <c>mine</c>, <c>harbour</c>, <c>flag</c> or
    /// <c>none</c>.
    /// </summary>
    public static string SpotKey(uint flags) => (flags & 0x1f) switch
    {
        7 => "large",
        3 => "medium",
        1 => "small",
        8 => "mine",
        0x10 => "harbour",
        _ => (flags & 0x20) != 0 ? "flag" : "none",
    };

    /// <summary>
    /// Player area: the start position nearest to the cell (the start area it lies in) and the distance to it in cells.
    /// </summary>
    static string? Area(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p) return null;
        if (NearestStart(c.Map.Info.StartPositions, p.Cell) is not { } near) return Locale.Fetch("!core.mapeditor.status.nostarts");
        return string.Format(Locale.Fetch("!core.mapeditor.status.areais"), near.Player + 1, near.Distance);
    }

    /// <summary>
    /// The start position nearest to a cell (the first of equally near ones) and the distance in cells, or null without start
    /// positions.
    /// </summary>
    public static (int Player, int Distance)? NearestStart(IReadOnlyList<MapPos> starts, MapPos cell)
    {
        if (starts.Count == 0) return null;
        int best = 0, distance = int.MaxValue;
        for (int i = 0; i < starts.Count; i++)
        {
            int d = HexGrid.Distance(starts[i], cell);
            if (d < distance) (best, distance) = (i, d);
        }
        return (best, distance);
    }

    /// <summary>
    /// Continent: the land mass or water body the cell belongs to, with its size.
    /// </summary>
    static string? Continent(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p || !c.Map.InMap(p.Cell)) return null;
        int id = c.Map.ContinentAt(p.Cell);
        if (id < 0) return Locale.Fetch("!core.mapeditor.status.nocontinent");
        var info = c.Map.Continents.FirstOrDefault(x => x.Id == id);
        return string.Format(Locale.Fetch(info?.IsWater == true ? "!core.mapeditor.status.water" : "!core.mapeditor.status.land"), id, info?.CellCount ?? 0);
    }

    static string? Tool(EditorContext c, EditorPoint? at)
    {
        if (c.ModeId is not { } id) return null;
        string mode = Locale.Fetch(MapEditorParts.Modes.Get(id)?.Text ?? id);
        return c.Mode is { HasRadius: true } m ? string.Format(Locale.Fetch("!core.mapeditor.status.toolradius"), mode, m.Radius) : mode;
    }

    static string? Map(EditorContext c, EditorPoint? at)
    {
        var s = c.Session;
        return string.Format(Locale.Fetch("!core.mapeditor.status.mapis"), s.Name, c.Map.Width, c.Map.Height,
            Locale.Fetch($"!core.mapeditor.format.{s.Format.ToString().ToLowerInvariant()}"),
            s.History.Unsaved ? Locale.Fetch("!core.mapeditor.status.unsaved") : "");
    }

    sealed class Undo(IDisposable[] parts) : IDisposable
    {
        public void Dispose()
        {
            foreach (var p in parts) p.Dispose();
        }
    }
}

/// <summary>
/// The editor's icons (docs/remake/map-editor.md §2, the icon bar): SVG files of the virtual file system, drawn once at the size
/// the bar shows them and kept.
/// </summary>
[ModApi(Since = "0.3")]
public static class EditorIcons
{
    static readonly Dictionary<string, Texture2D?> cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The icon of a path (<c>mapeditor/icons/heights.svg</c>), or null when there is none or it does not read.
    /// </summary>
    public static Texture2D? Load(EditorContext c, string? path)
    {
        if (path is null) return null;
        lock (cache)
        {
            if (cache.TryGetValue(path, out var known)) return known;
            Texture2D? texture = null;
            if (c.Render.Vfs.Find(path) is { } entry)
            {
                var image = new Image();
                if (image.LoadSvgFromBuffer(c.Render.Vfs.ReadAllBytes(entry), 1.0f) == Error.Ok) texture = ImageTexture.CreateFromImage(image);
                else GD.PushWarning($"core.mapeditor: the icon {path} does not read");
            }
            cache[path] = texture;
            return texture;
        }
    }
}
