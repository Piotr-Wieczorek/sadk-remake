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
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ActivateEconomySteps()
    {
        DepotCreation.Activate();
        Clearing.Activate();
    }
}
