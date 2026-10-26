using Core.Game.Village;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

// The statistics' schedule (NLogic::Statistics::Update S 00537ba0, read 2026-10-16; players-victory.md §3.11): the tick-0
// activation, the productivity decay and the five sampling phases of every 600-tick period. The statistics are not part of
// the original's lockstep checksum (nGame::System::ComputeChecksum S 00784080 has no statistics section): everything here is
// in the full state hash only.
/// <summary>
/// Step 15: statistics, when initialised (<c>NLogic::Statistics::Update</c> S 00537ba0).
/// </summary>
[SimSystem("core.game.statistics", After = "core.game.navy")]
public sealed partial class StatisticsSystem : SimSystem, IStatisticsView
{
    /// <summary>
    /// The sampling period in ticks (<c>tick % 600</c>, S 00537ba0).
    /// </summary>
    public static int Period => 600;

    readonly PlayerStatistics[] players = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new PlayerStatistics()).ToArray();

    /// <summary>
    /// +0x08: set by <c>Statistics::Init</c> S 00537a60 at the set-up (<c>InitSubsystems</c>); the logic tick updates the
    /// statistics only while it is set.
    /// </summary>
    public bool Initialized { get; private set; }

    /// <summary>
    /// A player's statistics (+0x18, eight records made by <c>Init</c>).
    /// </summary>
    public PlayerStatistics this[int player] => players[player];

    /// <summary>
    /// <c>Statistics::Init</c> S 00537a60: the eight records exist, the productivity map is empty, initialised.
    /// </summary>
    public override void Start(MatchSetup setup) => Initialized = true;

    /// <summary>
    /// The phase of a tick within the sampling period as <c>Statistics::Update</c> computes it: the counter converted to a
    /// float and back (<c>(uint)(float)tick % 600</c>), which differs from <c>tick % 600</c> only above 2^24 ticks.
    /// </summary>
    public static uint PhaseOf(int tick) => unchecked((uint)(long)(float)tick) % (uint)Period;

    /// <summary>
    /// <c>Statistics::Update</c> S 00537ba0, step 15 of the logic tick, while <see cref="Initialized"/>:
    /// <list type="number">
    /// <item><description>at tick 0 (the float counter equal to 0): for every active player slot, a record that is still active
    /// is deactivated, then activated (<see cref="PlayerStatistics.Activate"/>: counters 0, every good and job of the tribe
    /// seeded with <c>[0]</c>);</description></item>
    /// <item><description>phase 0: the productivity decay (<see cref="Village.Kernels.ProductivityTable.Decay"/>), then the
    /// territory sample: series 0 = the territory percent and <see cref="PlayerStatistics.RegionSize"/> = the owned land cells,
    /// then <see cref="PlayerStatistics.CommitSamplePeriod"/> for every active record;</description></item>
    /// <item><description>phase 1: series 3 = the stored goods, series 5 = the coin counter;</description></item>
    /// <item><description>phase 2: series 1 = the buildings;</description></item>
    /// <item><description>phase 3: series 2 = the population, series 4 = the military strength;</description></item>
    /// <item><description>phase 4: series 6 = the average productivity.</description></item>
    /// </list>
    /// Only active records are sampled; the samplers are in <c>StatisticsSystem.Samplers.cs</c>.
    /// </summary>
    public override void Update()
    {
        if (!Initialized) return;
        int tick = World.Tick;
        if ((float)tick == 0f)
        {
            var table = World.System<PlayerTable>();
            for (int i = 0; i < PlayerTable.SlotCount; i++)
            {
                if (!table[i].Active) continue;
                if (players[i].Active) players[i].Deactivate();
                players[i].Activate(table[i].TribeDef);
            }
        }
        switch (PhaseOf(tick))
        {
            case 0:
                DecayProductivity();
                var cells = new int[PlayerTable.SlotCount];
                var percent = ComputeTerritoryShare(cells);
                for (int i = 0; i < players.Length; i++)
                {
                    if (!players[i].Active) continue;
                    Sample(i, 0, percent[i]);
                    players[i].RegionSize = cells[i];
                }
                for (int i = 0; i < players.Length; i++)
                    if (players[i].Active)
                    {
                        players[i].CommitSamplePeriod();
                        World.Emit(new StatisticsSampled(i, 7, players[i].KillCount));
                    }
                break;
            case 1:
                var stored = SumStoredGoodsPerPlayer();
                for (int i = 0; i < players.Length; i++)
                    if (players[i].Active)
                    {
                        Sample(i, 3, stored[i]);
                        Sample(i, 5, players[i].CoinCount);
                    }
                break;
            case 2:
                var buildings = CountBuildingsPerPlayer();
                for (int i = 0; i < players.Length; i++)
                    if (players[i].Active) Sample(i, 1, buildings[i]);
                break;
            case 3:
                var population = CountPopulationPerPlayer();
                var strength = ComputeMilitaryStrengthPerPlayer();
                for (int i = 0; i < players.Length; i++)
                    if (players[i].Active)
                    {
                        Sample(i, 2, population[i]);
                        Sample(i, 4, strength[i]);
                    }
                break;
            case 4:
                var productivity = ComputeAverageProductivityPerPlayer();
                for (int i = 0; i < players.Length; i++)
                    if (players[i].Active) Sample(i, 6, productivity[i]);
                break;
        }
    }

    void Sample(int player, int series, int value)
    {
        players[player].AddSample(series, value);
        World.Emit(new StatisticsSampled(player, series, value));
    }

    /// <summary>
    /// The productivity part of phase 0: entries of finished buildings lose 0.05 (not below 0), entries of buildings that no
    /// longer exist are erased (<see cref="Village.Kernels.ProductivityTable.Decay"/>).
    /// </summary>
    void DecayProductivity()
    {
        var village = World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        Productivity.Decay(id => village?.ById(new EntityId(unchecked((long)id))) is { } b ? b.Finished : null);
    }

    bool IStatisticsView.IsActive(int player) => PlayerTable.IsSlot(player) && players[player].Active;

    IReadOnlyList<int> IStatisticsView.Series(int player, int series) =>
        PlayerTable.IsSlot(player) && series is >= 0 and < 8 ? players[player].Series(series) : Array.Empty<int>();

    int IStatisticsView.LatestValue(int player, int series) =>
        PlayerTable.IsSlot(player) && series is >= 0 and < 8 ? players[player].LatestValue(series) : 0;

    IReadOnlyList<int>? IStatisticsView.History(int player, RegistryEntry good) => PlayerTable.IsSlot(player) ? players[player].History(good) : null;

    int IStatisticsView.CoinCount(int player) => PlayerTable.IsSlot(player) ? players[player].CoinCount : 0;

    int IStatisticsView.KillCount(int player) => PlayerTable.IsSlot(player) ? players[player].KillCount : 0;

    int IStatisticsView.RegionSize(int player) => PlayerTable.IsSlot(player) ? players[player].RegionSize : 0;

    bool IStatisticsView.TryGetProductivity(EntityId building, out float productivity) =>
        Productivity.TryGet(unchecked((ulong)building.Value), out productivity);

    /// <summary>
    /// The full state only (the original's checksum has no statistics): initialised, the productivity table, the eight
    /// records (<c>"LogicStatistics"</c> v2's order, S 00537280).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        Productivity.WriteChecksum(w);
        foreach (var p in players) p.WriteState(w);
    }
}
