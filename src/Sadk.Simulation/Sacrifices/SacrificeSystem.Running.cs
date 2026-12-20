using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <remarks>
/// <para>
/// Running sacrifices (quests-sacrifices-stats.md §3.2.4..§3.2.9), read in Ghidra 2026-10-16:
/// SacrificePlayerData::StartSacrifice S 006624f0, RemoveSacrifice S 006620a0, UpdateSacrifices S 006621f0,
/// SacrificePlayerTable::RecomputeModifiers S 00662fb0, ApplySacrificesToAllPlayers S 00661ec0,
/// SacrificeRegenerations_RemoveExpired S 00662720, the territory toggle (StartToggleEffects S 00661cf0, StopToggleEffects S
/// 00661d60, Logic_RecalcTerritoryForPlayer S 00538d10, NVillage::System::RefreshTerritoryForPlayer S 00558800,
/// TerritoryUpdater::Refresh S 00565300).
/// </para>
/// </remarks>
public sealed partial class SacrificeSystem
{
    /// <summary>
    /// <c>NSacrifice::System::StartSacrifice</c> S 0065f5a0 → <c>SacrificePlayerData::StartSacrifice</c> S 006624f0 on the record
    /// of the building's owner: the sacrifice made (a new unique id, the start tick, one cleared fired bit per effect) and
    /// appended, building and sacrifice linked both ways, the "started" callback, the modifier tables rebuilt
    /// (<see cref="RecomputeModifiers"/>), then every effect's start in list order (<see cref="ISacrificeEffect.Started"/>: the
    /// original's territory toggle of type 14, <c>StartToggleEffects</c> S 00661cf0).
    /// [decision: closed — a step of StartOrdered, which a mod calls (after SetTarget): the building's state, its target and the consumed cost are StartOrdered's]
    /// </summary>
    RunningSacrifice StartSacrifice(Building b, RegistryEntry definition, int target)
    {
        var record = players[b.Owner];
        var s = new RunningSacrifice(World.Ids.NewId(), b.Owner, target, definition, World.Tick);
        record.Sacrifices.Add(s);
        s.Building = b.Id;
        b.Sacrifice.Active = s.Id;
        World.Emit(new SacrificeState(b.Id, SacrificeStateKind.Started)
            { Sacrifice = s.Id, Definition = definition, Owner = s.Owner, Target = s.Target, RemainingTicks = s.RemainingTicks(World.Tick) });
        RecomputeModifiers();
        foreach (var e in EffectsOf(s)) e.Code.Started(new SacrificeEffectContext(this, s, e.Row, e.Use));
        return s;
    }

    /// <summary>
    /// <c>SacrificePlayerData::RemoveSacrifice(unique)</c> S 006620a0, the only way a sacrifice ends: the "removed" callback; the
    /// unlink (the sacrifice's building cleared, <see cref="OnExpired"/> on the building's part); the cool-down started in the
    /// owner's record (a unique insert: an older entry keeps its tick); the sacrifice erased (the order of the rest kept); the
    /// tables rebuilt; then every effect's end in list order (<see cref="ISacrificeEffect.Ended"/>: the original's territory
    /// toggle of type 14 without notification, <c>StopToggleEffects</c> S 00661d60). <c>building</c> is the
    /// building when the caller has it (its destruction: it has already left the village's lookup). A mod ends a running sacrifice
    /// through it (<see cref="FindRunning"/>, <see cref="ActiveOf"/>) as its expiry does.
    /// </summary>
    public void RemoveSacrifice(RunningSacrifice s, Building? building = null)
    {
        var record = players.First(p => p.Sacrifices.Contains(s));
        building ??= BuildingOf(s.Building);
        World.Emit(new SacrificeState(s.Building, SacrificeStateKind.Removed)
            { Sacrifice = s.Id, Definition = s.Definition, Owner = s.Owner, Target = s.Target });
        s.Building = EntityId.None;
        if (building is not null) OnExpired(building, s);
        players[s.Owner].Regenerations.TryAdd(s.DefinitionId, World.Tick);
        record.Sacrifices.Remove(s);
        RecomputeModifiers();
        foreach (var e in EffectsOf(s)) e.Code.Ended(new SacrificeEffectContext(this, s, e.Row, e.Use));
    }

    /// <summary>
    /// <c>SacrificePlayerData::UpdateSacrifices</c> S 006621f0: each running sacrifice in list order, its one-shot effects
    /// (<see cref="UpdateTimedEffects"/>), then, when expired, its removal; the walk goes on with the element that moved into
    /// its place.
    /// [decision: closed — a step of the sacrifices' tick; a sacrifice's end is RemoveSacrifice, open]
    /// </summary>
    void UpdateSacrifices(SacrificePlayerData record)
    {
        var list = record.Sacrifices;
        for (int i = 0; i < list.Count;)
        {
            var s = list[i];
            UpdateTimedEffects(s);
            if (s.IsExpired(World.Tick))
            {
                RemoveSacrifice(s);
                continue;
            }
            i++;
        }
    }

    /// <summary>
    /// <c>SacrificeRegenerations_RemoveExpired</c> S 00662720: every cool-down with <c>u32(tick − start) &gt;=
    /// u32(regenerationDelay)</c> is erased, in ascending definition id. An entry whose definition the registry lacks goes too
    /// (the original would read a missing record).
    /// [decision: closed — a step of the sacrifices' tick]
    /// </summary>
    void RemoveExpiredRegenerations(SacrificePlayerData record)
    {
        if (record.Regenerations.Count == 0) return;     // the map's enumerator allocates even when it is empty
        List<int>? done = null;
        foreach (var (id, start) in record.Regenerations)
        {
            uint delay = Definition(id) is { } e ? unchecked((uint)DefOf(e).RegenerationDelay) : 0u;
            if (unchecked((uint)(World.Tick - start)) >= delay) (done ??= new()).Add(id);
        }
        if (done is null) return;
        foreach (int id in done) record.Regenerations.Remove(id);
    }

    /// <summary>
    /// <c>SacrificePlayerTable::RecomputeModifiers</c> S 00662fb0: all eight tables reset to neutral, then for players 0..7 and
    /// each of their running sacrifices in list order, the sacrifice offered to all eight tables
    /// (<c>ApplySacrificesToAllPlayers</c> S 00661ec0). The village's buildings then take their owner's territory bonus, which
    /// the original reads from the table whenever it needs a range (<c>Military::GetTerritoryRange</c> S 0055fca0).
    /// [decision: closed — the tables are a cache of the running sacrifices, rebuilt by StartSacrifice, RemoveSacrifice and the load]
    /// </summary>
    void RecomputeModifiers()
    {
        _ = ModifierKinds;
        foreach (var p in players) p.Modifiers.Reset();
        foreach (var p in players)
            foreach (var s in p.Sacrifices)
                foreach (var t in players) t.Modifiers.ApplySacrifice(s, EffectsOf(s));
        if (Village is { } village)
            foreach (var b in village.Buildings) b.TerritoryBonus = TerritoryBonus(b.Owner);
    }

    /// <summary>
    /// <c>Logic_RecalcTerritoryForPlayer(player, enable)</c> S 00538d10: the whole territory recomputed from every building's
    /// current range (<see cref="MapSystem.RecalcTerritoryAll"/>; the anchor of the player's first building in the building vector,
    /// or (−1, −1), is where the lost-territory message is posted, <c>enable</c> its notify flag); with <c>enable</c>, then
    /// <c>NVillage::System::RefreshTerritoryForPlayer</c> S 00558800: every territory building of the player, in the territory
    /// list's order, refreshes its updater (<see cref="VillageSystem.RefreshTerritory"/>, <c>TerritoryUpdater::Refresh</c>
    /// S 00565300: when active, the border contacts and, when the range now exceeds the explore radius, a disc of the range
    /// explored for the owner). What core.game's territory effect calls at its start and end, and a mod's effect may call.
    /// </summary>
    public void RecalcTerritoryForPlayer(int player, bool enable)
    {
        if (!World.TryGetSystem<MapSystem>(out var map) || Village is not { } village) return;
        var anchor = MapPos.None;
        foreach (var b in village.Buildings)
            if (b.Owner == player)
            {
                anchor = b.Cell;
                break;
            }
        map.RecalcTerritoryAll(anchor, enable);
        if (!enable) return;
        foreach (var b in village.TerritoryBuildings.ToArray())
            if (b.Owner == player) village.RefreshTerritory(b, map);
    }
}
