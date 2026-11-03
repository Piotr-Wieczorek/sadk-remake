using Core.Game.Military;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Content;

namespace Core.Game.AI.Military;

/// <summary>
/// The state the weapon and coin production modules share (<c>AiProduction_Activate</c> S 00598880; ai-player.md §3.10): +0x08
/// active, +0x0c the needs added (the time step's multiplier), +0x10 the game time the last step was taken from.
/// </summary>
public abstract class ProductionModule
{
    /// <summary>
    /// The seconds of game time per added need that must pass before the next (<c>FMUL [0x007ea018]</c>, 600.0).
    /// </summary>
    public const float StepSeconds = 600f;

    private protected readonly AiPlayer Player;

    private protected ProductionModule(AiPlayer player) => Player = player;

    /// <summary>
    /// +0x08: active (set by the activation, cleared by the deactivation; the update does not test it).
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the needs added (1 after the activation): the next one waits this many <see cref="StepSeconds"/>.
    /// </summary>
    public int NeedsAdded { get; internal set; }

    /// <summary>
    /// +0x10: the game time the waiting is counted from.
    /// </summary>
    public float LastNeedTime { get; internal set; }

    /// <summary>
    /// <c>AiProduction_Activate</c> S 00598880: one need counted, active.
    /// </summary>
    internal void Activate()
    {
        NeedsAdded = 1;
        Active = true;
    }

    /// <summary>
    /// <c>Generic_ClearByte08</c> S 0058c1d0 from <c>MilitarySystem::Deactivate</c> S 00585970: not active.
    /// </summary>
    internal void Deactivate() => Active = false;

    /// <summary>
    /// The walk both updates share over the player's productions of <paramref name="good"/> (ascending Unique): each counts 1.0
    /// toward <c>Count</c>; one whose AI building has every need served (<c>Building::AreAllNeedsServed</c> S 00596d00) and
    /// whose village building has workers adds its productivity (<c>Statistics::GetProductivity</c> S 005373b0, −1 without an
    /// entry) to <c>Sum</c> and is productive at 0.1 or more (a double constant: <c>FCOMP [0x007db630]</c>); every other one
    /// makes the walk not all productive, and an unproductive one of the first kind is remembered (the last such one).
    /// </summary>
    private protected (float Count, float Sum, bool AllProductive, AiBuilding? Unproductive) Walk(int good)
    {
        float count = 0f, sum = 0f;
        bool all = true;
        AiBuilding? unproductive = null;
        var stats = Player.World.TryGetSystem<StatisticsSystem>(out var s) ? s : null;
        foreach (var p in Player.Productions.Values)
        {
            if (p.GoodId != good) continue;
            count += 1.0f;
            // [deviation: crash] S 00598640 / S 00598950: the original resolves the production's building unchecked
            if (p.Building is { } b && b.Needs.All(n => n.Production is not null) && b.Village is { WorkerCount: > 0 } v)
            {
                float value = stats?.Productivity.Get(VillageSystem.Unique(v)) ?? -1f;
                sum = value + sum;
                if ((double)value >= 0.1) continue;
                unproductive = b;
            }
            all = false;
        }
        return (count, sum, all, unproductive);
    }

    /// <summary>
    /// The time step both updates share: when <see cref="NeedsAdded"/> · <see cref="StepSeconds"/> is below the game time since
    /// <see cref="LastNeedTime"/> (single precision), that time moves up by it and the step is taken.
    /// </summary>
    private protected bool TakeStep()
    {
        float now = Player.Now;
        float step = NeedsAdded * StepSeconds;
        if (!(step < now - LastNeedTime)) return false;
        LastNeedTime = now - step;
        return true;
    }

    /// <summary>
    /// A new need of <paramref name="good"/> (<c>Player::AddNeed</c> S 005841e0), attached to the first depot of the player's
    /// first AI cell when that cell has one (<c>NAI_LinkBuildingNeed</c> S 00597860).
    /// </summary>
    private protected void AddNeedAtFirstDepot(int good)
    {
        // the original takes the first cell unchecked; the AI tick runs this only with cells (AiTaskNames.Cells)
        var depot = Player.Cells.All.Count > 0 && Player.Cells.All[0].Depots.Count > 0 ? Player.Cells.All[0].Depots[0] : null;
        var need = Player.AddNeed(good);
        if (depot is not null) AiPlayer.LinkBuildingNeed(depot, need);
    }
}

/// <summary>
/// <c>NAI::WeaponProduction</c> (ai-player.md §3.10): the computer player's smithies.
/// </summary>
public sealed class WeaponProduction : ProductionModule
{
    internal WeaponProduction(AiPlayer player) : base(player) { }

    /// <summary>
    /// <c>NAI::WeaponProduction::Update</c> S 00598950 (every 631 ticks, not in need stage 1): for both soldier kinds, for each good
    /// of the level-0 soldier's recipe in order, the walk over its productions (<see cref="ProductionModule.Walk"/>). Not all
    /// productive: the remembered unproductive building requests its missing inputs
    /// (<see cref="AiPlayer.RequestMissingInputs"/>). All productive, fewer than the profile's <c>MaximumSmithies</c>
    /// (the count truncated) and the time step taken: one need counted, and when the average productivity is 0.9 or more (a
    /// double constant) or the stocked soldiers are fewer than <c>trunc(territory / 48) / max(1, needs of the good)</c>, one
    /// more and a need of the good at the first depot.
    /// </summary>
    internal void Update()
    {
        if (Player.NeedCreation.Stage == 1) return;
        var config = Player.Village.MilitaryConfig;
        // [deviation: crash] S 00598950: a player without a tribe or a profile faults in the original; nothing here
        if (Player.GamePlayer.Tribe is not { } tribe || Player.Profile is not { } profile) return;
        for (int kind = 0; kind < 2; kind++)
        {
            if (SoldierTable.GetSoldier(config, tribe, kind, 0)?.Entry?.Definition is not GoodDef soldier) continue;
            for (int i = 0; i < soldier.Costs.Count; i++)
            {
                int good = AiData.IdOf(soldier.Costs[i].Good);
                var (count, sum, all, unproductive) = Walk(good);
                if (!all)
                {
                    if (unproductive is not null) Player.RequestMissingInputs(unproductive);
                    continue;
                }
                if ((int)count >= profile.MaximumSmithies || !TakeStep()) continue;
                int quota = (int)(Player.Territory / 48f);
                int needs = Player.CountNeedsOfType(good);
                int divisor = needs >= 1 ? needs : 1;
                NeedsAdded++;
                float average = sum / count;
                if (!((double)average >= 0.9) && Player.StockedSoldiers() >= quota / divisor) continue;
                NeedsAdded++;
                AddNeedAtFirstDepot(good);
            }
        }
    }
}

/// <summary>
/// <c>NAI::CoinProduction</c> (ai-player.md §3.10): the computer player's mints.
/// </summary>
public sealed class CoinProduction : ProductionModule
{
    internal CoinProduction(AiPlayer player) : base(player) { }

    /// <summary>
    /// <c>NAI::CoinProduction::Update</c> S 00598640 (every 647 ticks, from need stage 4, with the coin production switch): the
    /// walk over the productions of the tribe's coin good (<c>TribeProperty+0xb8</c>). Not all productive: the remembered
    /// unproductive building requests its missing inputs. All productive, fewer than the profile's <c>MaximumMints</c> and the time
    /// step taken: one need counted, and when the average productivity is 0.9 or more, one more and a need of the coin good at
    /// the first depot.
    /// </summary>
    internal void Update()
    {
        if (Player.NeedCreation.Stage < 4 || !Player.CoinProductionEnabled) return;
        if (Player.Profile is not { } profile) return;   // [deviation: crash] S 00598640: no profile faults in the original
        int coin = AiData.IdOf(Player.Tribe?.SoldierUpgradeGood);
        var (count, sum, all, unproductive) = Walk(coin);
        if (!all)
        {
            if (unproductive is not null) Player.RequestMissingInputs(unproductive);
            return;
        }
        if ((int)count >= profile.MaximumMints || !TakeStep()) return;
        NeedsAdded++;
        float average = sum / count;
        if (!((double)average >= 0.9)) return;
        NeedsAdded++;
        AddNeedAtFirstDepot(coin);
    }
}
