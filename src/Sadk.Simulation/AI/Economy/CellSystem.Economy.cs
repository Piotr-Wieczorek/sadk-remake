using Core.Game.AI.Economy;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

// The cell system's two economy steps (ai-player.md §3.2, read 2026-10-16): CellDepotCreation (every 1423 ticks) and
// CellClearing (every 53 ticks), both order owners of the construction system, and the resource amount of a cell that
// CellClearing and ForesterConstruction read (CellSystem::GetResourceAmountForCell S 0058a990).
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
    partial void ActivateEconomySteps()
    {
        DepotCreation.Activate();
        Clearing.Activate();
    }

    partial void UpdateDepotCreation() => DepotCreation.Update();

    partial void UpdateClearing() => Clearing.Update();

    partial void WriteDepotCreation(ChecksumWriter w) => DepotCreation.Write(w);

    partial void WriteClearing(ChecksumWriter w) => Clearing.Write(w);

    /// <summary>
    /// <c>CellSystem::GetResourceAmountForCell(cell, resource)</c> S 0058a990: the amount of the resource on the cell's element
    /// of the shared low-res resource map (the element of the cell's own coordinates, 16 x 16 map cells), counting only the
    /// entries of source kind 2 (resource objects standing on the map) whose area id is the continent of the cell's centre
    /// (<c>ResourceMapElements::GetAmount(resource, continent, 2)</c> S 0059c240). The low-res resource map belongs to the
    /// expansion (Expansion/): this side computes nothing and answers 0 until <see cref="ResourceAmountForCell"/> is
    /// implemented there.
    /// </summary>
    public int GetResourceAmountForCell(AiCell cell, int resource)
    {
        int amount = 0;
        ResourceAmountForCell(cell, resource, ref amount);
        return amount;
    }

    /// <summary>
    /// The seam for <see cref="GetResourceAmountForCell"/>: the expansion's low-res resource map implements it (Expansion/),
    /// summing the amounts of the cell's element entries with the resource id, source kind 2 and the area id of the cell
    /// centre's continent (S 0058a990 → S 0059c240).
    /// </summary>
    partial void ResourceAmountForCell(AiCell cell, int resource, ref int amount);
}
