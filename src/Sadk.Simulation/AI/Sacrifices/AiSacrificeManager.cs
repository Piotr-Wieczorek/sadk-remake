using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;

namespace Core.Game.AI.Sacrifices;

/// <summary>
/// <c>ai::ai::AiSacrificeManager</c> (0x10 bytes, ctor S 00589c00 from <c>Player::ctor</c>; ai-player.md §3.15): a computer
/// player's sacrifices. Row 14 of <c>Player::Update</c> S 00582af0 runs <see cref="Update"/> every 647 ticks while the player's
/// <c>sacrificesEnabled</c> is set (the base task <see cref="AiTaskNames.Sacrifices"/>). The manager keeps nothing between
/// updates (its +0x0c byte is cleared by the ctor and never read), so it is neither saved nor hashed. Its steps are public: a
/// mod's task that replaces or wraps <see cref="AiTaskNames.Sacrifices"/> orders through <see cref="TryOrder"/> and starts
/// through <see cref="StartReady"/> as the original does.
/// </summary>
[ModApi]
public sealed class AiSacrificeManager
{
    readonly AiPlayer player;

    internal AiSacrificeManager(AiPlayer player)
    {
        this.player = player;
        State = new AiSacrificeState(player);
    }

    /// <summary>
    /// +0x08: the state, rebuilt at the start of every update.
    /// </summary>
    public AiSacrificeState State { get; }

    SacrificeSystem? Sacrifices => player.World.TryGetSystem<SacrificeSystem>(out var s) ? s : null;

    /// <summary>
    /// <c>AiSacrificeManager::Update</c> S 0058a4a0: the state refreshed, the best scored exchange ordered
    /// (<see cref="OrderBestScored"/>), a favourite or random one ordered (<see cref="OrderRandom"/>), the ready ones started
    /// (<see cref="StartReady"/>). Both orders aim at the same building, the state's idle one as it was refreshed: once the first
    /// order is placed there, the second finds it busy (<see cref="SacrificeSystem.CheckCanOrder"/> 1) and only adds its needs or
    /// starts a research.
    /// </summary>
    public void Update()
    {
        if (Sacrifices is null) return;
        State.Refresh();
        OrderBestScored();
        OrderRandom();
        StartReady();
    }

    /// <summary>
    /// <c>AiSacrificeManager::OrderBestScoredSacrifice</c> S 0058a360: only with an idle building. Of the map's sacrifices those
    /// that are not for the campaign and of the exchange category (<c>AI_FilterIdsByObjectType4</c> S 00589fb0; no usability
    /// test), the first with the highest <see cref="AiSacrificeState.Score"/> above 0 (strictly greater, the best starting at 0)
    /// is ordered (<see cref="TryOrder"/>; nothing when none scores above 0).
    /// </summary>
    public void OrderBestScored()
    {
        if (State.IdleBuilding is not { } building) return;
        float best = 0f;
        int bestId = -1;
        foreach (int id in State.MapSacrifices)
        {
            // [deviation: crash] S 00589fb0: a definition the registry lacks is read unchecked in the original
            if (State.Def(id) is not { } def || def.ForCampaign || def.Category != SacrificeCategory.Exchange) continue;
            float score = State.Score(id);
            if (best < score)
            {
                best = score;
                bestId = id;
            }
        }
        TryOrder(bestId, building);
    }

    /// <summary>
    /// <c>AiSacrificeManager::OrderRandomSacrifice</c> S 0058a250: only with an idle building. A usable favourite of the profile
    /// (<see cref="FilterUsable"/> restricted to the map's list, <see cref="PickRandom"/>), <c>w</c> its favourite weight (0
    /// without one); then one logic random number is always drawn, and when <c>w &lt; rand % 100</c> a usable sacrifice of the
    /// map's list replaces it. The result is ordered (<see cref="TryOrder"/>; nothing for −1).
    /// </summary>
    public void OrderRandom()
    {
        if (State.IdleBuilding is not { } building) return;
        // [deviation: crash] S 0058a250: without a profile the original reads its favourites through a null pointer
        var favourites = player.Profile?.Sacrifices.Favorites;
        var primary = favourites is null ? new List<int>() : favourites.Select(f => AiData.IdOf(f.Sacrifice)).ToList();
        FilterUsable(primary, true);
        int id = PickRandom(primary);
        int keep = id != -1 ? FavoriteWeight(id) : 0;
        if (keep < (int)(player.World.Random.Next() % 100))
        {
            var secondary = State.MapSacrifices.ToList();
            FilterUsable(secondary, false);
            id = PickRandom(secondary);
        }
        TryOrder(id, building);
    }

    /// <summary>
    /// <c>AiProperty::GetFavoriteSacrificeWeight</c> S 00555d60: the weight of the profile's first favourite with the
    /// definition, 0 when it is none.
    /// </summary>
    public int FavoriteWeight(int id)
    {
        if (player.Profile is not { } profile) return 0;
        foreach (var f in profile.Sacrifices.Favorites)
            if (AiData.IdOf(f.Sacrifice) == id) return f.Weight;
        return 0;
    }

    /// <summary>
    /// <c>AiSacrificeManager::FilterUsableSacrifices</c> S 00589dd0, in place and in order: without
    /// <paramref name="restrictToMap"/> a sacrifice for the campaign is dropped; with it a sacrifice for the campaign stays and
    /// any other only when the map's list holds it (<see cref="AiSacrificeState.MapSacrifices"/>). Every survivor must be usable
    /// (<see cref="AiSacrificeState.CanUse"/>).
    /// </summary>
    public void FilterUsable(List<int> ids, bool restrictToMap)
    {
        ids.RemoveAll(id =>
        {
            // [deviation: crash] S 00589dd0: a definition the registry lacks is read unchecked in the original
            if (State.Def(id) is not { } def) return true;
            bool kept = restrictToMap ? def.ForCampaign || State.MapSacrifices.Contains(id) : !def.ForCampaign;
            return !kept || !State.CanUse(id);
        });
    }

    /// <summary>
    /// <c>AI_PickRandomIdFromVector</c> S 00589c80: −1 for an empty list (no random number drawn), else the entry at
    /// <c>rand % count</c>.
    /// </summary>
    public int PickRandom(IReadOnlyList<int> ids) =>
        ids.Count == 0 ? -1 : ids[(int)(player.World.Random.Next() % (uint)ids.Count)];

    /// <summary>
    /// <c>AiSacrificeManager::TryOrderSacrifice</c> S 0058a0d0, nothing for −1. A sacrifice that needs research the player has not
    /// done (<see cref="AiSacrificeState.NeedsResearch"/>) has its research started at the building when it can be
    /// (<c>VillageSacrifice::CanStartResearch</c> S 00561130: <see cref="SacrificeSystem.ResearchState"/> 0;
    /// <c>StartResearch</c> S 00561150), and nothing else. Any other: the cost added to itself (<c>GoodAmountList_AddList</c>
    /// S 00552bb0, every amount doubled); for each of its goods of which the player has no need yet, a need attached to the
    /// building's mirror (<c>Player::FindBuilding</c> S 00583490, <c>Player::AddNeed</c> S 005841e0,
    /// <c>NAI_LinkBuildingNeed</c> S 00597860); then, when the player's stock holds the doubled cost (<c>Stock::HasAll</c>
    /// S 00539a90) and the building accepts the order (<c>VillageSacrifice::CanOrder</c> S 00561380), the order without a free
    /// ticket (<see cref="SacrificeSystem.Order"/>).
    /// </summary>
    public void TryOrder(int id, Building building)
    {
        if (id == -1 || Sacrifices is not { } sacrifices || State.Def(id) is not { } def) return;
        if (State.NeedsResearch(id))
        {
            if (sacrifices.ResearchState(building, id) == 0) sacrifices.StartResearch(building, id);
            return;
        }
        var doubled = new GoodAmountList();
        foreach (var cost in def.Costs) doubled.AddAmount(cost.Good, cost.Amount);
        foreach (var cost in def.Costs) doubled.AddAmount(cost.Good, cost.Amount);
        foreach (var entry in doubled)
        {
            int good = AiData.IdOf(entry.Good);
            if (player.CountNeedsOfType(good) != 0) continue;
            // [deviation: crash] S 0058a0d0: a building the player's mirror lacks is linked through a null pointer in the
            // original; here the need is not added
            if (!player.Buildings.TryGetValue(building.Id, out var mirror)) continue;
            AiPlayer.LinkBuildingNeed(mirror, player.AddNeed(good));
        }
        if (StockHolds(doubled) && sacrifices.CheckCanOrder(building, id) == 0) sacrifices.Order(building, id);
    }

    /// <summary>
    /// <c>Stock::HasAll</c> S 00539a90 over the player's stock: every entry's amount is there, in order; an entry without a good
    /// counts as a good the stock never holds.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    bool StockHolds(GoodAmountList list)
    {
        foreach (var e in list)
            if (player.Stock(AiData.IdOf(e.Good)) < e.Amount) return false;
        return true;
    }

    /// <summary>
    /// <c>AiSacrificeManager::StartReadySacrifices</c> S 00589cd0: over the village's sacrifice buildings, each finished one of the
    /// player with an ordered definition that can start (<see cref="SacrificeSystem.CheckCanStart"/> 0) and whose category
    /// condition holds (<see cref="AiSacrificeState.IsCategoryConditionMet"/>) is started (<c>VillageSacrifice::Start</c>
    /// S 005615e0, <see cref="SacrificeSystem.StartOrdered"/>); one aimed at enemies first gets a random target
    /// (<see cref="AiSacrificeState.PickTarget"/>, set as the command's start parameter). [deviation: crash] S 0059d120: one without
    /// a candidate target is not started.
    /// </summary>
    public void StartReady()
    {
        if (Sacrifices is not { } sacrifices) return;
        int me = player.GamePlayer.Index;
        var list = player.Village.SacrificeBuildings;
        for (int i = 0; i < list.Count; i++)
        {
            var b = list[i];
            int id = b.Sacrifice.SacrificeDefId;
            if (b.Owner != me || !b.Finished || id == -1 || sacrifices.CheckCanStart(b) != 0 || !State.IsCategoryConditionMet(id))
                continue;
            if (State.Def(id)!.Target == SacrificeTarget.Enemies)
            {
                int target = State.PickTarget(id);
                if (target == -1) continue;
                sacrifices.SetTarget(b, target);
            }
            sacrifices.StartOrdered(b);
        }
    }
}
