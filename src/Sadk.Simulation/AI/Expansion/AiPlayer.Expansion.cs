using Core.Game.AI.Expansion;
using Core.Game.AI.Military;
using Core.Game.AI.Needs;
using Core.Game.Navy;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The player's expansion modules (ai-player.md §2.1, §3.2, §3.8, §3.11 threat sums, §4, §7; read 2026-10-16): the territory
/// map and the two resource annotation grids, ResourceSystem, ExpansionSystem, MilitaryBuildingCreation (the first module of
/// MilitarySystem), ConqueredContinents, the harbours.
/// </para>
/// </remarks>
public sealed partial class AiPlayer
{
    /// <summary>
    /// +0x28.
    /// </summary>
    public TerritoryMap TerritoryMap { get; private set; } = null!;

    /// <summary>
    /// +0x68 / +0x6c: the per-player claims on the shared resource maps, made by <c>Activate</c> and dropped by <c>Deactivate</c>.
    /// </summary>
    public ResourceMapAdds ResourceAdds { get; private set; } = null!;

    /// <inheritdoc cref="ResourceAdds"/>
    public LowResResourceMapAdds LowResResourceAdds { get; private set; } = null!;

    /// <summary>
    /// +0x70 <c>ResourceSystem</c>.
    /// </summary>
    public AiResourceSystem ResourceAi { get; private set; } = null!;

    /// <summary>
    /// +0x2c.
    /// </summary>
    public ExpansionSystem Expansion { get; private set; } = null!;

    /// <summary>
    /// The player's <c>MilitarySystem</c>.
    /// </summary>
    public AiMilitarySystem Military { get; private set; } = null!;

    /// <summary>
    /// +0x8c.
    /// </summary>
    public ConqueredContinents Conquered { get; private set; } = null!;

    /// <summary>
    /// TerritoryMap, ResourceSystem, ExpansionSystem, MilitaryBuildingCreation, ConqueredContinents, the resource annotation
    /// grids.
    /// </summary>
    void CreateExpansionModules()
    {
        TerritoryMap = new TerritoryMap();
        ResourceAdds = new ResourceMapAdds();
        LowResResourceAdds = new LowResResourceMapAdds();
        ResourceAi = new AiResourceSystem(this);
        Expansion = new ExpansionSystem(this);
        Military = new AiMilitarySystem(this);
        Conquered = new ConqueredContinents();
    }

    /// <summary>
    /// <c>TerritoryMap::Initialize</c> S 00591dd0.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ActivateTerritory() => TerritoryMap.Initialize(Map.Width, Map.Height);

    /// <summary>
    /// The expansion part of <c>Player::Activate</c> S 00582870, in its order: the expansion system (S 00590bd0); the military
    /// system's activation (<c>MilitarySystem::Activate</c> S 00584d00): MilitaryBuildingCreation (S 00599f80: the ranking built),
    /// its modules and its byte (<see cref="AiMilitarySystem.Activate"/>; MilitaryBuildingCreation, CatapultConstruction and the
    /// Casern are order owners, <see cref="Core.Game.AI.Construction.ConstructionSystem.RegisterOrderOwners"/>); the resource system active;
    /// the two annotation grids made and sized from the shared maps.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ActivateExpansion()
    {
        Expansion.Activate();
        Military.Activate();
        ResourceAi.Active = true;
        ResourceAdds = new ResourceMapAdds();
        LowResResourceAdds = new LowResResourceMapAdds();
        ResourceAdds.Initialize(System.ResourceMap);
        LowResResourceAdds.Initialize(System.LowResResourceMap);
    }

    /// <summary>
    /// ConqueredContinents; the sacrifice manager follows with the military half.
    /// </summary>
    void ActivateConquered() => Conquered.Active = true;

    /// <summary>
    /// The expansion part of <c>Player::Deactivate</c> S 005839a0: the military system and the expansion system deactivated, the
    /// territory map reset, the annotation grids dropped, the resource system deactivated (its queue released), the conquered
    /// continents cleared.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void DeactivateExpansion()
    {
        Military.Deactivate();
        Expansion.Deactivate();
        TerritoryMap.Reset();
        ResourceAdds.Reset();
        LowResResourceAdds.Reset();
        ResourceAi.Deactivate();
        Conquered.Deactivate();
    }

    /// <summary>
    /// <c>NAI::Player::Refresh</c> S 005830d0 [known], after a map script changed the continents
    /// (<see cref="ComputerPlayerSystem.RefreshPlayersAndResourceMap"/>): the start continent read again from the start cell, the
    /// conquered continents cleared and deactivated (<c>ClearList10_ResetFlag8</c> S 0058b5c0), set active again and rebuilt
    /// (S 0058b600), then every cell's continent read again (<c>Cell::RefreshContinentId</c> S 005951b0: −1, then
    /// <c>EnsureContinentId</c>).
    /// <para>
    /// [original-bug] S 005830d0: the conquered continents are rebuilt before the cells read their new continents, so the set
    /// holds the cells' old ids until its next periodic rebuild (every 1323 AI ticks, <see cref="AiTaskNames.Conquered"/>). The remake
    /// keeps the order: a fix candidate.
    /// </para>
    /// <para>
    /// [deviation: crash] S 005830d0: a start cell outside the map gives −1, as at activation (the original indexes the grid
    /// unchecked and aborts).
    /// </para>
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void Refresh()
    {
        StartContinentId = Map.InMap(Start) ? Map.ContinentAt(Start) : -1;
        Conquered.Deactivate();
        Conquered.Active = true;
        Conquered.Rebuild(Cells);
        foreach (var c in Cells.All)
        {
            c.ContinentId = -1;
            c.EnsureContinentId();
        }
    }

    /// <summary>
    /// <c>Building::Init</c> S 00596ba0: a casern raises <c>counters[4]</c> of the territory element at its position.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void OnCasernAdded(MapPos cell) => TerritoryMap.At(GridPos.LowResOf(cell)).Counters[TerritoryMapElement.Caserns]++;

    /// <summary>
    /// <c>Player::OnBuildingRemoved</c> S 005836d0: a catapult type halves <c>counters[2]</c> of the territory element at its
    /// position.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void OnCatapultRemoved(MapPos cell)
    {
        var e = TerritoryMap.At(GridPos.LowResOf(cell));
        e.Counters[TerritoryMapElement.FailedCatapultOrders] >>= 1;
    }

    /// <summary>
    /// <c>NAI_UnlinkNeedResourceCell</c> S 00597ac0: <c>ResourceMapAdds::UnclaimCell</c> S 0058efc0.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void ReleaseClaim(AiNeed n) => ResourceAdds.Unclaim(n);

    /// <summary>
    /// <c>NAI_UnlinkNeedResourceSystem</c> S 00597a90: off the resource system's queue.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    void Dequeue(AiNeed n) => ResourceAi.Remove(n);

    /// <summary>
    /// <c>Player::AddHarbor</c> S 00584100 after the navy test: <c>Harbor::Init</c> S 0058a850 (the flag's Unique, no id drawn; the
    /// exits of the flag's navy harbour that have a ship route, <c>CountExitsWithShipRoute</c> S 0058a710; the continent of the
    /// first such exit's cell, <c>GetContinentId</c> S 0058a790), filed by Unique, then linked to the AI cell at the flag
    /// (made when missing) through <c>Cell::AddHarbor</c>.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void AddHarborOf(Flag flag)
    {
        var navyHarbour = World.TryGetSystem<NavySystem>(out var navy) ? navy.HarbourById(flag.Harbour) : null;
        int exits = 0, continent = -1;
        if (navyHarbour is not null)
            foreach (var e in navyHarbour.Exits)
            {
                if (!e.Route.IsValid) continue;
                exits++;
                if (continent == -1 && Map.InMap(e.Cell)) continent = Map.ContinentAt(e.Cell);
            }
        var h = new AiHarbor { Id = flag.Id, Flag = flag.Id, Cell = flag.Cell };
        h.ExitCount = exits;
        h.ContinentId = continent;
        Harbors[h.Id] = h;
        var pos = GridPos.CellOf(flag.Cell);
        var cell = Cells.At(pos) ?? Cells.AddCell(pos);
        cell.AddHarbor(h);
    }

    /// <summary>
    /// <c>Player::RemoveHarbor</c> S 005837d0 after the navy test: the harbour filed under the flag's Unique, <c>Harbor::Reset</c>
    /// S 0058a4d0 (unlinked from its AI cell, <c>NAI_UnlinkHarborCell</c> S 00597b90 with <c>Cell::RemoveHarbor</c> S 00594770; its
    /// flag reference cleared; no exits with a route, no continent), then deleted and erased from the map.
    /// [deviation: crash] S 005837d0: the original looks the entry up unchecked; a flag the AI never filed is left alone.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void RemoveHarborOf(Flag flag)
    {
        if (!Harbors.TryGetValue(flag.Id, out var h)) return;
        h.AiCell?.RemoveHarbor(h);
        h.AiCell = null;
        h.ExitCount = 0;
        h.ContinentId = -1;
        Harbors.Remove(flag.Id);
    }

    /// <summary>
    /// <c>Player::IsEnemy(p)</c> S 00583620: not in the script's exclusions and an enemy of the game player
    /// (<c>Player::IsEnemyOf</c>).
    /// </summary>
    public bool IsEnemy(int other) =>
        !EnemyExclusions.Contains(other) && PlayerTable.IsSlot(other) && GamePlayer.IsEnemyOf(System.Players[other]);

    /// <summary>
    /// <c>Need::GetMiningGood</c> S 00596ff0: the <c>miningGood</c> (GoodProperty +0xbc) of the need's good; −1 without one (a
    /// good the registry lacks is a fault in the original).
    /// </summary>
    public int MiningGoodOf(AiNeed n) => AiData.IdOf(Data.Good(n.GoodId)?.MiningGood);
}
