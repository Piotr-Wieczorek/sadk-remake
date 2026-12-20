using Core.Game.Military;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Needs;

/// <summary>
/// The names of the computer players' build order (<see cref="IAiBuildOrder"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class AiBuildOrderNames
{
    /// <summary>
    /// The registry of the build order's decisions.
    /// </summary>
    public const string Registry = "aiBuildOrder";

    /// <summary>
    /// The base game's build order (<see cref="AiBuildOrder"/>, <c>NeedCreation::Update</c> S 0058d370).
    /// </summary>
    public const string BuildOrder = "ai.buildOrder";
}

/// <summary>
/// <c>ai.buildOrder</c>: a computer player's build order (mod-surface.md A5; <c>NeedCreation::Update</c> S 0058d370, ai-player.md
/// §3.3): when its stage goes on (0 → 4 by game time), which goods it needs on reaching a stage, and the periodic growth of
/// its construction goods (when the next growth test runs and the stock it then wants). The schedule (every 47 ticks with
/// <c>needsEnabled</c>), the stage itself, the casern placement switched on at stage 2, each need linked to the first depot,
/// the doubling of the growth's multiplier and the test <c>stock &lt; quota / max(1, needs of the good)</c> stay in
/// <see cref="NeedCreation.Update"/>. Registered by name; extend it through <see cref="AiBuildOrder"/>, the original's.
/// <para>
/// One object serves every match of the mod set: a piece keeps no state of a match (the stage and the multiplier are the
/// player's, saved with it). Asked only while a mod registers its own; the base game runs <see cref="AiBuildOrder"/>'s static
/// originals.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(AiBuildOrderNames.Registry, Pieces = true)]
public interface IAiBuildOrder
{
    /// <summary>
    /// Whether the player's build order goes on from <paramref name="stage"/> (0..3) to the next at game time
    /// <paramref name="now"/>; asked in stage order, so one update may pass several stages.
    /// </summary>
    bool Advances(AiPlayer player, int stage, float now);

    /// <summary>
    /// The goods the player needs on reaching <paramref name="stage"/> (1..4), each once per entry, into
    /// <paramref name="goods"/> (empty when asked).
    /// </summary>
    void StageNeeds(AiPlayer player, int stage, List<int> goods);

    /// <summary>
    /// The stock of the construction good <paramref name="good"/> (the tribe's construction input <paramref name="index"/>, 0
    /// or 1) the growth wants, before the division by its needs.
    /// </summary>
    int GrowthQuota(AiPlayer player, int index, int good);

    /// <summary>
    /// The game time after which the next growth test runs, at the multiplier <paramref name="multiplier"/> (1 at the
    /// activation, doubled by every test).
    /// </summary>
    float GrowthPeriod(AiPlayer player, int multiplier);
}

/// <summary>
/// The base game's build order, <see cref="AiBuildOrderNames.BuildOrder"/> (<see cref="IAiBuildOrder"/>): the original's,
/// S 0058d370, with the profile's stage times and growth period (<see cref="AiProfileDef.BuildOrder"/>).
/// <para>
/// A mod extends it by deriving from it and registering its class under the same name; a class that wraps the one before it
/// (a constructor taking <see cref="IAiBuildOrder"/>) keeps every step it does not override.
/// </para>
/// <code><![CDATA[
/// [SlotImplementation(AiBuildOrderNames.BuildOrder)]
/// public sealed class EarlySmithy(IAiBuildOrder below) : AiBuildOrder(below)
/// {
///     // the smithy's stage needs no production of every construction good, only its time
///     public override bool Advances(AiPlayer player, int stage, float now) =>
///         stage == 1 ? now > player.BuildOrder.SecondStageAfter : base.Advances(player, stage, now);
/// }
/// ]]></code>
/// <para>
/// Completeness: S 0058d370 complete (the decisions here, the schedule and the linking in <see cref="NeedCreation.Update"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation(AiBuildOrderNames.BuildOrder)]
public class AiBuildOrder : StackedPiece<AiBuildOrder, IAiBuildOrder>, IAiBuildOrder
{
    /// <summary>
    /// The base game's build order (or a mod's that replaces it).
    /// </summary>
    public AiBuildOrder() { }

    /// <summary>
    /// A build order over the one registered before it.
    /// </summary>
    protected AiBuildOrder(IAiBuildOrder below) : base(below) { }

    /// <inheritdoc/>
    public virtual bool Advances(AiPlayer player, int stage, float now) => Below?.Advances(player, stage, now) ?? OriginalAdvances(player, stage, now);

    /// <inheritdoc/>
    public virtual void StageNeeds(AiPlayer player, int stage, List<int> goods)
    {
        if (Below is { } below) below.StageNeeds(player, stage, goods);
        else OriginalStageNeeds(player, stage, goods);
    }

    /// <inheritdoc/>
    public virtual int GrowthQuota(AiPlayer player, int index, int good) => Below?.GrowthQuota(player, index, good) ?? OriginalGrowthQuota(player, index, good);

    /// <inheritdoc/>
    public virtual float GrowthPeriod(AiPlayer player, int multiplier) => Below?.GrowthPeriod(player, multiplier) ?? OriginalGrowthPeriod(player, multiplier);

    /// <summary>
    /// The original's stage tests, S 0058d370, with <c>C</c> the inputs of the tribe's construction good: 0 → 1 at a game time
    /// above 0 with two of them; 1 → 2 above <c>SecondStageAfter</c> (300 s) when the cells hold a production of every good
    /// of <c>C</c>; 2 → 3 from <c>ThirdStageAfter</c> (800 s); 3 → 4 above <c>FourthStageAfter</c> (1200 s).
    /// </summary>
    public static bool OriginalAdvances(AiPlayer player, int stage, float now)
    {
        if (player.Tribe is not { } tribe) return false;
        var c = player.System.TribeData(tribe).ConstructionInputs;
        var order = player.BuildOrder;
        switch (stage)
        {
            case 0: return now > 0.0f && c.Count >= 2;
            case 1:
                if (!(now > order.SecondStageAfter)) return false;
                var produced = new HashSet<int>();
                foreach (var cell in player.Cells.All)
                    foreach (int good in c)
                        if (cell.CountObjectsOfType(good) > 0) produced.Add(good);
                return produced.Count == c.Count;
            case 2: return now >= order.ThirdStageAfter;
            case 3: return now > order.FourthStageAfter;
            default: return false;
        }
    }

    /// <summary>
    /// The original's needs on reaching a stage, S 0058d370: 1: <c>max(1, startFrameProducerCount)</c> needs for <c>C[0]</c>,
    /// one for <c>C[1]</c>; 2: with <c>maximumSmithies</c> ≠ 0 a need per input of the level-0 soldier good of kinds 0 and 1;
    /// 3: a need per input of the tribe's second carrier; 4: with coin production and <c>maximumMints</c> ≠ 0, the coin good.
    /// </summary>
    public static void OriginalStageNeeds(AiPlayer player, int stage, List<int> goods)
    {
        if (player.Tribe is not { } tribe) return;
        var c = player.System.TribeData(tribe).ConstructionInputs;
        switch (stage)
        {
            case 1:
                int count = player.Profile?.StartFrameProducerCount ?? 1;
                for (int i = 0; i < count || i == 0; i++) goods.Add(c[0]);
                goods.Add(c[1]);
                break;
            case 2:
                if ((player.Profile?.MaximumSmithies ?? 100) != 0 && player.System.MilitaryConfig is { } config && player.GamePlayer.Tribe is { } tribeEntry)
                    for (int kind = 0; kind < 2; kind++)
                        if (SoldierTable.GetSoldier(config, tribeEntry, kind, 0)?.Entry?.Definition is GoodDef soldier)
                            foreach (int input in AiData.InputsOf(soldier)) goods.Add(input);
                break;
            case 3:
                if (tribe.SecondCarrier?.Entry?.Definition is GoodDef carrier && carrier.Costs.Count > 0)
                    foreach (int input in AiData.InputsOf(carrier)) goods.Add(input);
                break;
            case 4:
                if (player.CoinProductionEnabled && (player.Profile?.MaximumMints ?? 100) != 0) goods.Add(AiData.IdOf(tribe.SoldierUpgradeGood));
                break;
        }
    }

    /// <summary>
    /// The original's growth quota, S 0058d370: <c>trunc(territory / 32)</c> for <c>C[0]</c>, <c>trunc(territory / 16)</c> for
    /// <c>C[1]</c> (single precision, the multiplication by the reciprocal).
    /// </summary>
    public static int OriginalGrowthQuota(AiPlayer player, int index, int good)
    {
        float territory = player.Territory;
        return index switch
        {
            0 => (int)(territory * (1f / 32f)),
            1 => (int)(territory * (1f / 16f)),
            _ => 0,
        };
    }

    /// <summary>
    /// The original's growth period, S 0058d370: the multiplier times the profile's <c>RestockPeriod</c> (600 s).
    /// </summary>
    public static float OriginalGrowthPeriod(AiPlayer player, int multiplier) => multiplier * player.BuildOrder.RestockPeriod;
}
