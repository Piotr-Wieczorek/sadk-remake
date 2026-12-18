using System.Text.Json.Nodes;
using Core.Game;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace SadkMcp;

// the in-game settings panel (btSettings): the military sliders, the transport priorities and the goods distribution, sent with
// the commands the panel sends (SettingsRules)
public sealed partial class PlayerTools
{
    IEnumerable<McpTool> SettingsTools()
    {
        yield return Tool("get_settings",
            "The in-game settings panel: the military sliders (0..1: the share of soldiers kept near, at medium distance and far from the " +
            "border, and the share that defends), the transport priorities (goods in the order carriers take them, first = highest) " +
            "and the goods distribution (per good, the buildings that receive it and their weight).",
            Schema.Object(), _ => Settings());

        yield return Tool("set_military",
            "Moves the settings panel's military sliders (0..1; the ones left out keep their value) and confirms, as the confirm " +
            "button sends them.",
            Schema.Object(
                ("near", Schema.Number("garrison near the border", 0, 1), false),
                ("medium", Schema.Number("garrison at medium distance", 0, 1), false),
                ("far", Schema.Number("garrison far from the border", 0, 1), false),
                ("defense", Schema.Number("the share of soldiers that defend", 0, 1), false)),
            SetMilitary);

        yield return Tool("set_transport_priority",
            "Drags a good in the settings panel's transport priority list to a place (1 = first) and confirms.",
            Schema.Object(("good", Schema.String("the good's key"), true), ("place", Schema.Int("the new place, 1 first", 1), true)),
            SetPriority);

        yield return Tool("set_distribution",
            "Moves a slider of the goods distribution: how much of a good goes to one type of building (the weight 0..1 against the " +
            "other buildings of that good's group). Sent at once, as the slider does.",
            Schema.Object(
                ("good", Schema.String("the group's good key (get_settings)"), true),
                ("building", Schema.String("the receiving building type's key"), true),
                ("weight", Schema.Number("0..1", 0, 1), true)),
            SetDistribution);
    }

    // what the settings panel loads when it opens, asked as the panel asks it
    Task<PlayerSettingsShown> Loaded()
    {
        int local = screen.Local;
        return Seen(w => new PlayerSettingsQuestion(local).Answer(w) is { Known: true } loaded ? loaded : throw new ToolException("the match has no player settings"));
    }

    async Task<ToolResult> Settings() => ToolResult.Json(SettingsJson(await Loaded()));

    JsonObject SettingsJson(PlayerSettingsShown me)
    {
        var registry = Match().Registry!;
        var military = new JsonObject
        {
            ["near"] = Math.Round(me.Near, 3),
            ["medium"] = Math.Round(me.Medium, 3),
            ["far"] = Math.Round(me.Far, 3),
            ["defense"] = Math.Round(me.Defense, 3),
        };
        var priorities = new JsonArray(PriorityCopy.Of(me.Priorities).Entries.OrderBy(e => e.Rank)
            .Select(e => (JsonNode?)(registry.TryGetById(BaseKinds.Good, e.Good, out var g) ? g.Key : e.Good.ToString())).ToArray());
        var distribution = new JsonArray();
        foreach (var group in SettingsRules.Groups(me.Arrangement, registry))
        {
            var good = registry.TryGetById(BaseKinds.Good, group.GroupId, out var g) ? g.Key : group.GroupId.ToString();
            var entries = new JsonArray();
            foreach (var (index, entry, building) in SettingsRules.Unlocked(group, registry))
                entries.Add(new JsonObject
                {
                    ["building"] = registry.TryGetById(BaseKinds.Building, entry.BuildingType, out var b) ? b.Key : entry.BuildingType.ToString(),
                    ["weight"] = Math.Round(entry.Weight, 3),
                });
            distribution.Add(new JsonObject { ["good"] = good, ["receivers"] = entries });
        }
        return new JsonObject { ["military"] = military, ["transport_priorities"] = priorities, ["distribution"] = distribution };
    }

    // the settings as they stand once the commands just sent have run
    async Task<ToolResult> SettingsAfter()
    {
        await Settled();
        return await Settings();
    }

    async Task<ToolResult> SetMilitary(JsonObject a)
    {
        var me = await Loaded();
        float Value(string name, float current) => a.OptNumber(name) is { } v ? (float)Math.Clamp(v, 0, 1) : current;
        Confirm(Value("near", me.Near), Value("medium", me.Medium), Value("far", me.Far), PriorityCopy.Of(me.Priorities), Value("defense", me.Defense));
        return await SettingsAfter();
    }

    async Task<ToolResult> SetPriority(JsonObject a)
    {
        var w = Match();
        var key = a.String("good");
        if (!w.Registry!.TryGet(BaseKinds.Good, key, out var good))
            throw new ToolException($"no good {key}");
        var me = await Loaded();
        var copy = PriorityCopy.Of(me.Priorities);
        int id = good.Id;
        var rank = copy.Entries.FirstOrDefault(e => e.Good == id, new GoodRank(-1, -1)).Rank;
        if (rank < 0) throw new ToolException($"{key} is not in the transport priority list");
        // the ranks run from 0 in the list; a drag moves the good there and the ones between one place
        int to = Math.Clamp(a.Int("place") - 1, 0, copy.Entries.Max(e => e.Rank));
        copy.MoveRank(rank, to);
        Confirm(me.Near, me.Medium, me.Far, copy, me.Defense);
        return await SettingsAfter();
    }

    async Task<ToolResult> SetDistribution(JsonObject a)
    {
        var registry = Match().Registry!;
        var goodKey = a.String("good");
        var buildingKey = a.String("building");
        var me = await Loaded();
        var group = SettingsRules.Groups(me.Arrangement, registry)
            .FirstOrDefault(g => registry.TryGetById(BaseKinds.Good, g.GroupId, out var e) && string.Equals(e.Key, goodKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new ToolException($"the distribution panel has no group {goodKey}");
        int index = -1;
        foreach (var u in SettingsRules.Unlocked(group, registry))
            if (registry.TryGetById(BaseKinds.Building, u.Entry.BuildingType, out var b) && string.Equals(b.Key, buildingKey, StringComparison.OrdinalIgnoreCase))
            {
                index = u.Index;
                break;
            }
        if (index < 0) throw new ToolException($"the group {goodKey} has no slider for {buildingKey}");
        Submit(SettingsRules.Weight(group, index, (float)Math.Clamp(a.OptNumber("weight") ?? 0.5, 0, 1)));
        return await SettingsAfter();
    }

    void Confirm(float near, float medium, float far, PriorityCopy priorities, float defense)
    {
        foreach (var c in SettingsRules.Confirm(near, medium, far, priorities, defense)) Submit(c);
    }

    void Submit(IGameCommand command)
    {
        var result = screen.Host!.Submit(command);
        if (!result.Queued) throw new ToolException($"the game dropped the command: {result.Reason}");
    }
}
