using Sadk.Engine.Simulation;

namespace Core.Game.AI;

// The steps of the base tasks that bundle several of the original's functions (AiTaskNames.StepsOf): each is a computer player
// task of its own under its name, run by its base task in the original's order (AiPlayer.RunSteps), with its period from the
// profile (AiProfileDef.Periods). The work of each is the module's public operation; the step adds only the period.

/// <summary>
/// <c>CellSystem::Update</c> S 0058aac0: the cells' full marks expire every 37 ticks (<see cref="CellSystem.ExpireFullMarks"/>).
/// </summary>
[SlotImplementation(AiTaskNames.CellFullMarks)]
public sealed class CoreGameCellFullMarksStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.CellFullMarks)) c.Player.Cells.ExpireFullMarks();
    }
}

/// <summary>
/// S 0058aac0: the cells' expansion triggers every 19 ticks (<see cref="CellSystem.UpdateExpansion"/>).
/// </summary>
[SlotImplementation(AiTaskNames.CellExpansion)]
public sealed class CoreGameCellExpansionStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.CellExpansion)) c.Player.Cells.UpdateExpansion();
    }
}

/// <summary>
/// S 0058aac0: the cells' depot creation every 1423 ticks (<see cref="Economy.CellDepotCreation.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.CellDepotCreation)]
public sealed class CoreGameCellDepotCreationStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.DepotCreation)) c.Player.Cells.DepotCreation.Update();
    }
}

/// <summary>
/// S 0058aac0: the cells' validator every 5 ticks (<see cref="CellSystem.UpdateValidator"/>, S 0059df90).
/// </summary>
[SlotImplementation(AiTaskNames.CellValidator)]
public sealed class CoreGameCellValidatorStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Validator)) c.Player.Cells.UpdateValidator();
    }
}

/// <summary>
/// S 0058aac0: the cells' clearing every 53 ticks (<see cref="Economy.CellClearing.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.CellClearing)]
public sealed class CoreGameCellClearingStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Clearing)) c.Player.Cells.Clearing.Update();
    }
}

/// <summary>
/// Row 4 of <c>Player::Update</c> S 00582af0: the resource system's expansion target every 23 ticks
/// (<see cref="Expansion.AiResourceSystem.UpdateExpansionTarget"/>).
/// </summary>
[SlotImplementation(AiTaskNames.ExpansionResourceTarget)]
public sealed class CoreGameExpansionResourceTargetStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.ExpansionTarget)) c.Player.ResourceAi.UpdateExpansionTarget();
    }
}

/// <summary>
/// Row 5 of S 00582af0: <c>ExpansionSystem::Update</c> S 00590fd0 (<see cref="Expansion.ExpansionSystem.Update"/>), which
/// keeps its own periods (the expedition's 211 ticks, the requests' 29).
/// </summary>
[SlotImplementation(AiTaskNames.ExpansionRequests)]
public sealed class CoreGameExpansionRequestsStep : AiTask
{
    public override void Run(in AiTaskContext c) => c.Player.Expansion.Update(c.Tick);
}

/// <summary>
/// <c>MilitarySystem::Update</c> S 00585380: the military building creation every 311 ticks
/// (<see cref="Expansion.MilitaryBuildingCreation.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryCreation)]
public sealed class CoreGameMilitaryCreationStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.MilitaryCreation)) c.Player.Military.MilitaryCreation.Update();
    }
}

/// <summary>
/// S 00585380: the military settings' allocation every 53 ticks (<see cref="Military.MilitaryAllocation.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryAllocation)]
public sealed class CoreGameMilitaryAllocationStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Allocation)) c.Player.Military.Allocation.Update();
    }
}

/// <summary>
/// S 00585380: the attack system every 141 ticks (<see cref="Military.AiMilitarySystem.UpdateAttackSystem"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryAttack)]
public sealed class CoreGameMilitaryAttackStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.AttackSystem)) c.Player.Military.UpdateAttackSystem();
    }
}

/// <summary>
/// S 00585380: the soldier creation every 409 ticks (<see cref="Military.SoldierCreation.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitarySoldiers)]
public sealed class CoreGameMilitarySoldiersStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Soldiers)) c.Player.Military.Soldiers.Update();
    }
}

/// <summary>
/// S 00585380: the catapult construction every 5 ticks (<see cref="Military.CatapultConstruction.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryCatapults)]
public sealed class CoreGameMilitaryCatapultsStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Catapults)) c.Player.Military.Catapults.Update();
    }
}

/// <summary>
/// S 00585380: the catapult production switch every 141 ticks
/// (<see cref="Military.CatapultConstruction.UpdateProductionEnabled"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryCatapultProduction)]
public sealed class CoreGameMilitaryCatapultProductionStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.CatapultProduction)) c.Player.Military.Catapults.UpdateProductionEnabled();
    }
}

/// <summary>
/// S 00585380: the weapon production every 631 ticks (<see cref="Military.WeaponProduction.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryWeapons)]
public sealed class CoreGameMilitaryWeaponsStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Weapons)) c.Player.Military.Weapons.Update();
    }
}

/// <summary>
/// S 00585380: the coin production every 647 ticks (<see cref="Military.CoinProduction.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryCoins)]
public sealed class CoreGameMilitaryCoinsStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Coins)) c.Player.Military.Coins.Update();
    }
}

/// <summary>
/// S 00585380: the military upgrade every 37 ticks (<see cref="Military.MilitaryUpgrade.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryUpgrade)]
public sealed class CoreGameMilitaryUpgradeStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Upgrade)) c.Player.Military.Upgrade.Update();
    }
}

/// <summary>
/// S 00585380: the casern placement every 3 ticks (<see cref="Military.CasernPlacement.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryCasern)]
public sealed class CoreGameMilitaryCasernStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Casern)) c.Player.Military.Casern.Update();
    }
}

/// <summary>
/// S 00585380: the attack watches every 127 ticks (<see cref="Military.AiMilitarySystem.EvaluateAttackWatches"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryAttackWatches)]
public sealed class CoreGameMilitaryAttackWatchesStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.AttackWatches)) c.Player.Military.EvaluateAttackWatches();
    }
}

/// <summary>
/// S 00585380: the military limiter every 53 ticks (<see cref="Military.AiMilitarySystem.UpdateLimiter"/>).
/// </summary>
[SlotImplementation(AiTaskNames.MilitaryLimiter)]
public sealed class CoreGameMilitaryLimiterStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Limiter)) c.Player.Military.UpdateLimiter(c.Tick);
    }
}

/// <summary>
/// <c>ConstructionSystem::Tick</c> S 00592210: the street construction every 7 ticks (<see cref="Streets.StreetConstruction.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.ConstructionStreets)]
public sealed class CoreGameConstructionStreetsStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Streets)) c.Player.Construction.Streets.Update();
    }
}

/// <summary>
/// S 00592210: the street optimiser every 67 ticks (<see cref="Streets.StreetOptimizer.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.ConstructionStreetOptimizer)]
public sealed class CoreGameConstructionStreetOptimizerStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.StreetOptimizer)) c.Player.Construction.StreetOptimizer.Update();
    }
}

/// <summary>
/// S 00592210: the route optimiser every 37 ticks (<see cref="Streets.StreetRouteOptimizer.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.ConstructionRouteOptimizer)]
public sealed class CoreGameConstructionRouteOptimizerStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.RouteOptimizer)) c.Player.Construction.RouteOptimizer.Update();
    }
}

/// <summary>
/// S 00592210: the forester construction every 3 ticks (<see cref="Economy.ForesterConstruction.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.ConstructionForester)]
public sealed class CoreGameConstructionForesterStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Forester)) c.Player.Construction.Forester.Update();
    }
}

/// <summary>
/// S 00592210: the ship construction every 673 ticks (<see cref="Economy.ShipConstruction.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.ConstructionShips)]
public sealed class CoreGameConstructionShipsStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Ships)) c.Player.Construction.Ships.Update();
    }
}

/// <summary>
/// S 00592210: the sacrifice site construction every 389 ticks (<see cref="Economy.SacrificeSitePlanner.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.ConstructionSacrificeSite)]
public sealed class CoreGameConstructionSacrificeSiteStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.SacrificeSite)) c.Player.Construction.SacrificeSite.Update();
    }
}

/// <summary>
/// S 00592210: the back-off reset and the order machine (<see cref="Construction.ConstructionSystem.UpdateOrders"/>).
/// </summary>
[SlotImplementation(AiTaskNames.ConstructionOrders)]
public sealed class CoreGameConstructionOrdersStep : AiTask
{
    public override void Run(in AiTaskContext c) => c.Player.Construction.UpdateOrders(c.Tick);
}

/// <summary>
/// Row 10 of <c>Player::Update</c> S 00582af0: the lock smith every 337 ticks (<see cref="Economy.LockSmith.Update"/>,
/// S 0058d130).
/// </summary>
[SlotImplementation(AiTaskNames.EconomyLockSmith)]
public sealed class CoreGameLockSmithStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.LockSmith)) c.Player.LockSmith.Update();
    }
}

/// <summary>
/// Row 11 of S 00582af0: the food arrangement every 643 ticks (<see cref="Economy.FoodArrangement.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.EconomyFoodArrangement)]
public sealed class CoreGameFoodArrangementStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Arrangements)) c.Player.FoodArrangement.Update();
    }
}

/// <summary>
/// Row 11 of S 00582af0: the goods arrangement every 643 ticks, after the food arrangement
/// (<see cref="Economy.GoodsArrangement.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.EconomyGoodsArrangement)]
public sealed class CoreGameGoodsArrangementStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.Arrangements)) c.Player.GoodsArrangement.Update();
    }
}

/// <summary>
/// Row 12 of S 00582af0: the production control every 67 ticks (<see cref="Economy.ProductionControl.Update"/>).
/// </summary>
[SlotImplementation(AiTaskNames.EconomyProductionControl)]
public sealed class CoreGameProductionControlStep : AiTask
{
    public override void Run(in AiTaskContext c)
    {
        if (c.Every(c.Player.Periods.ProductionControl)) c.Player.ProductionControl.Update();
    }
}
