using Core.Game.AI.Economy;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The cell system's two economy steps (ai-player.md §3.2, read 2026-10-16): CellDepotCreation (every 1423 ticks) and
/// CellClearing (every 53 ticks), both order owners of the construction system.
/// </para>
/// </remarks>
public sealed partial class CellSystem
{
    CellDepotCreation? depotCreation;
    CellClearing? clearing;

    /// <summary>
    /// +0x48: CellDepotCreation.
    /// </summary>
    public CellDepotCreation DepotCreation => depotCreation ??= new CellDepotCreation(this);

    /// <summary>
    /// +0xac: CellClearing.
    /// </summary>
    public CellClearing Clearing => clearing ??= new CellClearing(this);

    /// <summary>
    /// <c>CellSystem::Activate</c> S 0058a890: CellDepotCreation (its depot type looked up) and CellClearing (its cursor reset,
    /// its two producer types looked up) activated.
    /// </summary>
    void ActivateEconomySteps()
    {
        DepotCreation.Activate();
        Clearing.Activate();
    }

    /// <summary>
    /// <c>CellDepotCreation::Update</c> S 0059e4c0.
    /// </summary>
    void UpdateDepotCreation() => DepotCreation.Update();

    /// <summary>
    /// <c>CellClearing::Update</c> S 0059d500.
    /// </summary>
    void UpdateClearing() => Clearing.Update();
}
