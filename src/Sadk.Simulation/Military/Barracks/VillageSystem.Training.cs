using Sadk.Engine;
using Core.Game.MapScript;
using Core.Game.Military.Barracks;
using Core.Game.Statistics;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's side of the soldier training (military.md §3.4): the component made at placement and switched off for the
/// headquarters, the casern branches of the production calls (CanStartProduction S 00565bd0, StartProductionCycle S 005657c0,
/// OnProductionFinished S 00565f80, RequestAllInputs S 00565a70) and the two switches of commands 0x20018 / 0x20019.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>SoldierTraining::ctor</c> S 00566740, called by <c>Building::ctor_Place</c> S 0055d980 for every building with the
    /// owner's tribe.
    /// </summary>
    [ModApi]
    public void CreateTraining(Building b, Player owner) => b.Training = new SoldierTraining(b, MilitaryConfig, owner.Tribe);

    /// <summary>
    /// Step 6 of <c>Building::ctor_Place</c> S 0055d980: a type that is <c>territoryBuilding</c> and <c>depot</c> (the castle)
    /// has both training slots and the promotion switched off, each switch resynchronising the requests
    /// (<c>SetSlotEnabled(0, false)</c>, <c>SetSlotEnabled(1, false)</c>, <c>SetUpgradeEnabled(false)</c>). With the castle's
    /// worker limit of 0 no worker ever runs its cycle either (military.md §3.4).
    /// </summary>
    [ModApi]
    public void SwitchOffHeadquartersTraining(Building b)
    {
        var d = b.Definition;
        if (b.Training is not { } t || !d.Military.TerritoryBuilding || !d.Depot) return;
        t.SetSlotEnabled(0, false);
        t.SetSlotEnabled(1, false);
        t.SetUpgradeEnabled(false);
    }

    /// <summary>
    /// The casern branch of <c>Production::CanStartProduction</c> S 00565bd0: any part switched on
    /// (<see cref="Building.ProductionEnabled"/>), a worker, and the training can start
    /// (<see cref="SoldierTraining.CanStart"/>).
    /// </summary>
    [ModApi]
    public bool CanStartTraining(Building b) =>
        b.Training is { } t && t.IsAnyEnabled && b.WorkerCount > 0 && t.CanStart(OwnerTribe(b), JobLocksOf(b));

    /// <summary>
    /// The casern branch of <c>Production::StartProductionCycle</c> S 005657c0: the cycle runs and the training starts its next
    /// slot (<see cref="SoldierTraining.StartNext"/>).
    /// </summary>
    [ModApi]
    public void StartTraining(Building b)
    {
        b.Production.CycleRunning = true;
        b.Training?.StartNext(OwnerTribe(b), JobLocksOf(b));
    }

    /// <summary>
    /// The building owner's job locks (<c>building +8</c>'s lock map 3), which the map script's <c>menu.lockJob</c> writes
    /// (<see cref="MapScriptSystem.Locks"/>); none without a map script system.
    /// </summary>
    public JobLocks JobLocksOf(Building b) => new(World.TryGetSystem<MapScriptSystem>(out var s) ? s.Locks : null, b.Owner);

    /// <summary>
    /// The casern branch of <c>Production::OnProductionFinished</c> S 00565f80: the production event of the productivity
    /// statistic (<c>RegisterProductionEvent</c>), the training finishes (<see cref="SoldierTraining.Finish"/>: each soldier made
    /// counted in the owner's statistics and announced), the cycle ends.
    /// </summary>
    [ModApi]
    public void FinishTraining(Building b)
    {
        var statistics = World.TryGetSystem<StatisticsSystem>(out var s) ? s : null;
        statistics?.Productivity.RegisterEvent(Unique(b));
        b.Training?.Finish(OwnerTribe(b), SoldierUpgradeRule, PromotionOrderRule, good => statistics?.AddGoodAmount(b.Owner, good, 1));
        b.Production.CycleRunning = false;
    }

    ISoldierUpgradeRule? soldierUpgradeRule;

    /// <summary>
    /// The match's <c>military.soldierUpgrade</c> (<see cref="ISoldierUpgradeRule"/>).
    /// </summary>
    public ISoldierUpgradeRule SoldierUpgradeRule =>
        soldierUpgradeRule ??= World.Rules.TryGet<ISoldierUpgradeRule>(out var r) ? r : new CoreGameSoldierUpgrade();

    IPromotionOrderRule? promotionOrderRule;

    /// <summary>
    /// The match's <c>military.promotionOrder</c> (<see cref="IPromotionOrderRule"/>).
    /// </summary>
    public IPromotionOrderRule PromotionOrderRule =>
        promotionOrderRule ??= World.Rules.TryGet<IPromotionOrderRule>(out var r) ? r : new OriginalPromotionOrder();

    /// <summary>
    /// The casern branch of <c>Production::RequestAllInputs</c> S 00565a70: after the mine test and the test for a product in
    /// slot 0 (the barracks' <c>bp_setGoods</c>), the training resynchronises its requests
    /// (<see cref="SoldierTraining.UpdateInputRequests"/>) instead of the recipe.
    /// </summary>
    [ModApi]
    public void RequestTrainingInputs(Building b)
    {
        var d = b.Definition;
        if (WorkOf(d).IsMine(d) && !MineOwnerOf(b).IsStateNotDefault) return;
        if (d.Production.Product.Good is null) return;
        b.Training?.UpdateInputRequests();
    }

    /// <summary>
    /// Command 0x20018 (<c>HandleCommand_20018</c> S 007823f0): the slot's switch toggled
    /// (<see cref="SoldierTraining.SetSlotEnabled"/>), on any building.
    /// </summary>
    public void ToggleTrainingSlot(Building b, int slot)
    {
        if (b.Training is not { } t) return;
        t.SetSlotEnabled(slot, !t.Slots[slot].Enabled);
        World.Emit(new TrainingChanged(b.Id));
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// A training slot of the building switched on or off: <c>SoldierTraining::SetSlotEnabled</c> S 00566db0 (the switch, then
    /// <see cref="SoldierTraining.UpdateInputRequests"/> S 00566ba0: the requests and the stocks follow), announced with the
    /// command's events (<see cref="TrainingChanged"/>, <see cref="BuildingStockChanged"/>). The computer player's soldier
    /// creation sets the switches this way; command 0x20018 toggles one (<see cref="ToggleTrainingSlot"/>). Nothing for a
    /// building without a training. The friendly form is <see cref="Building.SetTrainingSlot"/>.
    /// </summary>
    /// <param name="b">The building.</param>
    /// <param name="slot">The slot: 0 trains the sword, 1 the bow; another index throws (the original indexes it unchecked).</param>
    /// <param name="enabled">On or off.</param>
    [ModApi]
    public void SetTrainingSlot(Building b, int slot, bool enabled)
    {
        if (b.Training is not { } t) return;
        t.SetSlotEnabled(slot, enabled);
        World.Emit(new TrainingChanged(b.Id));
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// The building's promotion switched on or off: <c>SoldierTraining::SetUpgradeEnabled</c> S 00566dd0 (the switch, then
    /// <see cref="SoldierTraining.UpdateInputRequests"/> S 00566ba0), announced with the command's events
    /// (<see cref="TrainingChanged"/>, <see cref="BuildingStockChanged"/>). The computer player's soldier creation sets the switch
    /// this way; command 0x20019 toggles it (<see cref="ToggleTrainingUpgrade"/>). Nothing for a building without a training. The
    /// friendly form is <see cref="Building.SetTrainingUpgrade"/>.
    /// </summary>
    /// <param name="b">The building.</param>
    /// <param name="enabled">On or off.</param>
    [ModApi]
    public void SetTrainingUpgrade(Building b, bool enabled)
    {
        if (b.Training is not { } t) return;
        t.SetUpgradeEnabled(enabled);
        World.Emit(new TrainingChanged(b.Id));
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// Command 0x20019 (<c>HandleCommand_20019</c> S 00782480): the promotion's switch toggled
    /// (<see cref="SoldierTraining.SetUpgradeEnabled"/>), on any building.
    /// </summary>
    public void ToggleTrainingUpgrade(Building b)
    {
        if (b.Training is not { } t) return;
        t.SetUpgradeEnabled(!t.Upgrade.Enabled);
        World.Emit(new TrainingChanged(b.Id));
        World.Emit(new BuildingStockChanged(b.Id));
    }
}
