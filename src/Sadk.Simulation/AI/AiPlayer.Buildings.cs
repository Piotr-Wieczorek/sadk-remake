using Core.Game.AI.Economy;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The building mirror (ai-player.md §2.4, §3.1; read 2026-10-16): OnBuildingAdded S 00584030 with NAI::Building::Init S
/// 00596ba0, AddNeedsForInputsOf S 00596af0, NAI_AddBuildingToCell S 005978a0; OnBuildingRemoved S 005836d0 with
/// NAI::Building::Shutdown S 00596d70.
/// </para>
/// </remarks>
public sealed partial class AiPlayer
{
    /// <summary>
    /// <c>Player::OnBuildingAdded</c> S 00584030: the mirror made and initialised (<see cref="InitBuilding"/>), keyed by its
    /// Unique, then filed into the AI cell under the building, made when missing (<see cref="CellSystem.AddCell"/>). The id
    /// draws of a new building are therefore: its productions, its new needs, then its new cell.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void OnBuildingAdded(Building building)
    {
        var b = new AiBuilding { Id = building.Id };
        InitBuilding(b, building);
        Buildings[b.Id] = b;
        var pos = GridPos.CellOf(building.Cell);
        var cell = Cells.At(pos) ?? Cells.AddCell(pos);
        cell.AddBuilding(b);
    }

    /// <summary>
    /// <c>NAI::Building::Init</c> S 00596ba0: the village building's id taken, the type flags (<see cref="UpdateTypeFlags"/>),
    /// active; for each product slot 0..1 that names a good, <c>amount</c> productions (each one Unique) linked to the
    /// building, and, when the type has a slot-0 product and either not <c>ignoreGoodCosts</c> or working mode 7, a need per
    /// input of that slot's good (<see cref="AddNeedsForInputsOf"/>); a consumer gets a need for its planting deposit's good
    /// (an existing one without a building, else a new one); a casern raises <c>counters[4]</c> of the territory element at
    /// its position.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void InitBuilding(AiBuilding b, Building building)
    {
        b.Village = building;
        var d = building.Definition;
        UpdateTypeFlags(b, d);
        b.Active = true;
        for (int slot = 0; slot < 2; slot++)
        {
            var (good, amount) = AiData.Product(d, slot);
            if (good == -1) continue;
            for (int i = 0; i < amount; i++)
            {
                var p = AddProduction(good);
                b.Productions.Add(p);
                p.Building = b;
            }
            if (AiData.HasProduct(d, 0) && (!d.Production.IgnoreGoodCosts || d.Production.WorkingMode == BuildingWorkingMode.Hunting))
                AddNeedsForInputsOf(b, slot == 0 ? AiData.InputsOf(d) : AiData.InputsOf(Data.Good(good)));
        }
        if (b.IsConsumer)
        {
            int planted = AiData.PlantedGood(d);
            var n = FindNeedOfTypeWithoutBuilding(planted) ?? AddNeed(planted);
            LinkBuildingNeed(b, n);
        }
        if (b.IsCasern) OnCasernAdded(building.Cell);
    }

    /// <summary>
    /// <c>NAI::Building::UpdateTypeFlags</c> S 00596700.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void UpdateTypeFlags(AiBuilding b, BuildingDef d)
    {
        if (AiData.IsMilitary(d)) b.IsMilitary = true;
        if (d.Depot) b.IsDepot = true;
        if (!AiData.HasProduct(d, 0) && AiData.PlantedGood(d) != -1) b.IsConsumer = true;
        if (d.Military.Casern) b.IsCasern = true;
        if (Data.HasRole(d, AiRoleNames.Sacrifice)) b.IsKind9 = true;
        if (Data.HasRole(d, AiRoleNames.Mine) && d.Production.WorkingMode == BuildingWorkingMode.Producing) b.IsMine = true;
    }

    /// <summary>
    /// <c>NAI::Building::AddNeedsForInputsOf</c> S 00596af0: for each input good of the good, an existing need without a building
    /// or a new one, attached to the building. The caller passes the inputs: a slot's good's costs, for slot 0 the type's
    /// recipe (<see cref="AiData.InputsOf(BuildingDef)"/>, the same unless a mod's type names its own).
    /// </summary>
    public void AddNeedsForInputsOf(AiBuilding b, IEnumerable<int> inputs)
    {
        // the kept arrays of AiData.InputsOf by index (through the interface their enumerator would be an object per call)
        if (inputs is int[] array)
        {
            for (int i = 0; i < array.Length; i++) AddNeedForInput(b, array[i]);
            return;
        }
        foreach (int input in inputs) AddNeedForInput(b, input);
    }

    void AddNeedForInput(AiBuilding b, int input)
    {
        var n = FindNeedOfTypeWithoutBuilding(input) ?? AddNeed(input);
        LinkBuildingNeed(b, n);
    }

    /// <summary>
    /// <c>Player::OnBuildingRemoved</c> S 005836d0: the mirror shut down and dropped; a catapult type halves
    /// <c>counters[2]</c> of the territory element at its position; losing a type with depot, casern and territory building (the
    /// headquarters) clears <see cref="Enabled"/>.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void OnBuildingRemoved(Building building)
    {
        if (Buildings.TryGetValue(building.Id, out var b))
        {
            Buildings.Remove(building.Id);
            ShutdownBuilding(b);
        }
        var d = building.Definition;
        if (d.Military.Catapult) OnCatapultRemoved(building.Cell);
        if (d.Depot && d.Military.Casern && d.Military.TerritoryBuilding) Enabled = false;
    }

    /// <summary>
    /// <c>NAI::Building::Shutdown</c> S 00596d70: out of its cell, every attached need removed from the player, every production
    /// removed from the player, the village reference cleared, inactive.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void ShutdownBuilding(AiBuilding b)
    {
        b.Cell?.RemoveBuilding(b, Now);
        while (b.Needs.Count > 0)
        {
            var n = b.Needs[0];
            UnlinkBuildingNeed(b, n);
            RemoveNeed(n);
        }
        while (b.Productions.Count > 0)
        {
            var p = b.Productions[0];
            b.Productions.RemoveAt(0);
            p.Building = null;
            RemoveProduction(p);
        }
        b.Village = null;
        b.Active = false;
    }

    /// <summary>
    /// <c>Player::RemoveProduction</c> S 00583930 with <c>Production::Shutdown</c> S 00597680.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void RemoveProduction(AiProduction p)
    {
        p.Cell?.RemoveProduction(p);
        p.Cell = null;
        if (p.Building is { } b)
        {
            b.Productions.Remove(p);
            p.Building = null;
        }
        p.Active = false;
        Productions.Remove(p.Id);
    }
}
