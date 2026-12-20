using System.Runtime.CompilerServices;
using System.Text;
using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Military;
using Core.Game.AI.Needs;
using Core.Game.MapScript;
using Core.Game.Statistics;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The acceptance mod of round 2's computer players, map scripts, statistics and victory (<c>src/Mods/Hill</c>), loaded
/// as a player's mod after core.game on the converted installation and played on MP_2P_ladybird_isle with its computer player
/// in slot 1 (a Bavarian): the victory condition <c>hill.hold</c> chosen by the rule <c>victory.condition</c>, its progress in
/// a component of each player through a save and a load, a statistics category, a map-script function in core.game's <c>logic</c>
/// table, and a computer player that builds the mod's banner weaver because the mod wants and weighs its banners. Only
/// <c>[ModApi]</c> members, no Harmony. Skipped without a conversion.
/// </summary>
[Collection("harmony")]
public sealed class HillModTests : IDisposable
{
    const string Map = "MP_2P_ladybird_isle", HillCondition = "hill.hold";

    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Fact]
    public void TheHillsHolderWinsAndTheHoldIsSavedWithTheMatch()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        // the hill around the computer player's castle: it holds it from the first tick
        var castle = MatchKit.Build(MatchKit.Map(Map)).System<VillageSystem>().Buildings.First(b => b.Owner == 1).Cell;
        var set = Load(conversion, ("hill.holdTheHill", "true"), ("hill.hillTicks", "300"), ("hill.hillRadius", "2"),
            ("hill.hillX", castle.X.ToString()), ("hill.hillY", castle.Y.ToString()));
        var world = Match(set);
        var victory = world.System<VictorySystem>();
        Assert.Equal("HillMatches", world.Rules.Get<IVictoryConditionRule>().GetType().Name);
        Assert.Equal("hill.hold", victory.ConditionName);
        Assert.Equal("HoldTheHill", victory.Condition.GetType().Name);

        var (decided, _) = Run(world, 150);
        Assert.Null(decided);
        Assert.Equal("!HILL_QUEST", world.System<MapScriptSystem>().Quests[0].Id);
        // the held ticks are the player's component (the mod is loaded in its own context: read by name)
        var state = world.Components.Get<ComponentState>(ComponentHolder.Player(1), "hill.held")!;
        int held = (int)state.GetType().GetProperty("Ticks")!.GetValue(state)!;
        Assert.InRange(held, 140, 151);
        Assert.Equal((held, 300), victory.ProgressOf(1));

        // the statistics series sampled the hold at tick 4 of the period, before the victory tick counted tick 4's hold
        var stats = world.System<StatisticsSystem>();
        var series = Assert.Single(stats.Series, s => s.Id >= StatisticSeries.BaseCount);
        Assert.Equal(("hill.held", 8, 8), (series.Name, series.Id, series.Index));
        Assert.Equal(4, ((IStatisticsView)stats).LatestValue(1, 8));

        // saved and loaded mid-way, the match goes on as the uninterrupted one and is decided at the same tick
        var save = world.Save(world.CurrentClock);
        var loaded = World.Load(set.Simulation!, set.Registry, SaveGame.Parse(save, set.Registry));
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(save, loaded.Save(loaded.CurrentClock));
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        var (a, aEvents) = Run(world, 200);
        var (b, _) = Run(loaded, 200);
        Assert.NotNull(a);
        Assert.Equal(1, a!.Declared);
        Assert.Contains(1, a.Winners);
        Assert.Contains(0, a.Losers);
        Assert.Equal(a.Tick, b!.Tick);
        Assert.Contains(aEvents, e => e is VictoryProgress { Player: 1, Current: 300, Goal: 300 });
        // every system's state, the computer player's and the hill's included, as the uninterrupted match's
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
    }

    /// <summary>
    /// The lobby's choice (mods.md §14.4): the mod's condition is offered under its title after the original's, and a set-up
    /// that names it runs it without the mod's startup setting; the name goes with the set-up's form, which still reads the
    /// form before it.
    /// </summary>
    [Fact]
    public void TheSetupNamesTheModsConditionAsTheLobbyChoseIt()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var set = Load(conversion);
        Assert.Equal(new[] { (HillCondition, "Hold the hill") }, VictoryConditionNames.Added(set.Simulation!));

        var world = Match(set, HillCondition);
        Assert.Equal("OriginalVictoryCondition", world.Rules.Get<IVictoryConditionRule>().GetType().Name);
        Assert.Equal(HillCondition, world.System<VictorySystem>().ConditionName);
        Assert.Equal(VictoryConditionNames.Endless, Match(set).System<VictorySystem>().ConditionName);
        // a map script's scenario mode still decides by the quests
        Assert.Equal(VictoryConditionNames.Scenario,
            OriginalVictoryCondition.Instance.Condition(new VictoryConditionQuery(WinConditions.Scenario, HillCondition)));

        var w = new SimBinaryWriter();
        world.Setup.Write(w);
        Assert.Equal(world.Setup, MatchSetup.Read(new SimBinaryReader(w.Written.ToArray())));
        var none = world.Setup with { Victory = null };
        var v4 = new SimBinaryWriter();
        none.Write(v4);
        Assert.Equal(none, MatchSetup.Read(new SimBinaryReader(v4.Written.ToArray()[..^1]), 4));   // form 4: without the name
    }

    [Fact]
    public void TheMapScriptsCallTheModsFunctionBesideTheOriginals()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var set = Load(conversion);
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        var script = new MapScriptFile("script/test.lua", Encoding.Latin1.GetBytes("""
            function onLogicTick(t)
                held = logic.hill_getHeldTicks(1)
                nothing = logic.hill_getHeldTicks(9)
                tick = logic.getTick()
            end
            """));
        var world = new World(set.Simulation!, MatchKit.Setup(map), new WorldInputs(set.Registry, map.Map,
            new MapScriptSource(script, MatchKit.Vfs, set.MatchScripts!)));
        Run(world, 3);
        var lua = world.System<MapScriptSystem>().Lua!;
        Assert.Equal(0, world.System<MapScriptSystem>().ErrorCount);
        Assert.Equal(0.0, lua.GetGlobal("held"));
        Assert.Null(lua.GetGlobal("nothing"));
        Assert.NotNull(lua.GetGlobal("tick"));
    }

    [Heavy]
    [Fact]
    public void AComputerPlayerBuildsTheModsBannerWeaver()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var set = Load(conversion);
        var world = Match(set);
        Assert.Equal("BannersMatter", world.System<ComputerPlayerSystem>().GoodPriorityRule.GetType().Name);
        Assert.Equal("CarefulAttackers", world.ComputerPlayer(1)!.Military.AttackRule.GetType().Name);
        var weaver = set.Registry.Building("hill.bannerWeaver");
        Assert.Equal(weaver.Entry!.Id, world.ComputerPlayer(1)!.NeedsConstruction.ProducerType(set.Registry.Good("hill.banner").Entry!.Id, false));
        Building? built = null;
        for (int i = 0; i < 8000 && built is null; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            foreach (var e in world.TakeEvents())
                if (e is BuildingAdded { Reason: AddReason.Placed, Owner: 1 } added && world.Building(added.Id) is { } b && b.Is(weaver)) built = b;
        }
        Assert.NotNull(built);
    }

    static (MatchDecided? Decided, List<SimEvent> Events) Run(World world, int ticks)
    {
        MatchDecided? decided = null;
        var events = new List<SimEvent>();
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            foreach (var e in world.TakeEvents())
            {
                events.Add(e);
                if (e is MatchDecided d) decided ??= d;
            }
        }
        return (decided, events);
    }

    World Match(ModSet set, string? victory = null)
    {
        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, Map);
        int bavarians = set.Registry.Get("tribe", "bavarians").Id;
        var setup = MatchKit.Setup(map, (i, s) => i == 1 ? s with { Tribe = bavarians } : s) with { Victory = victory };
        Assert.Equal(SlotKind.Computer, setup.Slots[1].Kind);
        var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, map.Map));
        Assert.Empty(world.BuildWarnings);   // the banner has its transport rank for the Bavarians
        world.TakeEvents();
        return world;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(string conversion, params (string Name, string Value)[] settings)
    {
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "HillMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, "hill", Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, true);
        }
        var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "hill" });
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add, SettingValues = settings }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }
}
