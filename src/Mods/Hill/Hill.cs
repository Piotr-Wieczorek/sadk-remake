using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Military;
using Core.Game.AI.Needs;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Statistics;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Lua;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Hill;

/// <summary>
/// Hold the Hill: a victory condition with the computer players, map scripts and statistics that go with it, on the
/// <c>[ModApi]</c> surface only and without Harmony. Its settings, its map-script functions in core.game's <c>logic</c> table.
/// </summary>
public sealed class HillMod : IMod
{
    public void OnLoad(ModContext ctx)
    {
        ctx.ExtendLuaTable(LuaContext.Match, new HillFunctions());
    }
}

/// <summary>
/// The names of the hill's startup settings, on core.game's GAME tab: the switch is declared on <see cref="HillMatches"/>, the
/// numbers on <see cref="HoldTheHill"/>.
/// </summary>
[OptionsSection("hill", Title = "!hill", Tab = "game")]
public static class HillSettings
{
    public const string HoldTheHill = "holdTheHill", Ticks = "hillTicks", Radius = "hillRadius", X = "hillX", Y = "hillY";
}

/// <summary>
/// With the setting on, every match but a scenario is a match for the hill.
/// </summary>
[SlotImplementation(Setting = HillSettings.HoldTheHill)]
[StartupSetting(HillSettings.HoldTheHill, Default = false, Description = "A match is won by holding the hill")]
public sealed class HillMatches(IVictoryConditionRule below) : VictoryConditionLayer(below)
{
    public override string Condition(in VictoryConditionQuery q) => q.Mode == WinConditions.Scenario ? base.Condition(q) : HoldTheHill.Name;
}

/// <summary>
/// What the hill remembers of a player: the ticks it has held the hill without a break (the player's component
/// <c>hill.held</c>, attached at the condition's first count), saved, loaded and hashed with the match by the world's
/// component store.
/// </summary>
[SlotImplementation(Name)]
public sealed class HeldType : IComponentType
{
    public const string Name = "hill.held";

    public IEnumerable<string> CheckParameters(SlotUse use, Sadk.Engine.Registry.Registry registry) => Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new Held();
}

/// <summary>
/// The ticks one player has held the hill without a break.
/// </summary>
public sealed class Held : SavedComponentState
{
    [Saved] public int Ticks { get; set; }

    /// <summary>
    /// The ticks the player has held the hill; 0 before the condition counted for it.
    /// </summary>
    public static int Of(World world, int player) => world.Components.Get<Held>(ComponentHolder.Player(player), HeldType.Name)?.Ticks ?? 0;
}

/// <summary>
/// The victory condition: a player holds the hill while it owns more than half of the hill's cells; who holds it for
/// <see cref="Ticks"/> ticks without a break wins. The quest shows the held ticks of the goal.
/// </summary>
[SlotImplementation(Name), VictoryConditionTitle("Hold the hill")]
public sealed class HoldTheHill : VictoryCondition
{
    public const string Name = "hill.hold";

    [StartupSetting(HillSettings.Ticks, Default = 3000, Min = 1, Max = 100000, Description = "The ticks the hill must be held")]
    public int Ticks { get; set; }

    [StartupSetting(HillSettings.Radius, Default = 3, Min = 0, Max = 12, Description = "The hill's radius in cells")]
    public int Radius { get; set; }

    [StartupSetting(HillSettings.X, Default = -1, Min = -1, Max = 4096, Description = "The hill's column (-1: the map's middle)")]
    public int X { get; set; }

    [StartupSetting(HillSettings.Y, Default = -1, Min = -1, Max = 4096, Description = "The hill's row (-1: the map's middle)")]
    public int Y { get; set; }

    /// <summary>
    /// The hill's middle cell.
    /// </summary>
    public MapPos Centre(World world) =>
        new(X >= 0 ? X : world.Map!.Width / 2, Y >= 0 ? Y : world.Map!.Height / 2);

    public override void Begin(in VictoryContext c) =>
        c.Quests?.SetQuest(0, "!HILL_QUEST", 0, Centre(c.World), true, c.World.Tick, c.World);

    public override void UpdateProgress(in VictoryContext c, int player)
    {
        var map = c.World.System<MapSystem>();
        int owned = 0, cells = 0;
        foreach (var cell in HexGrid.Spiral(Centre(c.World), Radius))
        {
            if (cell.X < 0 || cell.Y < 0 || cell.X >= c.World.Map!.Width || cell.Y >= c.World.Map!.Height) continue;
            cells++;
            if (map.TerritoryAt(cell) == player) owned++;
        }
        var held = c.World.Components.Ensure<Held>(ComponentHolder.Player(player), HeldType.Name)!;
        held.Ticks = cells > 0 && owned * 2 > cells ? held.Ticks + 1 : 0;
    }

    public override bool IsReached(in VictoryContext c, int player) => Held.Of(c.World, player) >= Ticks;

    public override (int Current, int Goal) Progress(in VictoryContext c, int player) =>
        (Math.Min(Held.Of(c.World, player), Ticks), Ticks);

    public override bool ShowsProgress(in VictoryContext c) => true;
}

/// <summary>
/// A statistics series: the ticks each player has held the hill, sampled with the productivity (series 8, saved in the
/// statistics records' tail), on the statistics screen under the text <c>!hill.held</c> of the mod's text tables.
/// </summary>
[SlotImplementation("hill.held")]
public sealed class HeldTicksStatistic : StatisticSeriesKind
{
    public override int Id => 8;

    public override int Phase => 4;

    protected override int Sample(World world, int player) => Held.Of(world, player);
}

/// <summary>
/// The map scripts' view of the hill, in core.game's <c>logic</c> table beside the original's functions:
/// <c>logic.hill_getHeldTicks(player)</c>, no value for a player outside 0..7.
/// </summary>
[LuaLibrary("logic")]
public sealed class HillFunctions : MapScriptLibrary
{
    [LuaFunction("hill_getHeldTicks", Class = BindingClass.Query)]
    public LuaResult HeldTicks(LuaArgs a)
    {
        int player = a.Int(0);
        return IsSlot(player) ? LuaResult.Of(Held.Of(World, player)) : LuaResult.None;
    }
}

/// <summary>
/// The computer players want banners: each active one asks once for a banner weaver's production, from tick 600 on.
/// </summary>
[SimSystem("hill.wantBanners", After = "core.game.ai")]
public sealed class WantBanners : SimSystem
{
    [Saved] public bool[] Asked = new bool[PlayerTable.SlotCount];

    public override void Update()
    {
        if (World.Tick < 600) return;
        var banner = World.Registry!.Good("hill.banner");
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            if (Asked[i] || World.ComputerPlayer(i) is not { } ai) continue;
            if (ai.Want(banner) is not null) Asked[i] = true;
        }
    }
}

/// <summary>
/// The computer players weigh banners as they weigh planks (a priority of 100 where the good names none for the tribe).
/// </summary>
[SlotImplementation]
public sealed class BannersMatter(IAiGoodPriorityRule below) : AiGoodPriorityLayer(below)
{
    public override int Priority(in AiGoodPriorityQuery q)
    {
        int p = base.Priority(q);
        return p <= 0 && q.Good.Entry?.Key == "hill.banner" ? 100 : p;
    }
}

/// <summary>
/// A computer player defending the hill attacks only with twice the defenders' strength: the attack rule built on the one
/// below (a candidate is too weak below a ratio of 4, the squared ratio of twice the strength).
/// </summary>
[SlotImplementation]
public sealed class CarefulAttackers(IAiAttackRule below) : AiAttackLayer(below)
{
    public override bool TooWeak(in AiAttackQuery q) => q.Ratio < 4f || base.TooWeak(q);
}

/// <summary>
/// The held ticks of a save made before 0.4, which one system kept for all players (the section <c>hill.state</c>).
/// </summary>
public sealed class HeldBefore04 : ISaveUpgrade
{
    [Saved] public int[] HeldTicks = [];

    public void Upgrade(SaveLoad load)
    {
        if (load.Former("hill.state") is not { } r) return;
        SavedFields.Load(this, r, load);
        for (int player = 0; player < HeldTicks.Length; player++)
            if (HeldTicks[player] > 0)
                load.World.Components.Ensure<Held>(ComponentHolder.Player(player), HeldType.Name)!.Ticks = HeldTicks[player];
    }
}
