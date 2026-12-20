using Core.Game.Military;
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
    /// </summary>
    internal void Update()
    {
        if (!player.NeedsEnabled || player.Tribe is not { } tribe) return;
        float now = player.Now;
        var depot = player.Buildings.Values.FirstOrDefault(b => b.IsDepot);
        var c = player.System.TribeData(tribe).ConstructionInputs;
        void Add(int good)
        {
            var n = player.AddNeed(good);
            if (depot is not null) AiPlayer.LinkBuildingNeed(depot, n);
        }
        if (now > 0.0f && Stage == 0 && c.Count >= 2)
        {
            Stage = 1;
            int count = player.Profile?.StartFrameProducerCount ?? 1;
            for (int i = 0; i < count || i == 0; i++) Add(c[0]);
            Add(c[1]);
        }
        if (now > SmithyStageTime && Stage == 1)
        {
            var produced = new HashSet<int>();
            foreach (var cell in player.Cells.All)
                foreach (int good in c)
                    if (cell.CountObjectsOfType(good) > 0) produced.Add(good);
            if (produced.Count == c.Count)
            {
                Stage = 2;
                if ((player.Profile?.MaximumSmithies ?? 100) != 0 && player.System.MilitaryConfig is { } config && player.GamePlayer.Tribe is { } tribeEntry)
                    for (int kind = 0; kind < 2; kind++)
                        if (SoldierTable.GetSoldier(config, tribeEntry, kind, 0)?.Entry?.Definition is Sadk.Engine.Content.GoodDef soldier)
                            foreach (int input in AiData.InputsOf(soldier)) Add(input);
                EnableCasernPlacement();
            }
        }
        if (now >= CarrierStageTime && Stage == 2)
        {
            Stage = 3;
            if (tribe.SecondCarrier?.Entry?.Definition is Sadk.Engine.Content.GoodDef carrier && carrier.Costs.Count > 0)
                foreach (int input in AiData.InputsOf(carrier)) Add(input);
        }
        if (now >= MintStageTime && Stage == 3)
        {
            Stage = 4;
            if (player.CoinProductionEnabled && (player.Profile?.MaximumMints ?? 100) != 0) Add(AiData.IdOf(tribe.SoldierUpgradeGood));
        }
        if (PeriodMultiplier * GrowthPeriod < now && c.Count >= 2)
        {
            float territory = player.Territory;
            int quota0 = (int)(territory * (1f / 32f));
            int needs0 = Math.Max(1, player.CountNeedsOfType(c[0]));
            int quota1 = (int)(territory * (1f / 16f));
            int needs1 = Math.Max(1, player.CountNeedsOfType(c[1]));
            PeriodMultiplier *= 2;
            if (player.Stock(c[0]) < quota0 / needs0) Add(c[0]);
            if (player.Stock(c[1]) < quota1 / needs1) Add(c[1]);
        }
    }

    /// <summary>
    /// <c>Casern.placementEnabled</c> (MilitarySystem +0x268): switches the military half's casern placement on (§3.10,
    /// <see cref="Military.CasernPlacement.Update"/>).
    /// </summary>
    void EnableCasernPlacement() => player.CasernPlacementEnabled = true;

    /// <summary>
    /// <c>NeedCreation::Store</c> S 0058d2d0: the tag <c>AI NeedCreation</c> v0, active, the stage, the period multiplier.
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
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI NeedCreation", 0);
        Active = r.Bool();
        Stage = r.Int32();
        PeriodMultiplier = r.Int32();
    }
}
