using Core.Game.AI.Economy;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The player's economy modules (ai-player.md §3.9, §4 rows 8 and 10 to 12, §7): DestructionSystem, LockSmith,
/// FoodArrangement, GoodsArrangement, ProductionControl, and the registration of the cell system's two order owners.
/// </para>
/// </remarks>
public sealed partial class AiPlayer
{
    public DestructionSystem Destruction { get; private set; } = null!;

    public LockSmith LockSmith { get; private set; } = null!;

    public FoodArrangement FoodArrangement { get; private set; } = null!;

    public GoodsArrangement GoodsArrangement { get; private set; } = null!;

    public ProductionControl ProductionControl { get; private set; } = null!;

    /// <summary>
    /// DestructionSystem, LockSmith, FoodArrangement, GoodsArrangement, ProductionControl, CellDepotCreation, CellClearing.
    /// </summary>
    void CreateEconomyModules()
    {
        Destruction = new DestructionSystem(this);
        LockSmith = new LockSmith(this);
        FoodArrangement = new FoodArrangement(this);
        GoodsArrangement = new GoodsArrangement(this);
        ProductionControl = new ProductionControl(this);
    }

    /// <summary>
    /// <c>Player::Activate</c> S 00582870: CellDepotCreation (id 1), then CellClearing (id 6) registered right after the cell
    /// system's activation.
    /// </summary>
    void RegisterCellOwners()
    {
        Construction.RegisterOrderOwner(Cells.DepotCreation);
        Construction.RegisterOrderOwner(Cells.Clearing);
    }

    /// <summary>
    /// <c>Player::Activate</c> S 00582870: DestructionSystem (S 005a1f10), LockSmith (its byte), FoodArrangement (S 0058cc60),
    /// GoodsArrangement (S 0058c540), ProductionControl (S 0058c000). The original activates the last four after need creation;
    /// none of them draws an id or a random number, so the order is not observable.
    /// </summary>
    void ActivateEconomy()
    {
        Destruction.Activate();
        LockSmith.Active = true;
        FoodArrangement.Activate();
        GoodsArrangement.Activate();
        ProductionControl.Activate();
    }

    /// <summary>
    /// <c>Player::Deactivate</c> S 005839a0 [known], the economy calls in the original's order after
    /// <c>ResourceSystem::Deactivate</c>: DestructionSystem and NeedCreation <c>Generic_ClearByte08</c> S 0058c1d0 (active byte);
    /// LockSmith S 0058d0b0 (need Unique −1, inactive); FoodArrangement and GoodsArrangement S 0058c1d0; ProductionControl
    /// S 0058b9a0 (cursor −1, second carrier id invalidated, inactive).
    /// </summary>
    void DeactivateEconomy()
    {
        Destruction.Deactivate();
        NeedCreation.Active = false;
        LockSmith.Deactivate();
        FoodArrangement.Deactivate();
        GoodsArrangement.Deactivate();
        ProductionControl.Deactivate();
    }

    /// <summary>
    /// Row 8 of §4: <c>DestructionSystem::Update</c>.
    /// </summary>
    internal void UpdateDestruction(uint t) => Destruction.Update(t);

    /// <summary>
    /// Rows 10 to 12 of §4 (S 00582af0): LockSmith every 337 ticks, FoodArrangement then GoodsArrangement every 643,
    /// ProductionControl every 67.
    /// </summary>
    internal void UpdateEconomy(uint t)
    {
        if (Due(t, Periods.LockSmith)) LockSmith.Update();
        if (Due(t, Periods.Arrangements))
        {
            FoodArrangement.Update();
            GoodsArrangement.Update();
        }
        if (Due(t, Periods.ProductionControl)) ProductionControl.Update();
    }
}
