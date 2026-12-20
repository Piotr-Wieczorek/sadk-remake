using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Statistics;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// Ownership change (village-buildings.md §3.16, military.md §3.8 "Re-binding on transfer"): TransferBuildingOwnership S
/// 0055a210, Building::ctor_Transfer S 0055d4e0, ConquerBuilding S 0055a890, TransferAllBuildingsOfPlayer S 0055aac0. The
/// military is its only in-match caller (a capture); the script's vi_changePlayerOfBuilding and the player transfer come with the
/// scripts.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>NVillage::System::TransferBuildingOwnership(old, newOwner, notify)</c> S 0055a210, in this order: the type, anchor,
    /// variant, entrance flag, fight, hit points and attacker list remembered; <c>!Lost Military Building to enemy.</c> to the old
    /// owner; the old building torn down without effects (<c>destroyed</c>, no spill) and its flag removed; the new building made
    /// for the new owner (<c>ctor_Transfer</c>: fresh components, a new id, the old variant, the footprint blocked, the territory
    /// active at once), appended, its flag attached, completed, indexed, its productivity reset when it has a product and is not a
    /// catapult; <c>!Military Building conquered.</c> to the new owner; the attackers linked, the hit points restored, the fight
    /// re-attached (the defender stays the old owner). The remake's components (mods.md §14.2) go over to the new building with
    /// their states, before its construction completes. Returns the new building.
    /// </summary>
    public Building? TransferBuildingOwnership(Building old, int newOwner, bool notify)
    {
        if (!byId.ContainsKey(old.Id) || !PlayerTable.IsSlot(newOwner) || old.Type is not { } type) return null;
        var map = World.System<MapSystem>();
        var (cell, variant, tribe, flagId, fight, hitpoints) = (old.Cell, old.VariantKey, old.Tribe, old.EntranceFlag, old.Fight, old.Hitpoints);
        if (notify) PostMessage(old.Owner, "!Lost Military Building to enemy.", 1, old);
        old.Destroyed = true;
        old.RemovalReason = RemoveReason.Transferred;
        var components = TakeComponents(old);
        RemoveBuilding(old, false);
        var attackers = removedAttackers;
        if (World.TryGetSystem<StreetNetSystem>(out var net) && net.FlagById(flagId) is { } oldFlag) net.RemoveFlag(oldFlag.Id);
        var owner = World.System<PlayerTable>()[newOwner];
        var b = new Building
        {
            Village = this, Type = type, TypeId = type.Id, Owner = newOwner, Cell = cell, FinePos = cell.SampleVertex, VariantKey = variant, Tribe = tribe,
            Ticker = new(GameConfig.Buildings.WorkerTickerPeriod),
        };
        b.Id = World.Ids.NewId();
        b.DepotFlag08 = true;
        b.Hitpoints = b.Definition.Health;
        b.Requests.Transport = TransportSys;
        b.TerritoryBonus = Sacrifices?.TerritoryBonus(newOwner) ?? 0;
        b.Entrance = EntrancePosition(b);
        if (map.InMap(cell)) map.SetBits(cell, GridBits.Blocked);
        foreach (var c in b.FootprintCells)
            if (map.InMap(c)) map.SetBits(c, GridBits.Building);
        b.ConstructionType = type;
        b.BulldozingType = type;   // Bulldozing::ctor S 00567de0 in ctor_Transfer S 0055d4e0: the type transferred
        GiveComponents(b, components);
        ActivateTerritory(b, map);
        if (map.InMap(cell)) map.SetObject(cell, EntityKind.Building, b.Id);
        World.Emit(b.Added(AddReason.Transferred));
        Ai?.BuildingAdded(b);
        byId[b.Id] = b;
        buildings.Add(b);
        AttachEntranceFlag(b, map);
        CompleteConstruction(b);
        IndexBuilding(b);
        var d = b.Definition;
        if ((d.Production.Product.Good is not null && !d.Military.Catapult || d.Production.PlantingDeposit is not null)
            && World.TryGetSystem<StatisticsSystem>(out var statistics))
            statistics.Productivity.Reset(Unique(b));
        if (notify) PostMessage(newOwner, "!Military Building conquered.", 1, b);
        b.Hitpoints = hitpoints;
        MilitarySys?.FightController.Rebind(b, attackers, fight);
        RecountStocks(owner);
        return b;
    }

    /// <summary>
    /// <c>NVillage::System::ConquerBuilding</c> S 0055a890 (read 2026-10-16): the output and then the input stock moved aside
    /// (<c>Stock::MoveAllTo</c> into two static stocks, the old building's stocks so empty), whether the old building had a worker
    /// (<c>workerCount != 0</c>), the present soldiers in no fight counted per level of the old owner's tribe (kind
    /// <c>soldierKind</c>), the transfer without messages, then a worker made on the new building when there was one
    /// (<c>Workers::SpawnWorker</c> S 0055b6a0, <see cref="SpawnWorker"/>: the type's worker created at the entrance, inside), one
    /// soldier per counted soldier at the same level of the new owner's tribe (a level the new tribe lacks spawns nothing,
    /// [deviation: crash] S 0055a890: the original would look up an undefined good), and the output and input stocks moved
    /// back.
    /// </summary>
    public Building? ConquerBuilding(Building old, int newOwner)
    {
        var output = new Stock();
        var input = new Stock();
        old.OutputStock.MoveAllTo(output);
        old.InputStock.MoveAllTo(input);
        bool hadWorker = old.WorkerCount != 0;
        var counts = new List<(int Level, int Count)>();
        if (MilitarySys is { } military && OwnerTribe(old) is { } oldTribe)
            foreach (int level in SoldierTable.LevelRange(MilitaryConfig, oldTribe, old.SoldierKind, false))
            {
                int n = old.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.Garrisons.IsPresentInBuilding(s, false) && military.Garrisons.LevelOf(s) == level);
                counts.Add((level, n));
            }
        var b = TransferBuildingOwnership(old, newOwner, false);
        if (b is null)
        {
            // the remake's refusal (no such building, no slot, no type), which the original does not have: the stocks go back
            output.MoveAllTo(old.OutputStock);
            input.MoveAllTo(old.InputStock);
            return null;
        }
        if (hadWorker) SpawnWorker(b);
        if (MilitarySys is { } m2)
            foreach (var (level, n) in counts)
                for (int i = 0; i < n; i++) m2.Garrisons.SpawnSoldier(b, level);
        output.MoveAllTo(b.OutputStock);
        input.MoveAllTo(b.InputStock);
        return b;
    }

    /// <summary>
    /// <c>TransferAllBuildingsOfPlayer(from, to)</c> S 0055aac0: two passes over the vector, territory buildings first, then the
    /// rest; a building with construction work left is removed without spilling, every other one conquered (appended at the end).
    /// </summary>
    public void TransferAllBuildingsOfPlayer(int from, int to)
    {
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < buildings.Count;)
            {
                var b = buildings[i];
                if (b.Owner != from || pass == 0 && !b.Definition.Military.TerritoryBuilding)
                {
                    i++;
                    continue;
                }
                if (b.Construction.IsUnderConstruction) RemoveBuilding(b, false);
                else ConquerBuilding(b, to);
            }
    }
}
