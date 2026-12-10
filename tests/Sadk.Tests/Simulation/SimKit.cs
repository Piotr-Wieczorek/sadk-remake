using Core.Game;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// What the simulation tests share: catalogs of core.game and the test commands and systems (the <c>SimTestTypes</c>
/// assembly, owner <c>test</c>, handed over by type with <see cref="SimulationSource.Of"/>), and offline hosts.
/// </summary>
static class SimKit
{
    /// <summary>
    /// A tick interval that is exact in binary, so tick counts follow from the arithmetic without rounding.
    /// </summary>
    public static double Interval => 0.125;

    public static SimulationSource CoreGame => new("core.game", new[] { typeof(PlayerTable).Assembly }, BuiltIn: true);

    /// <summary>
    /// The test mod rulelayers' simulation assembly (tests/TestMods/RuleLayersMod): two layers over core.game's rules, each
    /// switched by a match setting.
    /// </summary>
    public static SimulationSource RuleLayers => new("rulelayers", new[] { typeof(global::RuleLayers.RuleLayersMod).Assembly });

    /// <summary>
    /// The builderprofession mod's simulation assembly (src/Mods/BuilderProfession).
    /// </summary>
    public static SimulationSource BuilderProfession => new("builderprofession", new[] { typeof(global::BuilderProfession.BuilderProfessionMod).Assembly });

    /// <summary>
    /// The navalcombatfix mod's simulation assembly (src/Mods/NavalCombatFix/Simulation).
    /// </summary>
    public static SimulationSource NavalCombatFix => new("navalcombatfix", new[] { typeof(global::NavalCombatFix.NavalCombatFixMod).Assembly });

    public static SimulationSource Test => SimulationSource.Of("test", typeof(Note), typeof(Recorder), typeof(Wide), typeof(Later));

    public static SimulationCatalog Catalog(params SimulationSource[] sources)
    {
        var c = Build(sources);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    /// <summary>
    /// <paramref name="settings"/> (new ones when null) with core.game's settings declared as its mod declares them when it
    /// loads (<see cref="CoreGameMod.OnLoad"/>: <see cref="CoreGameMatchSettings"/>); already declared, they stay as they are.
    /// </summary>
    public static Sadk.Engine.Mods.ModSettings CoreGameSettings(Sadk.Engine.Mods.ModSettings? settings = null)
    {
        settings ??= new Sadk.Engine.Mods.ModSettings();
        if (!settings.Has($"core.game.{CoreGameMatchSettings.LongWaterStreets}")) settings.Declare("core.game", new CoreGameMatchSettings());
        return settings;
    }

    /// <summary>
    /// <see cref="SimulationCatalog.Build"/> as a mod set builds it: a set with core.game has core.game's settings declared
    /// (<see cref="CoreGameSettings"/>; its rule switches need them), added to <paramref name="settings"/>.
    /// </summary>
    public static SimulationCatalog Build(IEnumerable<SimulationSource> sources, Sadk.Engine.Mods.ModSettings? settings = null,
        IReadOnlyList<(string Id, string Version)>? matchSet = null, IReadOnlyList<(string Id, string Hash)>? contentHashes = null)
    {
        var list = sources.ToList();
        return SimulationCatalog.Build(list, list.Any(s => s.Owner == "core.game") ? CoreGameSettings(settings) : settings, matchSet, contentHashes);
    }

    static readonly Lazy<SimulationCatalog> CoreGameCatalog = new(() => Catalog(CoreGame));

    /// <summary>
    /// The work behaviour core.game alone gives a building type (<see cref="Core.Game.Work.IWorkBehaviour"/>), for the kernels'
    /// tests without a world.
    /// </summary>
    public static Core.Game.Work.IWorkBehaviour WorkOf(Sadk.Engine.Content.BuildingDef type) =>
        CoreGameCatalog.Value.Named.TryGet<Core.Game.Work.IWorkBehaviour>(Sadk.Engine.Content.WorkBehaviourNames.Registry,
            Sadk.Engine.Content.WorkBehaviourNames.Of(type), out var work) ? work : throw new KeyNotFoundException(type.Name);

    public static SimHostOptions Options(double interval = 0.125) => new() { TickInterval = interval, Fences = true };

    /// <summary>
    /// core.game and the test types, players 0 and 1, offline.
    /// </summary>
    public static (World World, SimHost Host, OfflineTransport Transport) Offline(MatchSetup? setup = null, double interval = 0.125)
    {
        var catalog = Catalog(CoreGame, Test);
        var world = new World(catalog, setup ?? new MatchSetup { Players = new[] { 0, 1 } });
        var transport = new OfflineTransport(catalog.Commands);
        return (world, new SimHost(world, transport, Options(interval)), transport);
    }

    public static IEnumerable<SimEvent> Events(IEnumerable<TickRecord> records) => records.SelectMany(r => r.Events.ToArray());
}

/// <summary>
/// A transport for the tests: boundary commands by net tick, a gate that can be closed, what it was told.
/// </summary>
sealed class ScriptedTransport : ICommandTransport
{
    public Dictionary<int, List<ScheduledCommand>> AtNetTick { get; } = new();
    public Func<NetTickState, bool> Gate { get; set; } = _ => true;
    public List<(int NetTick, int Tick, uint Checksum)> Ended { get; } = new();
    public uint? Started { get; private set; }

    public void Start(NetTickState state, uint checksum) => Started = checksum;
    public void Pump(NetTickState state) { }
    public SubmitResult Submit(int sender, IGameCommand command) => SubmitResult.Dropped("scripted");
    public void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into) { }
    public bool CanAdvance(NetTickState state) => Gate(state);

    public void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into)
    {
        if (AtNetTick.TryGetValue(state.NetTick, out var list)) foreach (var c in list) into.Add(c);
    }

    public void EndNetTick(NetTickState state, uint checksum) => Ended.Add((state.NetTick, state.Tick, checksum));
    public bool Local { get; set; }
    public string? Waiting => "the script";
    public string? Hang => null;
}
