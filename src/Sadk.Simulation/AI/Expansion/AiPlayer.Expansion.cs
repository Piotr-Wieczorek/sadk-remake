using Core.Game.AI.Expansion;
using Core.Game.AI.Needs;
using Core.Game.Navy;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

// The player's expansion modules (ai-player.md §2.1, §3.2, §3.8, §3.11 threat sums, §4, §7; read 2026-10-16): the territory map
// and the two resource annotation grids, ResourceSystem, ExpansionSystem, MilitaryBuildingCreation (the first module of
// MilitarySystem), ConqueredContinents, the harbours.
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
    /// <c>MilitarySystem+0x0c</c>.
    /// </summary>
    public MilitaryBuildingCreation MilitaryCreation { get; private set; } = null!;

    /// <summary>
    /// <c>MilitarySystem+0x08</c>: its active byte (<c>MilitarySystem::Activate</c> S 00584d00 sets it after its modules).
    /// </summary>
    public bool MilitaryActive { get; private set; }

    /// <summary>
    /// +0x8c.
    /// </summary>
    public ConqueredContinents Conquered { get; private set; } = null!;

    /// <summary>
    /// <c>AttackExecution+0x40</c>, source 4 of the expansion (§3.8): the request the attack execution posts when an enemy building
    /// is too strong (<see cref="UpdateAttackExecution"/>); the expansion system reads and clears it
    /// (<c>AttackExecution::ClearExpansionTarget</c> S 005a0610).
    /// </summary>
    public ExpansionTarget AttackExpansionTarget { get; } = new();

    partial void CreateExpansionModules()
    {
        TerritoryMap = new TerritoryMap();
        ResourceAdds = new ResourceMapAdds();
        LowResResourceAdds = new LowResResourceMapAdds();
        ResourceAi = new AiResourceSystem(this);
        Expansion = new ExpansionSystem(this);
        MilitaryCreation = new MilitaryBuildingCreation(this);
        Conquered = new ConqueredContinents();
    }

    /// <summary>
    /// <c>TerritoryMap::Initialize</c> S 00591dd0.
    /// </summary>
    partial void ActivateTerritory() => TerritoryMap.Initialize(Map.Width, Map.Height);

    /// <summary>
    /// The expansion part of <c>Player::Activate</c> S 00582870, in its order: the expansion system (S 00590bd0); the military
    /// system's activation (<c>MilitarySystem::Activate</c> S 00584d00): MilitaryBuildingCreation (S 00599f80: the ranking built),
    /// the AttackSystem and the limiter (<see cref="ActivateAttacks"/>), its byte; MilitaryBuildingCreation registered as an order
    /// owner; the resource system active; the two annotation grids made and sized from the shared maps.
    /// <para>[TODO] S 00584d00: MilitarySettings, SoldierCreation, CatapultConstruction (S 005991a0), WeaponProduction and
    /// CoinProduction (S 00598880), MilitaryUpgrade (S 005981b0) and Casern (S 00597cf0) are activated there too, and
    /// CatapultConstruction and Casern registered as order owners (S 00582870): those modules are not built.</para>
    /// </summary>
    partial void ActivateExpansion()
    {
        Expansion.Activate();
        MilitaryCreation.Activate();
        ActivateAttacks();
        MilitaryActive = true;
        Construction.RegisterOrderOwner(MilitaryCreation);
        ResourceAi.Active = true;
        ResourceAdds = new ResourceMapAdds();
        LowResResourceAdds = new LowResResourceMapAdds();
        ResourceAdds.Initialize(System.ResourceMap);
        LowResResourceAdds.Initialize(System.LowResResourceMap);
    }

    partial void ActivateConquered() => Conquered.Active = true;

    /// <summary>
    /// The expansion part of <c>Player::Deactivate</c> S 005839a0: the military system and the expansion system deactivated, the
    /// territory map reset, the annotation grids dropped, the resource system deactivated (its queue released), the conquered
    /// continents cleared.
    /// </summary>
    partial void DeactivateExpansion()
    {
        MilitaryCreation.Deactivate();
        DeactivateAttacks();
        MilitaryActive = false;
        Expansion.Deactivate();
        TerritoryMap.Reset();
        ResourceAdds.Reset();
        LowResResourceAdds.Reset();
        ResourceAi.Deactivate();
        Conquered.Deactivate();
    }

    /// <summary>
    /// Rows 4 and 5 of §4 (<c>Player::Update</c> S 00582af0): the resource system every 23 ticks, then the expansion system.
    /// </summary>
    partial void UpdateExpansion(uint t)
    {
        if (t % 23 == 0) ResourceAi.UpdateExpansionTarget();
        Expansion.Update(t);
    }

    /// <summary>
    /// Row 6 of §4, <c>MilitarySystem::Update</c> S 00585380 (read 2026-10-25), in its order: MilitaryBuildingCreation (311), the
    /// AttackSystem (141), the attack watches (127, ascending fight Unique), the MilitaryLimiter (53).
    /// <para>[TODO] S 00585380: MilitarySettings 53 (S 00599d60) after MilitaryBuildingCreation; SoldierCreation 409 (S 00599860),
    /// CatapultConstruction 5 (S 00599220) and its production 141 (S 005993c0), WeaponProduction 631 (S 00598950), CoinProduction
    /// 647 (S 00598640), MilitaryUpgrade 37 (S 005982a0) and Casern 3 (S 00598110) between the AttackSystem and the watches: not
    /// built.</para>
    /// </summary>
    partial void UpdateMilitary(uint t)
    {
        if (t % 311 == 0) MilitaryCreation.Update();
        if (t % 141 == 0) UpdateAttackSystem();
        if (t % 127 == 0) EvaluateAttackWatches();
        if (t % 53 == 0) UpdateLimiter(t);
    }

    /// <summary>
    /// Row 13 of §4: <c>ConqueredContinents::Rebuild</c> S 0058b600 every 1323 ticks.
    /// </summary>
    partial void UpdateConquered(uint t)
    {
        if (t % 1323 == 0) Conquered.Rebuild(Cells);
    }

    /// <summary>
    /// <c>Building::Init</c> S 00596ba0: a casern raises <c>counters[4]</c> of the territory element at its position.
    /// </summary>
    partial void OnCasernAdded(MapPos cell) => TerritoryMap.At(GridPos.LowResOf(cell)).Counters[4]++;

    /// <summary>
    /// <c>Player::OnBuildingRemoved</c> S 005836d0: a catapult type halves <c>counters[2]</c> of the territory element at its
    /// position.
    /// </summary>
    partial void OnCatapultRemoved(MapPos cell)
    {
        var e = TerritoryMap.At(GridPos.LowResOf(cell));
        e.Counters[2] >>= 1;
    }

    /// <summary>
    /// <c>NAI_UnlinkNeedResourceCell</c> S 00597ac0: <c>ResourceMapAdds::UnclaimCell</c> S 0058efc0.
    /// </summary>
    partial void ReleaseClaim(AiNeed n) => ResourceAdds.Unclaim(n);

    /// <summary>
    /// <c>NAI_UnlinkNeedResourceSystem</c> S 00597a90: off the resource system's queue.
    /// </summary>
    partial void Dequeue(AiNeed n) => ResourceAi.Remove(n);

    /// <summary>
    /// <c>Player::AddHarbor</c> S 00584100 after the navy test: <c>Harbor::Init</c> S 0058a850 (the flag's Unique, no id drawn; the
    /// exits of the flag's navy harbour that have a ship route, <c>CountExitsWithShipRoute</c> S 0058a710; the continent of the
    /// first such exit's cell, <c>GetContinentId</c> S 0058a790), filed by Unique, then linked to the AI cell at the flag
    /// (made when missing) through <c>Cell::AddHarbor</c>.
    /// </summary>
    partial void AddHarborOf(Flag flag)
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
    /// </summary>
    partial void RemoveHarborOf(Flag flag)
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

    /// <summary>
    /// <c>MilitarySystem::SumOwnGridValue3x3(k, p)</c> S 00584d80: the player's own military map, <c>value[k]</c> over the 3 x 3
    /// cells around <c>p</c> inside the grid (dx outer, dy inner), weight 0.5, except 1.0 at offset (+1, +1)
    /// ([original-bug] S 00584d80: the original's quirk, §3.11; the Refined mod does not change it).
    /// </summary>
    public float SumOwnGridValue3x3(int k, GridPos p)
    {
        float sum = 0f;
        var map = System.MilitaryMaps[GamePlayer.Index];
        for (int dx = -1; dx < 2; dx++)
            for (int dy = -1; dy < 2; dy++)
            {
                float weight = dx == 1 && dy == 1 ? 1.0f : 0.5f;
                var c = new GridPos(p.X + dx, p.Y + dy);
                if (map.Contains(c)) sum = map.At(c).Value(k) * weight + sum;
            }
        return sum;
    }

    /// <summary>
    /// <c>SumAlliedGridValue3x3</c> S 00584e90 (<c>enemies</c> false: every active game player that is not an enemy, the AI
    /// itself included) and <c>SumEnemyGridValue3x3</c> S 00584ff0 (<c>enemies</c> true): per 3 x 3 cell (dx outer, dy inner,
    /// weights as <see cref="SumOwnGridValue3x3"/>), per slot 0..7, <c>value[k]</c> of the slot's military map.
    /// </summary>
    public float SumGridValue3x3(int k, GridPos p, bool enemies)
    {
        float sum = 0f;
        var players = System.Players;
        var maps = System.MilitaryMaps;
        for (int dx = -1; dx < 2; dx++)
            for (int dy = -1; dy < 2; dy++)
            {
                float weight = dx == 1 && dy == 1 ? 1.0f : 0.5f;
                var c = new GridPos(p.X + dx, p.Y + dy);
                for (int i = 0; i < PlayerTable.SlotCount && i < maps.Count; i++)
                {
                    if (!players[i].Active || !maps[i].Contains(c)) continue;
                    if (IsEnemy(i) != enemies) continue;
                    sum = maps[i].At(c).Value(k) * weight + sum;
                }
            }
        return sum;
    }

    /// <summary>
    /// <c>MilitarySystem::GetEnemyMinusAlliedGridValue(k, p)</c> S 00585240: the enemy sum minus the allied sum.
    /// </summary>
    public float EnemyMinusAllied(int k, GridPos p) => SumGridValue3x3(k, p, true) - SumGridValue3x3(k, p, false);

    /// <summary>
    /// ResourceMapAdds, LowResResourceMapAdds (<c>Player::Store</c> S 00583180).
    /// </summary>
    partial void WriteResourceAdds(ChecksumWriter w)
    {
        ResourceAdds.Write(w);
        LowResResourceAdds.Write(w);
    }

    partial void WriteTerritory(ChecksumWriter w) => TerritoryMap.Write(w);

    partial void WriteExpansion(ChecksumWriter w) => Expansion.Write(w);

    /// <summary>
    /// <c>MilitarySystem::Store</c> S 00585280: active, MilitaryBuildingCreation, the AttackSystem, the attack watches, the fight
    /// history, the MilitaryLimiter (<see cref="WriteAttacks"/>).
    /// <para>[TODO] S 00585280: MilitarySettings before the AttackSystem and SoldierCreation, CatapultConstruction,
    /// WeaponProduction, CoinProduction, MilitaryUpgrade and Casern after it are not built and not written.</para>
    /// </summary>
    partial void WriteMilitary(ChecksumWriter w)
    {
        w.Bool(MilitaryActive);
        MilitaryCreation.Write(w);
        WriteAttacks(w);
    }

    partial void WriteResourceSystem(ChecksumWriter w) => ResourceAi.Write(w);

    partial void WriteConquered(ChecksumWriter w) => Conquered.Write(w);
}
