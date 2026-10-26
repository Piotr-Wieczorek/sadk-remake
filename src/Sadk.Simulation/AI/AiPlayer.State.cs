using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

// The player's state in the original's Store order (ai-player.md §7; NAI::Player::Store S 00583180) and the harbours
// (Player::AddHarbor S 00584100). Each module writes its own fields; references are written as Uniques (−1 for none).
public sealed partial class AiPlayer
{
    /// <summary>
    /// <c>Casern.placementEnabled</c> (MilitarySystem +0x268): set when need creation reaches stage 2 (§3.3); the casern
    /// placement itself is the military half (§3.10).
    /// </summary>
    public bool CasernPlacementEnabled { get; internal set; }

    /// <summary>
    /// <c>Player::AddHarbor(flag)</c> S 00584100: only a flag with a navy object (+0x17c) becomes a harbour (Expansion/ files it
    /// into its cell).
    /// </summary>
    internal void AddHarbor(Flag flag)
    {
        if (!flag.Harbour.IsValid) return;
        AddHarborOf(flag);
    }

    partial void AddHarborOf(Flag flag);

    /// <summary>
    /// <c>Player::RemoveHarbor(flag)</c> S 005837d0: only while the flag still has its navy object (+0x17c); the harbour filed
    /// under the flag's Unique is taken out (Expansion/ unlinks it from its cell).
    /// </summary>
    internal void RemoveHarbor(Flag flag)
    {
        if (!flag.Harbour.IsValid) return;
        RemoveHarborOf(flag);
    }

    partial void RemoveHarborOf(Flag flag);

    /// <summary>
    /// <c>NAI::Player::Store</c> S 00583180: bActive; the profile id; and only when active: the start position, ConstructionSystem,
    /// NeedsArrangement, NeedsConstruction, ResourceMapAdds, LowResResourceMapAdds, the building map, needsA, needsB, the
    /// productions, TerritoryMap, CellSystem, ExpansionSystem, MilitarySystem, ResourceSystem, DestructionSystem, NeedCreation,
    /// LockSmith, FoodArrangement, GoodsArrangement, ProductionControl, ConqueredContinents, the nine switches, the harbour map,
    /// the forbidden harbour positions, the enemy exclusions, bEnabled.
    /// </summary>
    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        w.Int32(ProfileId);
        if (!Active) return;
        AiState.Pos(w, Start);
        Construction.Write(w);
        NeedsArrangement.Write(w);
        NeedsConstruction.Write(w);
        WriteResourceAdds(w);
        w.UInt32((uint)Buildings.Count);
        foreach (var b in Buildings.Values) WriteBuilding(w, b);
        WriteNeeds(w, NeedsA);
        WriteNeeds(w, NeedsB);
        w.UInt32((uint)Productions.Count);
        foreach (var p in Productions.Values)
        {
            w.Bool(p.Active);
            w.Int64(p.Id.Value);
            w.Int32(p.GoodId);
            AiState.Ref(w, p.Cell?.Id);
            AiState.Ref(w, p.Building?.Id);
            AiState.Ref(w, p.ServedNeed?.Id);
        }
        WriteTerritory(w);
        Cells.Write(w);
        WriteExpansion(w);
        WriteMilitary(w);
        WriteResourceSystem(w);
        WriteDestruction(w);
        NeedCreation.Write(w);
        WriteEconomy(w);
        WriteConquered(w);
        foreach (bool s in new[] { ExpansionEnabled, CoinProductionEnabled, NeedsEnabled, SacrificesEnabled, CatapultsLocalEnabled, WaterStreets,
                     ShipConstructionEnabled, ForestingEnabled, AttackAllowed })
            w.Bool(s);
        w.UInt32((uint)Harbors.Count);
        foreach (var h in Harbors.Values)
        {
            w.Bool(true);
            w.Int64(h.Id.Value);
            w.Int64(h.Flag.Value);
            AiState.Ref(w, h.AiCell?.Id);
            w.Int32(h.ExitCount);
            w.Int32(h.ContinentId);
        }
        w.UInt32((uint)ForbiddenHarborPositions.Count);
        foreach (var p in ForbiddenHarborPositions) AiState.Pos(w, p);
        w.UInt32((uint)EnemyExclusions.Count);
        foreach (int e in EnemyExclusions) w.Int32(e);
        w.Bool(Enabled);
        w.Bool(CasernPlacementEnabled);
    }

    static void WriteBuilding(ChecksumWriter w, AiBuilding b)
    {
        w.Bool(b.Active);
        w.Int64(b.Id.Value);
        AiState.Ref(w, b.Village?.Id);
        AiState.Ref(w, b.Cell?.Id);
        w.UInt32((uint)b.Needs.Count);
        foreach (var n in b.Needs) w.Int64(n.Id.Value);
        w.UInt32((uint)b.Productions.Count);
        foreach (var p in b.Productions) w.Int64(p.Id.Value);
    }

    static void WriteNeeds(ChecksumWriter w, SortedDictionary<EntityId, AiNeed> needs)
    {
        w.UInt32((uint)needs.Count);
        foreach (var n in needs.Values)
        {
            w.Bool(n.Active);
            w.Int64(n.Id.Value);
            w.Int32(n.GoodId);
            AiState.Ref(w, n.Cell?.Id);
            AiState.Ref(w, n.Production?.Id);
            AiState.Ref(w, n.Building?.Id);
            AiState.Pos(w, n.ResourcePos);
            w.Bool(n.PlacementPending);
            AiState.Ref(w, n.Child?.Id);
            AiState.Ref(w, n.Parent?.Id);
        }
    }

    /// <summary>
    /// ResourceMapAdds, LowResResourceMapAdds (Expansion/).
    /// </summary>
    partial void WriteResourceAdds(ChecksumWriter w);

    /// <summary>
    /// TerritoryMap (Expansion/).
    /// </summary>
    partial void WriteTerritory(ChecksumWriter w);

    /// <summary>
    /// ExpansionSystem (Expansion/).
    /// </summary>
    partial void WriteExpansion(ChecksumWriter w);

    /// <summary>
    /// MilitarySystem: MilitaryBuildingCreation (Expansion/) and the attack modules (Military/).
    /// </summary>
    partial void WriteMilitary(ChecksumWriter w);

    /// <summary>
    /// ResourceSystem (Expansion/).
    /// </summary>
    partial void WriteResourceSystem(ChecksumWriter w);

    /// <summary>
    /// DestructionSystem (Economy/).
    /// </summary>
    partial void WriteDestruction(ChecksumWriter w);

    /// <summary>
    /// LockSmith, FoodArrangement, GoodsArrangement, ProductionControl, in that order (Economy/).
    /// </summary>
    partial void WriteEconomy(ChecksumWriter w);

    /// <summary>
    /// ConqueredContinents (Expansion/).
    /// </summary>
    partial void WriteConquered(ChecksumWriter w);
}
