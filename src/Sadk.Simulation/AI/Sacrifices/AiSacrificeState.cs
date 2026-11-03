using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;

namespace Core.Game.AI.Sacrifices;

/// <summary>
/// <c>ai::ai::AiSacrificeState</c> (0x30 bytes, ctor S 0059cef0; ai-player.md §3.15): what a computer player's sacrifice
/// manager knows of the world during one update. <see cref="Refresh"/> rebuilds all of it at the update's start and nothing
/// outlives the update, so nothing is saved or hashed. A mod's task may refresh it and use its tests
/// (<see cref="CanUse"/>, <see cref="Score"/>, <see cref="PickTarget"/>) for its own choice.
/// </summary>
[ModApi]
public sealed class AiSacrificeState
{
    readonly AiPlayer player;
    readonly List<int> inProgress = new();
    readonly List<int> mapSacrifices = new();

    internal AiSacrificeState(AiPlayer player) => this.player = player;

    /// <summary>
    /// +0x04: the definition of every finished sacrifice building of the player that has one (ordered, running, or spent
    /// while its output stock empties; <c>VillageSacrifice +0x10</c>), in the village's order.
    /// </summary>
    public IReadOnlyList<int> InProgress => inProgress;

    /// <summary>
    /// +0x14: the map's sacrifices for the player's tribe, empty when the map lists none for it, then the tribe's offered
    /// sacrifices of mods (<see cref="SacrificeSystem.TribeSacrifices"/>).
    /// </summary>
    public IReadOnlyList<int> MapSacrifices => mapSacrifices;

    /// <summary>
    /// +0x24: the first finished sacrifice building of the player that is ready (<c>BuildingSacrifice_IsIdle</c> S 00560c20:
    /// state 2), null for none. The manager orders at it.
    /// </summary>
    public Building? IdleBuilding { get; private set; }

    /// <summary>
    /// +0x28: an active enemy the player has spotted (<see cref="AiPlayer.HasSpottedEnemy"/>).
    /// </summary>
    public bool HasSpottedEnemy { get; private set; }

    /// <summary>
    /// +0x29: one of the player's ships is ready (<see cref="HasReadyShip"/>).
    /// </summary>
    public bool OwnShipReady { get; private set; }

    /// <summary>
    /// +0x2a: a ship of an enemy is ready.
    /// </summary>
    public bool EnemyShipReady { get; private set; }

    /// <summary>
    /// +0x2b: the player attacks or is attacked in a fight (<c>Ai_IsPlayerInvolvedInFight</c> S 0059e7f0 over
    /// <c>FightList::IsPlayerInvolved</c> S 00573ad0).
    /// </summary>
    public bool InvolvedInFight { get; private set; }

    SacrificeSystem? Sacrifices => player.World.TryGetSystem<SacrificeSystem>(out var s) ? s : null;

    /// <summary>
    /// The sacrifice definition with an original id, or null (<c>PropertiesDb::GetSacrificeProperty</c>).
    /// </summary>
    public SacrificeDef? Def(int id) => Sacrifices?.Definition(id)?.Definition as SacrificeDef;

    /// <summary>
    /// <c>AiSacrificeState::Refresh</c> S 0059cf60: over the village's sacrifice buildings (<c>NVillage::System +0xa0</c>), the
    /// player's finished ones: each definition into <see cref="InProgress"/>, the first ready one as
    /// <see cref="IdleBuilding"/>; then the four facts, and the map's list for the player's tribe.
    /// </summary>
    public void Refresh()
    {
        inProgress.Clear();
        IdleBuilding = null;
        int me = player.GamePlayer.Index;
        foreach (var b in player.Village.SacrificeBuildings)
        {
            if (b.Owner != me || !b.Finished) continue;
            if (b.Sacrifice.SacrificeDefId != -1) inProgress.Add(b.Sacrifice.SacrificeDefId);
            if (IdleBuilding is null && b.Sacrifice.State == VillageSacrifice.Ready) IdleBuilding = b;
        }
        HasSpottedEnemy = player.HasSpottedEnemy();
        OwnShipReady = HasReadyShip(false);
        EnemyShipReady = HasReadyShip(true);
        InvolvedInFight = player.World.TryGetSystem<MilitarySystem>(out var military) && military.IsPlayerInvolved(me);
        mapSacrifices.Clear();
        if (Sacrifices is { } sacrifices) mapSacrifices.AddRange(sacrifices.TribeSacrifices(me));
    }

    /// <summary>
    /// <c>AiSacrificeState::IsSacrificeInProgress</c> S 0059cde0: the definition is in <see cref="InProgress"/>.
    /// </summary>
    public bool IsInProgress(int id) => inProgress.Contains(id);

    /// <summary>
    /// <c>AiSacrificeState::CanUseSacrifice</c> S 0059ce50: not in progress, and by the category: economic needs an enemy when it
    /// is aimed at enemies (<see cref="PlayerTable.HasEnemyOf"/>); military and fight need a spotted enemy; navy a ready own ship
    /// when aimed at the owner, a ready enemy ship when aimed at enemies; an exchange is never usable here (the manager scores
    /// those, <see cref="Score"/>); another category always.
    /// </summary>
    public bool CanUse(int id)
    {
        if (IsInProgress(id)) return false;
        // [deviation: crash] S 0059ce50: a definition the registry lacks is read unchecked in the original
        if (Def(id) is not { } def) return false;
        return def.Category switch
        {
            SacrificeCategory.Economic => def.Target != SacrificeTarget.Enemies || player.System.Players.HasEnemyOf(player.GamePlayer.Index),
            SacrificeCategory.Military or SacrificeCategory.Fight => HasSpottedEnemy,
            SacrificeCategory.Navy => def.Target switch
            {
                SacrificeTarget.Owner => OwnShipReady,
                SacrificeTarget.Enemies => EnemyShipReady,
                _ => true,
            },
            SacrificeCategory.Exchange => false,
            _ => true,
        };
    }

    /// <summary>
    /// <c>AiSacrificeState::IsCategoryConditionMet</c> S 0059cb10, the start's test: military needs a spotted enemy; navy a ready
    /// own ship aimed at the owner, a ready enemy ship aimed at enemies; fight that the player is in a fight (not a spotted
    /// enemy, as <see cref="CanUse"/> asks); every other category holds.
    /// </summary>
    public bool IsCategoryConditionMet(int id)
    {
        if (Def(id) is not { } def) return false;
        return def.Category switch
        {
            SacrificeCategory.Military => HasSpottedEnemy,
            SacrificeCategory.Navy when def.Target == SacrificeTarget.Owner => OwnShipReady,
            SacrificeCategory.Navy when def.Target == SacrificeTarget.Enemies => EnemyShipReady,
            SacrificeCategory.Fight => InvolvedInFight,
            _ => true,
        };
    }

    /// <summary>
    /// <c>AiSacrificeState::IsAvailableForPlayer</c> S 0059ccc0: the definition needs research (<c>researchDuration &gt; 0</c>)
    /// the player has not done (<c>SacrificeResearch.researched</c>).
    /// </summary>
    public bool NeedsResearch(int id) =>
        Def(id) is { } def && def.ResearchDuration > 0 && Sacrifices is { } s
        && !s.PlayerData(player.GamePlayer.Index).Research.Researched.ContainsKey(id);

    /// <summary>
    /// <c>AiSacrificeState::ScoreSacrifice</c> S 0059cbc0, in single precision: <c>5 − stock of the good the sacrifice gives</c>
    /// (<see cref="GivenGood"/>) plus the smallest <c>stock / amount</c> over its cost entries in order (starting at 100), the
    /// stock being the player's.
    /// </summary>
    public float Score(int id)
    {
        if (Def(id) is not { } def) return 0f;
        float bonus = 5f - (float)player.Stock(GivenGood(def));
        float min = 100f;
        foreach (var cost in def.Costs)
        {
            float ratio = (float)player.Stock(AiData.IdOf(cost.Good)) / (float)cost.Amount;
            if (ratio < min) min = ratio;
        }
        return min + bonus;
    }

    /// <summary>
    /// <c>SacrificeProperty::GetGiveGoodsEffectGoodId</c> S 005565e0: the good of the first effect of type
    /// <c>FunctionGoodExchange</c> (1001) in <see cref="SacrificeDef.Effects"/>. The remake looks at the named effects next (a
    /// mod's <c>sacrifice.functionGoodExchange</c> with its <c>good</c>). Without one the original returns what its register
    /// holds: the number of effect rows, which the score then reads as a good id; with no rows at all a stale value, here −1
    /// (no good) [deviation].
    /// </summary>
    public int GivenGood(SacrificeDef def)
    {
        foreach (var e in def.Effects)
            if (e.Type == SacrificeEffectType.FunctionGoodExchange) return e.Good is { } g ? AiData.IdOf(g) : e.Arg1;
        foreach (var use in def.NamedEffects)
            if (use.Use == "sacrifice.functionGoodExchange" && use.Get("good") is { } key && player.World.Registry is { } r
                && r.TryGet(BaseKinds.Good, key, out var good))
                return good.Id;
        return def.Effects.Count > 0 ? def.Effects.Count : -1;
    }

    /// <summary>
    /// <c>AiSacrificeState::PickRandomTargetPlayer</c> S 0059d120: the candidates by the category, players in slot order:
    /// economic every active enemy (<see cref="AiPlayer.IsEnemy"/>); military every active enemy the player has spotted; navy the
    /// owner of every ready enemy ship in the navy's order (a player with more ready ships is more likely); fight every active
    /// enemy the player attacks or is attacked by (<c>FightList::IsPlayerAttackingPlayer</c> S 005738c0, both ways); then one
    /// logic random number picks one (<c>rand % count</c>). [deviation: crash] S 0059d120: with no candidate the original divides
    /// by zero; here −1, no random number is drawn and the manager does not start the sacrifice.
    /// </summary>
    public int PickTarget(int id)
    {
        if (Def(id) is not { } def) return -1;
        var players = player.System.Players;
        var candidates = new List<int>();
        switch (def.Category)
        {
            case SacrificeCategory.Economic:
                for (int i = 0; i < PlayerTable.SlotCount; i++)
                    if (players[i].Active && player.IsEnemy(i)) candidates.Add(i);
                break;
            case SacrificeCategory.Military:
                for (int i = 0; i < PlayerTable.SlotCount; i++)
                    if (players[i].Active && player.IsEnemy(i) && player.GamePlayer.HasSpotted(i)) candidates.Add(i);
                break;
            case SacrificeCategory.Navy:
                if (player.World.TryGetSystem<NavySystem>(out var navy))
                    foreach (var ship in navy.Ships)
                        if (player.IsEnemy(ship.Owner) && IsReady(ship)) candidates.Add(ship.Owner);
                break;
            case SacrificeCategory.Fight:
                if (player.World.TryGetSystem<MilitarySystem>(out var military))
                {
                    int me = player.GamePlayer.Index;
                    for (int i = 0; i < PlayerTable.SlotCount; i++)
                        if (players[i].Active && player.IsEnemy(i)
                            && (military.IsPlayerAttacking(me, i) || military.IsPlayerAttacking(i, me)))
                            candidates.Add(i);
                }
                break;
        }
        if (candidates.Count == 0) return -1;
        return candidates[(int)(player.World.Random.Next() % (uint)candidates.Count)];
    }

    /// <summary>
    /// <c>AiSacrificeState::HasReadyShip</c> S 0059cd20: a ship of the navy's list, the player's own or (with
    /// <paramref name="enemy"/>) an enemy's, that is ready (<see cref="IsReady"/>).
    /// </summary>
    public bool HasReadyShip(bool enemy)
    {
        if (!player.World.TryGetSystem<NavySystem>(out var navy)) return false;
        int me = player.GamePlayer.Index;
        foreach (var ship in navy.Ships)
            if ((enemy ? player.IsEnemy(ship.Owner) : ship.Owner == me) && IsReady(ship)) return true;
        return false;
    }

    /// <summary>
    /// <c>AiSacrifice_IsShipReady</c> S 0059cb70: the ship is built (both remaining-work values ≤ 0) and assigned to a route
    /// (the movement's route reference, +0x80, holds an id).
    /// </summary>
    public static bool IsReady(Ship ship) => ship.Finished && ship.Movement.Route.IsValid;
}
