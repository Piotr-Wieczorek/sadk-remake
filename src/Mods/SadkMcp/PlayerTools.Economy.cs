using System.Text.Json.Nodes;
using Core.Game;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace SadkMcp;

// the numbers the game screen shows: the goods bar and the statistics panel's lists and curves, the message list, the quest log
public sealed partial class PlayerTools
{
    /// <summary>
    /// The statistics panel's eight series (<see cref="IStatisticsView"/>), in its filter's order.
    /// </summary>
    static readonly string[] seriesNames =
        { "territory_percent", "buildings", "population", "stored_goods", "military_strength", "coins", "productivity_percent", "kills" };

    IEnumerable<McpTool> EconomyTools()
    {
        yield return Tool("get_stock",
            "Your goods as the goods bar and the statistics panel's inventory list show them: for every ware and job of your tribe, and " +
            "every soldier level, the amount in your storage and on the way, and the trend: the pending change (orders and needs " +
            "waiting for it count down, buildings working on it count up).",
            Schema.Object(), _ => Stock());

        yield return Tool("get_statistics",
            "The statistics panel. players: per player the panel lists (you and the ones you have met) the eight series it graphs " +
            "(territory %, buildings, population, stored goods, military strength, coins, productivity %, kills), one sample per " +
            "game minute, newest last. buildings: per building type of your tribe the finished and unfinished count and the bar " +
            "(average productivity or health). inventory: per good the curve of how many you have produced so far, per game minute.",
            Schema.Object(
                ("tab", Schema.String("the panel's tab", "players", "buildings", "inventory"), true),
                ("samples", Schema.Int("the newest samples per curve (default 15)", 1, 960), false),
                ("goods", Schema.Array(Schema.String("a good's key"), "inventory: only these goods"), false)),
            Statistics);

        yield return Tool("get_messages",
            "The message list on the game screen (events: attacks, finished buildings, missing goods, found resources ...), oldest " +
            "first, with the cell each refers to. By default only the messages you have not been shown yet; all=true for the whole " +
            "list. Messages also come with every wait.",
            Schema.Object(("all", Schema.Bool("the whole list"), false)), a => NewMessages(a.OptBool("all")));

        yield return Tool("get_quests",
            "The quest log: the rows it lists (headers and quest titles), as the quest button opens it.",
            Schema.Object(), _ => Quests());
    }

    Task<ToolResult> Stock()
    {
        var w = Match();
        int local = screen.Local;
        var tribe = MyTribe();
        var tribeEntry = Me().Tribe;
        var config = w.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey) ?? new MilitaryConfigDef();
        return SeenJson(live =>
        {
            var goods = new JsonArray();
            foreach (var good in StatisticsRules.GoodRowGoods(tribe, int.MaxValue))
                goods.Add(StockRow(live, local, good));
            var soldiers = new JsonArray();
            if (tribeEntry is not null)
                foreach (var line in StatisticsRules.SoldierRowGoods(config, tribeEntry))
                    foreach (var good in line)
                        if (good is not null) soldiers.Add(StockRow(live, local, good));
            return new JsonObject { ["goods"] = goods, ["soldiers"] = soldiers };
        });
    }

    [ReadsWorld]
    static JsonObject StockRow(IWorldView w, int local, RegistryEntry good)
    {
        var balance = w.View<IPlayerStockView>()?.StockAndPending(local, good) ?? default;
        return new JsonObject { ["good"] = good.Key, ["amount"] = balance.Amount, ["trend"] = balance.Delta };
    }

    Task<ToolResult> Statistics(JsonObject a)
    {
        var c = Context();
        int local = screen.Local;
        int samples = Math.Clamp(a.OptInt("samples") ?? 15, 1, 960);
        switch (a.String("tab"))
        {
            case "players":
            {
                // the panel's rows: active, listed and spotted (StatisticsRules.Shows), from the match's roster
                var me = c.Players.Of(local);
                int mapType = c.MapInfo.MapType;
                bool network = c.World.Setup.Network;
                var shown = new List<Core.Game.ReadModel.Queries.PlayerRow>();
                for (int i = 0; i < c.Players.Slots; i++)
                    if (c.Players.Of(i) is { Active: true } p && StatisticsRules.Shows(p, me, mapType)) shown.Add(p);
                return SeenJson(w =>
                {
                    var stats = w.View<IStatisticsView>() ?? throw new ToolException("the match keeps no statistics");
                    var rows = new JsonArray();
                    foreach (var p in shown)
                    {
                        var (name, isKey) = DiplomacyRules.DisplayName(p, local, mapType, network);
                        var series = new JsonObject();
                        for (int s = 0; s < seriesNames.Length; s++)
                            series[seriesNames[s]] = Tail(stats.Series(p.Index, s), samples);
                        rows.Add(new JsonObject
                        {
                            ["slot"] = p.Index,
                            ["name"] = isKey ? ModelJson.Text(name) : name,
                            ["you"] = p.Index == local,
                            ["relation"] = p.Index == local ? "self" : DiplomacyRules.IsEnemy(p, me) ? "enemy" : "friend",
                            ["series"] = series,
                        });
                    }
                    return new JsonObject { ["sample_period"] = "1 game minute (600 ticks)", ["players"] = rows };
                });
            }
            case "buildings":
            {
                var types = StatisticsRules.BuildingTypes(MyTribe()).ToList();
                return SeenJson(w =>
                {
                    var counts = w.View<IPlayerBuildingsView>() ?? throw new ToolException("the match keeps no building counts");
                    var rows = new JsonArray();
                    foreach (var type in types)
                    {
                        var r = StatisticsRules.BuildingRow(counts, local, type);
                        var o = new JsonObject { ["type"] = type.Key, ["finished"] = r.Finished, ["unfinished"] = r.Unfinished };
                        if (r.Bar >= 0) o[r.Bar == 1 ? "average_health" : "average_productivity"] = r.Text;
                        rows.Add(o);
                    }
                    return rows;
                });
            }
            case "inventory":
            {
                var only = (a["goods"] as JsonArray)?.Select(g => g?.GetValue<string>()).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
                var goods = StatisticsRules.GoodRowGoods(MyTribe(), int.MaxValue).Where(g => only is null || only.Contains(g.Key)).ToList();
                return SeenJson(w =>
                {
                    var stats = w.View<IStatisticsView>() ?? throw new ToolException("the match keeps no statistics");
                    var curves = new JsonObject();
                    foreach (var good in goods)
                        if (stats.History(local, good) is { Count: > 0 } history) curves[good.Key] = Tail(history, samples);
                    return new JsonObject { ["sample_period"] = "1 game minute (600 ticks); the last value is the running total", ["produced"] = curves };
                });
            }
            default:
                throw new ToolException("tab is players, buildings or inventory");
        }
    }

    static JsonArray Tail(IReadOnlyList<int> values, int n) =>
        new(values.Skip(Math.Max(0, values.Count - n)).Select(v => (JsonNode?)v).ToArray());

    /// <summary>
    /// The message list's messages (with the player's filter, as the list shows them), the ones not shown to the agent yet
    /// unless <paramref name="all"/>.
    /// </summary>
    JsonArray NewMessages(bool all = false)
    {
        var a = new JsonArray();
        if (screen.Hud?.Messages is not { } list) return a;
        list.Model.Refresh();
        long newest = seenMessage;
        foreach (var m in list.Model.FilteredMessages)
        {
            if (!all && m.Id <= seenMessage) continue;
            var o = new JsonObject
            {
                ["id"] = m.Id,
                ["text"] = MessageListView.Title(m),
                ["type"] = m.Type,
            };
            if (m.Key2.Length > 0) o["detail"] = ModelJson.Text(m.Key2);
            if (m.Cell != MapPos.None) o["cell"] = Xy(m.Cell);
            a.Add(o);
            newest = Math.Max(newest, m.Id);
        }
        seenMessage = newest;
        return a;
    }

    JsonArray Quests()
    {
        Match();
        if (screen.Hud?.QuestLog is not { } log) return new JsonArray();
        bool wasOpen = log.IsOpen;
        // the quest button: the log shown and its list rebuilt (QuestLogPanel.Open)
        if (!wasOpen) log.Open();
        var rows = new JsonArray(log.RowTexts.Where(t => t.Length > 0).Select(t => (JsonNode?)ModelJson.Text(t)).ToArray());
        if (!wasOpen) log.Close();
        return rows;
    }
}
