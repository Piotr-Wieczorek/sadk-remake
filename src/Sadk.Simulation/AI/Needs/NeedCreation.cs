using Sadk.Engine.Simulation;

namespace Core.Game.AI.Needs;

/// <summary>
/// <c>NAI::NeedCreation</c> (ai-player.md §3.3; <c>Update</c> S 0058d370, read 2026-10-16): the build order. Every 47 ticks,
/// with <c>needsEnabled</c>, the stages 0 → 4 by game time and the periodic growth of the construction goods; every need made
/// here is attached to the player's first depot.
/// </summary>
public sealed class NeedCreation
{
    readonly AiPlayer player;

    internal NeedCreation(AiPlayer player) => this.player = player;

    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the stage, 0..4.
    /// </summary>
    public int Stage { get; internal set; }

    /// <summary>
    /// +0x10: 1 at activation, doubled at every growth test.
    /// </summary>
    public int PeriodMultiplier { get; internal set; } = 1;

    /// <summary>The game time of the stage changes and the growth period, in seconds; the original's constants by default,
    /// for a mod's task to set (not saved: the task sets them every tick).</summary>
    public float SmithyStageTime { get; set; } = 300f;   // stage 1 → 2
    public float CarrierStageTime { get; set; } = 800f;  // stage 2 → 3
    public float MintStageTime { get; set; } = 1200f;    // stage 3 → 4
    public float GrowthPeriod { get; set; } = 600f;

    /// <summary>
    /// <c>NeedCreation::Init_10One_0CZero_Activate</c>.
    /// </summary>
    internal void Activate()
    {
        PeriodMultiplier = 1;
        Stage = 0;
        Active = true;
    }

    /// <summary>
    /// S 0058d370 with <c>C</c> = the inputs of the tribe's construction good and <c>depot</c> =
    /// <c>Player::FindFirstDepotBuilding</c> (the first building of the mirror with the depot flag):
    /// <list type="bullet">
    /// <item><description>0 → 1 at a game time above 0: <c>max(1, startFrameProducerCount)</c> needs for <c>C[0]</c>, one for
    /// <c>C[1]</c>;</description></item>
    /// <item><description>1 → 2 above {SmithyStageTime} s when the cells hold a production of every good of <c>C</c>: with
    /// <c>maximumSmithies</c> ≠ 0 a need per input of the level-0 soldier good of kinds 0 and 1; the casern placement
    /// enabled;</description></item>
    /// <item><description>2 → 3 from {CarrierStageTime} s: a need per input of the tribe's second carrier;</description></item>
    /// <item><description>3 → 4 above {MintStageTime} s: with coin production and <c>maximumMints</c> ≠ 0, a need for the coin
    /// good;</description></item>
    /// <item><description>above <c>periodMultiplier · 600</c> s (then doubled): for <c>C[0]</c> and <c>C[1]</c> a need when the
    /// stock is below <c>trunc(territory / 32)</c> resp. <c>trunc(territory / 16)</c> divided by <c>max(1, needs of the
    /// good)</c>.</description></item>
    /// </list>
    /// [deviation: crash] S 0058d370: the original links the stage-1 needs of <c>C[0]</c> to the depot unchecked; here a missing depot
    /// leaves them unattached
    /// as every other branch does.
    /// The decisions (when a stage goes on, its needs, the growth's period and quota) are <c>ai.buildOrder</c>'s
    /// (<see cref="IAiBuildOrder"/>) while a mod registers one, the original's (<see cref="AiBuildOrder"/>'s statics) otherwise.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void Update()
    {
        if (!player.NeedsEnabled || player.Tribe is not { } tribe) return;
        float now = player.Now;
        var depot = player.Buildings.Values.FirstOrDefault(b => b.IsDepot);
        var c = player.System.TribeData(tribe).ConstructionInputs;
        var piece = player.System.BuildOrderPiece;
        void Add(int good)
        {
            var n = player.AddNeed(good);
            if (depot is not null) AiPlayer.LinkBuildingNeed(depot, n);
        }
        // the four stage tests in the original's order: one update may pass several
        for (int stage = 0; stage < 4; stage++)
        {
            if (Stage != stage || !(piece is null ? AiBuildOrder.OriginalAdvances(player, stage, now) : piece.Advances(player, stage, now)))
                continue;
            Stage = stage + 1;
            stageGoods.Clear();
            if (piece is null) AiBuildOrder.OriginalStageNeeds(player, Stage, stageGoods);
            else piece.StageNeeds(player, Stage, stageGoods);
            foreach (int good in stageGoods) Add(good);
            if (Stage == 2) EnableCasernPlacement();
        }
        float period = piece is null ? AiBuildOrder.OriginalGrowthPeriod(player, PeriodMultiplier) : piece.GrowthPeriod(player, PeriodMultiplier);
        if (period < now && c.Count >= 2)
        {
            int quota0 = piece is null ? AiBuildOrder.OriginalGrowthQuota(player, 0, c[0]) : piece.GrowthQuota(player, 0, c[0]);
            int needs0 = Math.Max(1, player.CountNeedsOfType(c[0]));
            int quota1 = piece is null ? AiBuildOrder.OriginalGrowthQuota(player, 1, c[1]) : piece.GrowthQuota(player, 1, c[1]);
            int needs1 = Math.Max(1, player.CountNeedsOfType(c[1]));
            PeriodMultiplier *= 2;
            if (player.Stock(c[0]) < quota0 / needs0) Add(c[0]);
            if (player.Stock(c[1]) < quota1 / needs1) Add(c[1]);
        }
    }

    // the goods of a stage the build order names (AiBuildOrder.StageNeeds): scratch, cleared before each use and read
    // only in the same call; the list is kept so the call allocates nothing; not state, not saved, not hashed
    readonly List<int> stageGoods = new();

    /// <summary>
    /// <c>Casern.placementEnabled</c> (MilitarySystem +0x268): switches the military half's casern placement on (§3.10,
    /// <see cref="Military.CasernPlacement.Update"/>).
    /// </summary>
    void EnableCasernPlacement() => player.CasernPlacementEnabled = true;

    /// <summary>
    /// <c>NeedCreation::Store</c> S 0058d2d0: the tag <c>AI NeedCreation</c> v0, active, the stage, the period multiplier.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI NeedCreation", 0);
        w.Bool(Active);
        w.Int32(Stage);
        w.Int32(PeriodMultiplier);
    }

    /// <summary>
    /// <c>NeedCreation::Load</c> S 0058d320.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI NeedCreation", 0);
        Active = r.Bool();
        Stage = r.Int32();
        PeriodMultiplier = r.Int32();
    }
}
