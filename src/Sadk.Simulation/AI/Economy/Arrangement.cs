using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Economy;

/// <summary>
/// <c>NAI::FoodArrangement</c> (ai-player.md §3.9; read 2026-10-16): sets the weights of the player's goods distribution
/// (<see cref="GoodArrangement"/>, the sliders a human sets) for the group of the stone mine's food, every 643 ticks.
/// </summary>
public sealed class FoodArrangement
{
    readonly AiPlayer player;

    internal FoodArrangement(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x0c: the tribe's stone mine, <c>AiTribe_FindMode6Size8BuildingForResource</c> S 0059f850 for the
    /// <see cref="AiGoodRolesDef.Stone"/> resource; −1 for none. Not saved.
    /// </summary>
    public int StoneMine { get; private set; } = -1;

    /// <summary>
    /// <c>FoodArrangement::Activate</c> S 0058cc60.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        ResolveStoneMine();
        Active = true;
    }

    void ResolveStoneMine() =>
        StoneMine = player.Tribe is { } t ? EconomyTribe.FindMine(player.Data, t, g => EconomyTribe.HasRole(player.Data, g, AiRoleNames.Stone)) : -1;

    /// <summary>
    /// <c>FoodArrangement::Store</c> S 0058cbf0: the tag <c>AI FoodArrangement</c> v0, active.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI FoodArrangement", 0);
        w.Bool(Active);
    }

    /// <summary>
    /// <c>FoodArrangement::Load</c> S 0058cc80: active; when active the stone mine looked up again.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI FoodArrangement", 0);
        Active = r.Bool();
        if (Active) ResolveStoneMine();
    }

    /// <summary>
    /// <c>Generic_ClearByte08</c> S 0058c1d0 from <c>Player::Deactivate</c> S 005839a0: only the active byte.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate() => Active = false;

    /// <summary>
    /// <c>FoodArrangement::Update</c> S 0058ced0: the group of the first input of the stone mine's product; the stone mine's entry
    /// = 1.0 while the player's stock of its product is below 5 (<see cref="Sadk.Engine.Content.AiLimitsSection.StoneMineStock"/>), else 0.5; then every other entry of the group whose type is a
    /// mine (<c>size</c> 8, working mode 6) gets the weight of <see cref="UpdateProducerPriority"/> for its slot-0 product.
    /// [deviation: crash] S 0058ced0: the original reads the mine, its product's first input, the group and the entry
    /// unchecked; a missing one ends the update here.
    /// </summary>
    public void Update()
    {
        var data = player.Data;
        if (data.Building(StoneMine) is not { } mine || Group(mine) is not { } group) return;
        int product = AiData.Product0(mine);
        SetWeight(group, StoneMine, player.Stock(product) < player.Limits.StoneMineStock ? 1.0f : 0.5f);
        for (int i = 0; i < group.Entries.Count; i++)
        {
            var type = data.Building(group.Entries[i].BuildingType);
            if (type is null || !data.HasRole(type, AiRoleNames.Mine) || type.Production.WorkingMode != BuildingWorkingMode.Producing || AiData.IdOf(type) == StoneMine) continue;
            UpdateProducerPriority(AiData.Product0(type));
        }
    }

    /// <summary>
    /// <c>FoodArrangement::UpdateProducerPriority(good)</c> S 0058ccd0: the mine for the good (<see cref="EconomyTribe.FindMine"/>,
    /// the same type unless two mines produce it) gets, in the group of its product's first input: 0.3 when the player's stock of
    /// the good is above 4 (<see cref="Sadk.Engine.Content.AiLimitsSection.MineStock"/>); else 1.0 when a need of the good in <c>needsA</c> (ascending Unique) has a building whose needs are
    /// all served (<c>Building::AreAllNeedsServed</c> S 00596d00), that has workers, whose slot-0 product has the good with a
    /// positive amount in its recipe, and whose input stock (Depot +0x0c) holds none of that product; else 0.5.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    void UpdateProducerPriority(int good)
    {
        var data = player.Data;
        if (player.Tribe is not { } tribe) return;
        int type = EconomyTribe.FindMine(data, tribe, g => g == good);
        if (data.Building(type) is not { } mine || Group(mine) is not { } group) return;
        if (player.Stock(good) > player.Limits.MineStock)
        {
            SetWeight(group, type, 0.3f);
            return;
        }
        foreach (var n in player.NeedsA.Values)
        {
            if (n.GoodId != good || n.Building is not { } b || b.Village is not { } v) continue;
            if (!b.Needs.All(x => x.Production is not null) || v.WorkerCount <= 0) continue;
            var product = v.Definition.Production.Product;
            if (product.Good?.Entry is not { Definition: GoodDef pg } entry) continue;
            if (!pg.Costs.Any(c => AiData.IdOf(c.Good) == good && c.Amount > 0)) continue;
            if (v.InputStock.GetCount(entry) == 0)
            {
                SetWeight(group, type, 1.0f);
                return;
            }
        }
        SetWeight(group, type, 0.5f);
    }

    /// <summary>
    /// <c>GoodArrangement::FindGroupForGood</c> of the first input of the type's slot-0 product.
    /// </summary>
    ArrangementGroup? Group(BuildingDef type) =>
        player.Data.Good(AiData.Product0(type)) is { Costs.Count: > 0 } p && p.Costs[0].Good?.Entry?.Definition is GoodDef input
            ? player.GamePlayer.Arrangement.FindGroupForGood(input) : null;

    /// <summary>
    /// <c>GoodArrangementGroup::FindEntryIndexById</c> then <c>SetEntryWeight</c> S 005c0fb0 (<see cref="ArrangementEntry.SetWeight"/>:
    /// at least 0.001); the first entry of the type.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    static void SetWeight(ArrangementGroup group, int type, float weight)
    {
        foreach (var e in group.Entries)
            if (e.BuildingType == type)
            {
                e.SetWeight(weight);
                return;
            }
    }
}

/// <summary>
/// <c>NAI::GoodsArrangement</c> (ai-player.md §3.9; read 2026-10-16): a 10-step cycle (every 643 ticks) over the collection
/// flags of the player's depots and caserns for the two construction inputs, the coin good and the soldiers.
/// </summary>
public sealed class GoodsArrangement
{
    readonly AiPlayer player;

    internal GoodsArrangement(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x0c: the step of the cycle, 0..9.
    /// </summary>
    public int Step { get; private set; }

    /// <summary>
    /// +0x10..+0x18: the arranged goods (<c>RefreshTribeGoods</c> S 0058c3a0): the inputs of the construction good in list
    /// order, then the coin good (<c>soldierUpgradeGoodId</c>) in the third slot, which a third input would overwrite. A slot
    /// the tribe leaves empty is −1 and is skipped.
    /// </summary>
    readonly int[] goods = { -1, -1, -1 };

    /// <summary>
    /// <c>GoodsArrangement::Activate</c> S 0058c540: the goods cached, active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        RefreshGoods();
        Active = true;
    }

    /// <summary>
    /// <c>GoodsArrangement::RefreshTribeGoods</c> S 0058c3a0, from <c>Activate</c> and from <c>Load</c>: the construction good's
    /// inputs and the coin good.
    /// </summary>
    public void RefreshGoods()
    {
        goods[0] = goods[1] = goods[2] = -1;
        if (player.Tribe is not { } t) return;
        var inputs = AiData.ConstructionInputs(t);
        for (int i = 0; i < inputs.Count && i < 3; i++) goods[i] = inputs[i];
        goods[2] = AiData.IdOf(t.SoldierUpgradeGood);
    }

    /// <summary>
    /// <c>GoodsArrangement::Store</c> S 0058c1e0: the tag <c>AI GoodsArrangement</c> v0, active, the step.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI GoodsArrangement", 0);
        w.Bool(Active);
        w.Int32(Step);
    }

    /// <summary>
    /// <c>GoodsArrangement::Load</c> S 0058c430: active, the step; when active the goods cached again.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI GoodsArrangement", 0);
        Active = r.Bool();
        Step = r.Int32();
        if (Active) RefreshGoods();
    }

    /// <summary>
    /// <c>Generic_ClearByte08</c> S 0058c1d0 from <c>Player::Deactivate</c> S 005839a0: only the active byte (the cached goods
    /// stay until the next <see cref="Activate"/>).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate() => Active = false;

    /// <summary>
    /// <c>GoodsArrangement::Update</c> S 0058cb70: step 0 balance the depots, step 1 clear the three flags everywhere, steps 2
    /// and 7 arrange the soldiers; the others do nothing; the step then advances and wraps at 10.
    /// </summary>
    public void Update()
    {
        switch (Step)
        {
            case 0: BalanceStorehouses(); break;
            case 1: ClearGoodFlagsEverywhere(); break;
            case 2:
            case 7: ArrangeSoldierGoods(); break;
        }
        if (++Step == 10) Step = 0;
    }

    IEnumerable<Building> FinishedDepots() =>
        player.Cells.All.SelectMany(c => c.Depots).Select(b => b.Village).Where(v => v is { Finished: true })!;

    /// <summary>
    /// <c>GoodsArrangement::BalanceStorehouses</c> S 0058c600 (<c>GoodsArrangementBalance</c> S 0058c2c0, S 0058c080,
    /// S 0058c110, S 0058c180): over the finished buildings of every cell's depot list (cells in creation order), the
    /// smallest and largest output stock (Depot +0x28) of each arranged good (min from 100000, max from 0; strict, so the
    /// first building wins ties). A good with <c>max &gt; min + 40</c> (<see cref="Sadk.Engine.Content.AiLimitsSection.BalanceSpread"/>) is enabled on every finished depot and then disabled on
    /// the one holding the most.
    /// </summary>
    public void BalanceStorehouses()
    {
        var min = new[] { 100000, 100000, 100000 };
        var max = new int[3];
        var fullest = new Building?[3];
        var entries = goods.Select(g => player.Data.GoodEntry(g)).ToArray();
        foreach (var b in FinishedDepots())
            for (int i = 0; i < 3; i++)
            {
                int count = entries[i] is { } e ? b.OutputStock.GetCount(e) : 0;
                if (count < min[i]) min[i] = count;
                if (max[i] < count)
                {
                    max[i] = count;
                    fullest[i] = b;
                }
            }
        var imbalanced = new bool[3];
        for (int i = 0; i < 3; i++) imbalanced[i] = min[i] + player.Limits.BalanceSpread < max[i];
        foreach (var b in FinishedDepots())
            for (int i = 0; i < 3; i++)
                if (imbalanced[i] && entries[i] is { } e) player.Village.SetGoodFlag(b, e, true);
        for (int i = 0; i < 3; i++)
            if (imbalanced[i] && fullest[i] is { } b && entries[i] is { } e) player.Village.SetGoodFlag(b, e, false);
    }

    /// <summary>
    /// <c>GoodsArrangement::ClearGoodFlagsEverywhere</c> S 0058c550 with <c>ClearGoodFlagsAt</c> S 0058c330: the three flags
    /// disabled on every finished depot.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void ClearGoodFlagsEverywhere()
    {
        foreach (var b in FinishedDepots())
            foreach (int g in goods)
                if (player.Data.GoodEntry(g) is { } e) player.Village.SetGoodFlag(b, e, false);
    }

    /// <summary>
    /// <c>GoodsArrangement::ArrangeSoldierGoods</c> S 0058c7e0 and <c>ApplySoldierGoodFlags</c> S 0058c480: per cell (creation
    /// order) its finished caserns, then its finished depots with the casern flag; a building is front-line when its cell's
    /// distance to the enemy (<see cref="MinDistanceToEnemyMilitary"/>, compared unsigned) is below 36
    /// (<see cref="Sadk.Engine.Content.AiLimitsSection.FrontLineDistance"/>). With at least one
    /// front-line building, every soldier good of the owner's tribe (both kinds, every level, <c>SetSoldierGoodFlags</c>
    /// S 0058c220) is enabled on the front-line buildings and disabled on the others.
    /// </summary>
    public void ArrangeSoldierGoods()
    {
        var front = new List<Building>();
        var rear = new List<Building>();
        foreach (var cell in player.Cells.All)
        {
            foreach (var b in cell.Caserns.Concat(cell.Depots.Where(d => d.IsCasern)))
            {
                if (b.Village is not { Finished: true } v) continue;
                uint d = unchecked((uint)(b.Cell is { } c ? MinDistanceToEnemyMilitary(c) : int.MaxValue));
                (d < player.Limits.FrontLineDistance ? front : rear).Add(v);
            }
        }
        if (front.Count == 0) return;
        foreach (var b in front) SetSoldierGoodFlags(b, true);
        foreach (var b in rear) SetSoldierGoodFlags(b, false);
    }

    /// <summary>
    /// <c>AIGoodsArrangement_SetSoldierGoodFlags</c> S 0058c220: for kinds 0 and 1 and every level of the owner's tribe
    /// (<c>SoldierLevelRange</c>), the soldier good's flag set; nothing on a construction site.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void SetSoldierGoodFlags(Building b, bool enable)
    {
        if (!b.Finished || player.System.MilitaryConfig is not { } config || player.System.Players[b.Owner].Tribe is not { } tribe) return;
        for (int kind = 0; kind < SoldierTable.KindCount(config); kind++)
            foreach (int level in SoldierTable.LevelRange(config, tribe, kind, false))
                if (SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry is { } soldier) player.Village.SetGoodFlag(b, soldier, enable);
    }

    int MinDistanceToEnemyMilitary(AiCell cell) => player.MinDistanceToEnemyMilitary(cell);
}
