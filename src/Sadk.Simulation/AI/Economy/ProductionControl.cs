using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Economy;

/// <summary>
/// <c>NAI::ProductionControl</c> (ai-player.md §3.9; read 2026-10-16): switches the producers of one controllable good per
/// update on or off by its stock, and answers <c>IsProductionWanted</c> for the construction selection (§3.5).
/// </summary>
public sealed class ProductionControl
{
    readonly AiPlayer player;
    readonly List<(int Good, int Amount)> constructionInputs = new();
    // the productions as they stood before the switches (SetProductionEnabled may change them), reused per call
    readonly List<AiProduction> productions = new();

    internal ProductionControl(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x0c: the cursor, a good id of the tribe's good list (not an index).
    /// </summary>
    public int Cursor { get; private set; }

    /// <summary>
    /// +0x20: the tribe's second carrier good (<c>tp_setSecondCarrierId</c>, a copy of its property), null for none.
    /// </summary>
    GoodDef? secondCarrier;
    int secondCarrierId = -1;

    /// <summary>
    /// +0xe4: the good the tribe's first working-mode-2 building plants; +0xe0: the slot-0 product of the tribe's first
    /// working-mode-3 producer of the <see cref="AiGoodRolesDef.Fish"/> resource.
    /// </summary>
    int plantedGood = -1, fishingProduct = -1;

    /// <summary>
    /// <c>ProductionControl::Reset0C_Release20_Deactivate</c> S 0058b9a0 (from <c>Player::Deactivate</c> S 005839a0): the cursor
    /// (+0x0c) = −1; when the second carrier's id (+0x20) is set, <c>PropertyId::Invalidate</c> S 00556ca0 sets only that id to
    /// −1 (the copied property's other fields stay until <see cref="RefreshTribeGoods"/>); the active byte cleared.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        Cursor = -1;
        secondCarrierId = -1;
        Active = false;
    }

    /// <summary>
    /// <c>ProductionControl::Activate</c> S 0058c000: the cursor on the tribe's first good, active, the tribe goods cached
    /// (<see cref="RefreshTribeGoods"/>). [deviation: crash] S 0058c000: the original reads the first good of an empty list
    /// unchecked; here −1.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        Cursor = player.Tribe is { } t && player.Data.GoodsOf(t) is [var first, ..] ? first : -1;
        Active = true;
        RefreshTribeGoods();
    }

    /// <summary>
    /// <c>ProductionControl::RefreshTribeGoods</c> S 0058bf30 (also run by <c>Load</c>): the input list of the construction
    /// good (+0xb4), the second carrier (+0xb0, when set), the planted good of the first working-mode-2 building
    /// (S 0059faf0), the slot-0 product of the fish producer (S 0059fb80). [deviation: crash] S 0058bf30: the original reads
    /// the product of producer −1 unchecked; here −1.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void RefreshTribeGoods()
    {
        constructionInputs.Clear();
        if (player.Tribe is not { } tribe) return;
        if (tribe.ConstructionGood?.Entry?.Definition is GoodDef c)
            foreach (var e in c.Costs) constructionInputs.Add((AiData.IdOf(e.Good), e.Amount));
        secondCarrierId = AiData.IdOf(tribe.SecondCarrier);
        secondCarrier = player.Data.Good(secondCarrierId);
        plantedGood = player.NeedsArrangement.PlantedResourceType;
        int fisher = EconomyTribe.FindProducerOfResource(player.Data, tribe, AiRoleNames.Fisher, AiRoleNames.Fish);
        fishingProduct = player.Data.Building(fisher) is { } f ? AiData.Product0(f) : -1;
    }

    /// <summary>
    /// <c>ProductionControl::Update</c> S 0058bcb0 (every 67 ticks): from the cursor's good, each good is tested
    /// (<see cref="IsControllable"/>), the first controllable one has its producers switched (<see cref="UpdateProducersOfGood"/>),
    /// and the cursor moves on to the next good of the tribe list (from the last to the first) after every test, so it rests
    /// on the good after the handled one. A cursor that is not in the list (the original's checked iterator fails there)
    /// moves to the first good. With no controllable good the original loops forever; here one round ends the update.
    /// </summary>
    public void Update()
    {
        if (player.Tribe is not { } tribe) return;
        var goods = player.Data.GoodsOf(tribe);
        if (goods.Length == 0) return;
        for (int guard = 0; guard <= goods.Length; guard++)
        {
            int index = Array.IndexOf(goods, Cursor);
            bool handled = false;
            if (player.Data.Good(Cursor) is { } g && IsControllable(g))
            {
                UpdateProducersOfGood(Cursor);
                handled = true;
            }
            Cursor = index < 0 || index + 1 == goods.Length ? goods[0] : goods[index + 1];
            if (handled) return;
        }
    }

    /// <summary>
    /// <c>ProductionControl::IsGoodControllable</c> S 0058bad0: a plain ware (type 0) without <c>enableFields</c> (+0x51); with
    /// <c>enableDeposits</c> (+0x50) only the second carrier's first input, the planted good or the fisher product; never the
    /// coin good (<c>soldierUpgradeGoodId</c>, +0xb8) nor a good with a positive amount in the construction good's inputs.
    /// </summary>
    public bool IsControllable(GoodDef g)
    {
        if (g.Type != GoodType.Ware || g.EnableFields) return false;
        int id = AiData.IdOf(g);
        if (g.EnableDeposits)
        {
            int firstInput = secondCarrier is { Costs.Count: > 0 } sc ? AiData.IdOf(sc.Costs[0].Good) : -1;
            if (id != firstInput && id != plantedGood && id != fishingProduct) return false;
        }
        if (player.Tribe is { } t && id == AiData.IdOf(t.SoldierUpgradeGood)) return false;
        // a loop, not a lambda over the list: asked for every good every few ticks
        foreach (var e in constructionInputs)
            if (e.Good == id && e.Amount > 0) return false;
        return true;
    }

    /// <summary>
    /// <c>ProductionControl::IsStockBelowLimit</c> S 0058b9e0: <c>count &lt; territory · 60 / 9216 + 40</c> (<see cref="Limit"/>; integer division;
    /// territory = statistics +0xa4), <c>count</c> = the first stock of the second carrier when the good has a positive amount
    /// in its cost list, else the player's stock plus the second stock of the good.
    /// </summary>
    public bool IsStockBelowLimit(int good)
    {
        int count = secondCarrier is not null && HasPositiveCost(secondCarrier, good)
            ? player.Stock(secondCarrierId)
            : player.Stock(good) + player.MobileStock(good);
        return count < Limit(player.Limits, player.Territory);
    }

    // the good has a positive amount in the cost list (a loop over the list's struct enumerator: no lambda, no object)
    static bool HasPositiveCost(GoodDef owner, int good)
    {
        foreach (var c in owner.Costs)
            if (AiData.IdOf(c.Good) == good && c.Amount > 0) return true;
        return false;
    }

    /// <summary>
    /// The stock limit of S 0058b9e0: <c>territory · 60 / 9216 + 40</c> (constants 0x3c, 0x2400, 0x28; the profile's
    /// <see cref="Sadk.Engine.Content.AiLimitsSection.ProductionLimitPerTerritory"/>,
    /// <see cref="Sadk.Engine.Content.AiLimitsSection.ProductionTerritoryUnit"/>, <see cref="Sadk.Engine.Content.AiLimitsSection.ProductionLimit"/>).
    /// </summary>
    public static int Limit(Sadk.Engine.Content.AiLimitsSection limits, int territory) =>
        territory * limits.ProductionLimitPerTerritory / limits.ProductionTerritoryUnit + limits.ProductionLimit;

    /// <summary>
    /// <c>ProductionControl::IsProductionWanted</c> S 0058bb80: a controllable good only while its stock is below the limit.
    /// </summary>
    public bool IsProductionWanted(GoodDef g) => !IsControllable(g) || IsStockBelowLimit(AiData.IdOf(g));

    /// <summary>
    /// <c>ProductionControl::UpdateProducersOfGood</c> S 0058bbb0: over the player's productions in ascending Unique, each of
    /// the good with a building: a finished building whose production state differs from "below the limit" is switched
    /// (<c>Production::SetEnabled</c>); a construction site is left alone.
    /// </summary>
    public void UpdateProducersOfGood(int good)
    {
        bool enabled = IsStockBelowLimit(good);
        productions.Clear();
        productions.AddRange(player.Productions.Values);
        foreach (var p in productions)
        {
            if (p.GoodId != good || p.Building?.Village is not { } v) continue;
            if (v.Production.Enabled == enabled || !v.Finished) continue;
            player.Village.SetProductionEnabled(v, enabled);
        }
        productions.Clear();
    }

    /// <summary>
    /// <c>ProductionControl::Store</c> S 0058ba90: the tag <c>AI ProductionControl</c> v0, active, the cursor (a good id).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI ProductionControl", 0);
        w.Bool(Active);
        w.Int32(Cursor);
    }

    /// <summary>
    /// <c>ProductionControl::Load</c> S 0058c030: active, the cursor; when active the tribe goods cached again
    /// (<see cref="RefreshTribeGoods"/>).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI ProductionControl", 0);
        Active = r.Bool();
        Cursor = r.Int32();
        if (Active) RefreshTribeGoods();
    }
}
