using System.Text;
using System.Text.Json.Nodes;
using Core.Game;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace SadkMcp;

// the map as the player sees it: the explored cells, the territories, what stands on them and, for the local player, the build
// icons the info map shows
public sealed partial class PlayerTools
{
    const int MaxView = 48;

    IEnumerable<McpTool> MapTools()
    {
        yield return Tool("get_overview",
            "The whole map at a glance, like the minimap: one character per block of cells (the block's size is given). '?' unexplored, " +
            "a digit the player slot owning most of the block's land, '~' water, '^' mining ground (mountains), '.' land. Also your " +
            "territory's bounds and your storage buildings.",
            Schema.Object(("columns", Schema.Int("the width of the picture in characters (default 64)", 16, 128), false)), Overview);

        yield return Tool("view_map",
            "The cells of a rectangle as you see them, two characters per cell, row by row (odd rows sit half a cell east). First " +
            "character, what is on the cell: '?' unexplored; 'H' a building's anchor cell, 'h' a construction site's; '#' the rest " +
            "of a building's plot; 'F' a flag; '=' a street; 'T' a tree, 'S' stone, 'd' another deposit (listed); then your build " +
            "icons (the info map's): 'L' large, 'M' medium, 's' small building, 'm' mine, 'w' shipyard ground, 'f' a flag only; " +
            "'~' water, '^' mining ground, 'x' blocked, '.' land. Second character: the slot that owns the cell's territory, '.' none. " +
            "The buildings, flags and units in the rectangle are listed with their cells.",
            Schema.Object(
                ("x", Schema.Int("the left column"), true), ("y", Schema.Int("the top row"), true),
                ("width", Schema.Int($"columns (at most {MaxView}, default 32)", 1, MaxView), false),
                ("height", Schema.Int($"rows (at most {MaxView}, default 24)", 1, MaxView), false)),
            ViewMap);

        yield return Tool("list_buildings",
            "Buildings you can see: by default your own, with their cell, entrance flag, state (site, paused site, finished, upgrading) " +
            "and construction progress; with all=true also the other players' buildings on explored cells.",
            Schema.Object(("all", Schema.Bool("also other players' buildings on explored cells"), false)), ListBuildings);

        yield return Tool("get_building_types",
            "Your tribe's buildings as the build menu offers them: key, name, size class (small, medium, large, mine, ship), construction " +
            "costs, worker, inputs and products, and military values. Use the key or the name with build.",
            Schema.Object(), _ => BuildingTypes());
    }

    Task<ToolResult> Overview(JsonObject a)
    {
        Match();
        int local = screen.Local;
        int columns = Math.Clamp(a.OptInt("columns") ?? 64, 16, 128);
        return SeenJson(w => Overview(w, local, columns));
    }

    // on the thread that holds the world
    [ReadsWorld]
    static JsonObject Overview(IWorldView w, int local, int columns)
    {
        var m = w.Map ?? throw new ToolException("the match has no map");
        int block = Math.Max(1, (int)Math.Ceiling(m.Width / (double)columns));
        var territory = m.Territory;
        var grid = m.GridStates;
        var lines = new List<string>();
        var counts = new int[PlayerTable.SlotCount];
        for (int by = 0; by < m.Height; by += block)
        {
            var line = new StringBuilder();
            for (int bx = 0; bx < m.Width; bx += block)
            {
                int explored = 0, water = 0, mining = 0;
                Array.Clear(counts);
                for (int y = by; y < Math.Min(by + block, m.Height); y++)
                    for (int x = bx; x < Math.Min(bx + block, m.Width); x++)
                    {
                        if (!m.IsExplored(new MapPos(x, y), local)) continue;
                        explored++;
                        int i = y * m.Width + x;
                        if ((grid[i] & GridBits.Water) != 0) water++;
                        else if ((grid[i] & GridBits.Mining) != 0) mining++;
                        if (territory[i] >= 0 && territory[i] < counts.Length) counts[territory[i]]++;
                    }
                int owner = Array.IndexOf(counts, counts.Max());
                line.Append(explored == 0 ? '?'
                    : counts[owner] > 0 && counts[owner] * 3 >= explored - water ? (char)('0' + owner)
                    : water * 2 >= explored ? '~' : mining * 2 >= explored ? '^' : '.');
            }
            lines.Add(line.ToString());
        }
        // only the blocks around what is explored: the rows and columns of '?' alone are left out
        int top = lines.FindIndex(l => l.Any(ch => ch != '?')), bottom = lines.FindLastIndex(l => l.Any(ch => ch != '?'));
        int left = top < 0 ? 0 : lines.Where(l => l.Any(ch => ch != '?')).Min(l => l.TakeWhile(ch => ch == '?').Count());
        int right = top < 0 ? 0 : lines.Where(l => l.Any(ch => ch != '?')).Max(l => l.Length - l.Reverse().TakeWhile(ch => ch == '?').Count());
        var rows = new JsonArray(top < 0 ? Array.Empty<JsonNode?>()
            : lines.Skip(top).Take(bottom - top + 1).Select(l => (JsonNode?)l[left..right]).ToArray());
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
                if (territory[y * m.Width + x] == local)
                {
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
        var stores = new JsonArray();
        var ids = new List<EntityId>();
        w.Query(EntityKind.Building, GridRect.All(m.Width, m.Height), ids);
        foreach (var id in ids)
            if (w.TryGet<IBuildingView>(id, out var b) && b.Owner == local && (b.Type?.Definition as BuildingDef)?.Depot == true)
                stores.Add(new JsonObject { ["id"] = id.Value, ["type"] = b.Type?.Key, ["cell"] = Xy(b.Cell), ["finished"] = !b.UnderConstruction });
        return new JsonObject
        {
            ["map_size"] = new JsonArray(m.Width, m.Height),
            ["block"] = block,
            ["note"] = $"only the explored part is shown: the character in column i of row j covers the cells x {block}·(i+{Math.Max(0, left)}) .. +{block - 1}, " +
                       $"y {block}·(j+{Math.Max(0, top)}) .. +{block - 1}; you are slot {local}",
            ["first_cell"] = new JsonArray(Math.Max(0, left) * block, Math.Max(0, top) * block),
            ["rows"] = rows,
            ["your_territory"] = x1 < 0 ? null : new JsonObject { ["x0"] = x0, ["y0"] = y0, ["x1"] = x1, ["y1"] = y1 },
            ["your_storage_buildings"] = stores,
        };
    }

    Task<ToolResult> ViewMap(JsonObject a)
    {
        Match();
        int local = screen.Local;
        int x = a.Int("x"), y = a.Int("y");
        int width = Math.Clamp(a.OptInt("width") ?? 32, 1, MaxView), height = Math.Clamp(a.OptInt("height") ?? 24, 1, MaxView);
        return SeenJson(w => ViewMap(w, local, x, y, width, height));
    }

    // on the thread that holds the world
    [ReadsWorld]
    static JsonObject ViewMap(IWorldView w, int local, int x0, int y0, int width, int height)
    {
        var m = w.Map ?? throw new ToolException("the match has no map");
        x0 = Math.Clamp(x0, 0, m.Width - 1);
        y0 = Math.Clamp(y0, 0, m.Height - 1);
        int x1 = Math.Min(m.Width - 1, x0 + width - 1), y1 = Math.Min(m.Height - 1, y0 + height - 1);
        var grid = m.GridStates;
        var territory = m.Territory;
        var deposits = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var rows = new JsonArray();
        var header = new StringBuilder("     ");
        for (int x = x0; x <= x1; x++) header.Append(x % 5 == 0 ? (x % 100).ToString("00") : "  ");
        rows.Add((JsonNode)header.ToString());
        for (int y = y0; y <= y1; y++)
        {
            // the header's columns line up with the even rows; an odd row sits one character (half a cell) further east
            var line = new StringBuilder($"{y,4} {((y & 1) != 0 ? " " : "")}");
            for (int x = x0; x <= x1; x++)
            {
                var c = new MapPos(x, y);
                if (!m.IsExplored(c, local))
                {
                    line.Append("??");
                    continue;
                }
                int i = y * m.Width + x;
                line.Append(CellChar(w, m, c, grid[i], local, deposits));
                int owner = territory[i];
                line.Append(owner is >= 0 and <= 9 ? (char)('0' + owner) : '.');
            }
            rows.Add((JsonNode)line.ToString());
        }
        var rect = new GridRect(x0, y0, x1, y1);
        return new JsonObject
        {
            ["rect"] = new JsonObject { ["x0"] = x0, ["y0"] = y0, ["x1"] = x1, ["y1"] = y1 },
            ["note"] = $"each row starts with its y; odd rows are indented by one character more (half a cell); you are slot {local}",
            ["rows"] = rows,
            ["deposits"] = new JsonObject(deposits.Select(d => KeyValuePair.Create(d.Key, (JsonNode?)d.Value))),
            ["buildings"] = BuildingsIn(w, rect, local, all: true),
            ["flags"] = FlagsIn(w, rect, local),
            ["units"] = UnitsIn(w, rect, local),
        };
    }

    /// <summary>
    /// The first character of a cell (see <c>view_map</c>'s description).
    /// </summary>
    [ReadsWorld]
    static char CellChar(IWorldView w, IMapView m, MapPos c, uint grid, int local, SortedDictionary<string, int> deposits)
    {
        if (m.ObjectAt(c, EntityKind.Building) is { IsValid: true } bid && w.TryGet<IBuildingView>(bid, out var b))
            return b.UnderConstruction ? 'h' : 'H';
        if ((grid & GridBits.Building) != 0) return '#';
        if (m.ObjectAt(c, EntityKind.Flag).IsValid) return 'F';
        if ((grid & GridBits.Street) != 0 || m.ObjectAt(c, EntityKind.Street).IsValid) return '=';
        if (m.ObjectAt(c, EntityKind.Deposit) is { IsValid: true } did && w.TryGet<IEntityView>(did, out var d) && d.Type is { } dt)
        {
            deposits[dt.Key] = deposits.GetValueOrDefault(dt.Key) + 1;
            var key = dt.Key.ToLowerInvariant();
            return key.Contains("tree") ? 'T' : key.Contains("stone") || key.Contains("rock") ? 'S' : 'd';
        }
        uint f = m.ConstructionFlagsAt(c, local);
        if ((f & ConstructionBits.Large) != 0) return 'L';
        if ((f & ConstructionBits.Medium) != 0) return 'M';
        if ((f & ConstructionBits.Small) != 0) return 's';
        if ((f & ConstructionBits.Mine) != 0) return 'm';
        if ((f & ConstructionBits.Ship) != 0) return 'w';
        if ((f & ConstructionBits.Flag) != 0) return 'f';
        if ((grid & GridBits.Water) != 0) return '~';
        if ((grid & GridBits.Mining) != 0) return '^';
        if ((grid & (GridBits.Blocked | GridBits.Cliff)) != 0) return 'x';
        return '.';
    }

    [ReadsWorld]
    static JsonArray BuildingsIn(IWorldView w, GridRect rect, int local, bool all)
    {
        var ids = new List<EntityId>();
        w.Query(EntityKind.Building, rect, ids);
        var a = new JsonArray();
        foreach (var id in ids)
            if (w.TryGet<IBuildingView>(id, out var b) && (b.Owner == local || all && Explored(w.Map, b.Cell, local)))
                a.Add(BuildingJson(w, b, local));
        return a;
    }

    [ReadsWorld]
    static JsonObject BuildingJson(IWorldView w, IBuildingView b, int local)
    {
        var o = new JsonObject
        {
            ["id"] = b.Id.Value,
            ["type"] = b.Type?.Key,
            ["owner"] = b.Owner,
            ["cell"] = Xy(b.Cell),
        };
        if (w.TryGet<IEntityView>(b.EntranceFlag, out var flag)) o["flag"] = Xy(flag.Cell);
        o["state"] = b.UnderConstruction ? b.Paused ? "site_paused" : "site" : b.Upgrading ? "upgrading" : "finished";
        if (b.UnderConstruction) o["progress"] = Math.Round(Core.Game.Rendering.Selection.InfoBoxContent.ConstructionProgress(w, b), 2);
        // the hit points show as the fire on a damaged building, for every building seen
        if (b.HitpointRatio < 1f) o["damaged"] = Math.Round(1f - b.HitpointRatio, 2);
        return o;
    }

    [ReadsWorld]
    static JsonArray FlagsIn(IWorldView w, GridRect rect, int local)
    {
        var ids = new List<EntityId>();
        w.Query(EntityKind.Flag, rect, ids);
        var a = new JsonArray();
        foreach (var id in ids)
            if (w.TryGet<IFlagView>(id, out var f) && Explored(w.Map, f.Cell, local))
            {
                var o = new JsonObject { ["cell"] = Xy(f.Cell), ["owner"] = f.Owner };
                if (f.Building.IsValid) o["building"] = f.Building.Value;
                a.Add(o);
            }
        return a;
    }

    /// <summary>
    /// The settlers on explored cells of the rectangle (outside buildings, as they are drawn), counted per owner and kind.
    /// </summary>
    [ReadsWorld]
    static JsonObject UnitsIn(IWorldView w, GridRect rect, int local)
    {
        var ids = new List<EntityId>();
        w.Query(EntityKind.Settler, rect, ids);
        var byOwner = new SortedDictionary<int, SortedDictionary<string, int>>();
        foreach (var id in ids)
        {
            if (!w.TryGet<ISettlerView>(id, out var s) || !Explored(w.Map, s.Cell, local) || s.AboardShip) continue;
            var kind = s.SettlerType == SettlerType.Soldier ? "soldier" : s.SettlerType.ToString().ToLowerInvariant();
            var counts = byOwner.TryGetValue(s.Owner, out var c) ? c : byOwner[s.Owner] = new SortedDictionary<string, int>();
            counts[kind] = counts.GetValueOrDefault(kind) + 1;
        }
        return new JsonObject(byOwner.Select(o => KeyValuePair.Create(o.Key.ToString(),
            (JsonNode?)new JsonObject(o.Value.Select(k => KeyValuePair.Create(k.Key, (JsonNode?)k.Value))))));
    }

    Task<ToolResult> ListBuildings(JsonObject a)
    {
        var m = Map();
        bool all = a.OptBool("all");
        int local = screen.Local;
        var whole = GridRect.All(m.Width, m.Height);
        return SeenJson(w => BuildingsIn(w, whole, local, all));
    }

    JsonArray BuildingTypes()
    {
        var tribe = MyTribe();
        var a = new JsonArray();
        foreach (var entry in Core.Game.Rendering.BuildMode.BuildMenuModel.For(tribe, 0))
        {
            var b = entry.Building;
            var p = b.Production;
            var o = new JsonObject
            {
                ["key"] = entry.Entry.Key,
                ["name"] = DisplayName(b.Name),
                ["size"] = SizeClass(b.Size),
                ["cost"] = Amounts(b.Construction.Cost),
            };
            if (b.Construction.FrameCost.Count > 0) o["frame_cost"] = Amounts(b.Construction.FrameCost);
            if (p.Worker?.Entry is { } worker) o["worker"] = worker.Key;
            if (p.Product.Good?.Entry is { } product)
            {
                o["product"] = product.Key;
                if (product.Definition is GoodDef pd && pd.Costs.Count > 0) o["inputs"] = Amounts(pd.Costs);
            }
            if (p.SecondProduct.Good?.Entry is { } second) o["second_product"] = second.Key;
            if (p.PlantingDeposit?.Entry is { } planted) o["plants"] = planted.Key;
            if (p.WorkingRadius > 0) o["working_radius"] = p.WorkingRadius;
            if (b.Depot) o["storage"] = true;
            var mil = b.Military;
            if (mil.TerritoryBuilding) o["territory_range"] = mil.TerritoryRange;
            if (mil.SoldierLimit > 0) o["soldiers"] = mil.SoldierLimit;
            if (mil.Casern) o["barracks"] = true;
            if (mil.Catapult) o["catapult"] = true;
            if (mil.Upgrade?.Entry is { } up) o["upgrades_to"] = up.Key;
            a.Add(o);
        }
        return a;
    }

    /// <summary>
    /// The build menu's tab of a size mask (<c>BuildMenuModel.Tab</c>): 0 small, 1 medium, 2 large, 3 mine, 4 ship.
    /// </summary>
    static string SizeClass(int size) => Core.Game.Rendering.BuildMode.BuildMenuModel.Tab(size) switch
    {
        0 => "small", 1 => "medium", 2 => "large", 3 => "mine", 4 => "ship", _ => "other",
    };
}
