using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// The navy's side of the one-shot sacrifice effects (quests-sacrifices-stats.md §3.2.7): the harbours every
/// <c>FunctionExploreHarbors</c> reveals and the ships a <c>FunctionDestroyShips</c> sinks. The sacrifice system uses the first
/// system in tick order that implements it (<see cref="NavySystem"/>); without one (a mod that removes the navy) the two
/// effects do nothing but set their fired bit.
/// </summary>
public interface ISacrificeNavy
{
    /// <summary>
    /// Every harbour object of the navy system in its order, with its cell (no owner filter; S 00660100).
    /// </summary>
    IReadOnlyList<(EntityId Id, MapPos Cell)> Harbours();

    /// <summary>
    /// The ships of a player whose construction is complete (both remaining-work values ≤ 0), in the navy's order (S 00660360).
    /// </summary>
    IReadOnlyList<(EntityId Id, MapPos Cell)> CompletedShipsOf(int player);

    /// <summary>
    /// <c>NNavy::Ship::ScheduleSinking</c>.
    /// </summary>
    void ScheduleSinking(EntityId ship);
}

/// <summary>
/// The map script's side of <c>FunctionRunScript</c> (1006, S 005b2410): the script global <c>sacrifice_execute(definition
/// id)</c> called when a map script is loaded. The sacrifice system uses the first system that implements it
/// (<see cref="MapScriptSystem"/>); without one the effect does nothing.
/// </summary>
public interface ISacrificeScript
{
    /// <summary>
    /// Calls <c>sacrifice_execute(definitionId)</c> if the map's script is loaded.
    /// </summary>
    void SacrificeExecute(int definitionId);
}

// The one-shot effects (quests-sacrifices-stats.md §3.2.7), read in Ghidra 2026-10-16: Sacrifice::UpdateTimedEffects
// S 00660960, Sacrifice::ApplyEffect S 00660500, give goods S 0065ffc0, heal S 00660270, reveal the target's buildings S 00660190,
// reveal harbours S 00660100, reveal the map S 00660020, sink ships S 00660360.
public sealed partial class SacrificeSystem
{
    /// <summary>
    /// The threshold test of the one-shots: types above this value (<c>0xf &lt; type</c>, S 00660960).
    /// </summary>
    public static int OneShotTypeAbove => 15;

    /// <summary>
    /// The radius of <c>FunctionExploreMap</c> (S 00660020): the whole map from cell (0, 0).
    /// </summary>
    public static int RevealMapRadius => 1000;

    /// <summary>
    /// <c>ai::logic::Sacrifice::UpdateTimedEffects</c> S 00660960, every tick of a running sacrifice: nothing for a definition
    /// without effects; else <c>progress = float(u32(tick − start)) / float(u32(duration))</c> in float32, and every effect of a
    /// type above 15 whose threshold (as a float) is ≤ the progress and that has not fired is applied
    /// (<see cref="ApplyEffect"/>) and marked, in list order. A duration of 0 is not guarded (the float division gives infinity,
    /// or NaN on the start tick, which no threshold passes).
    /// </summary>
    void UpdateTimedEffects(RunningSacrifice s)
    {
        var effects = s.Def.Effects;
        if (effects.Count == 0) return;
        float elapsed = (float)unchecked((uint)(World.Tick - s.StartTick));
        float duration = (float)unchecked((uint)s.Def.Duration);
        for (int i = 0; i < effects.Count; i++)
        {
            var e = effects[i];
            if ((int)e.Type <= OneShotTypeAbove) continue;
            float progress = elapsed / duration;
            if (!((float)e.Threshold <= progress) || s.Fired[i]) continue;
            ApplyEffect(s, e);
            s.Fired[i] = true;
        }
    }

    /// <summary>
    /// <c>Sacrifice::ApplyEffect</c> S 00660500: 1001 goods into the building's output stock, 1003 heal the owner's soldiers,
    /// 1004 reveal the target's buildings, 1005 reveal every harbour, 1006 the map script's <c>sacrifice_execute</c>, 1007 reveal
    /// the map, 1008 sink the target's finished ships; 1000, 1002 and any other type nothing.
    /// </summary>
    void ApplyEffect(RunningSacrifice s, SacrificeEffect e)
    {
        switch (e.Type)
        {
            case SacrificeEffectType.FunctionGoodExchange:
                GiveGoods(s, e);
                break;
            case SacrificeEffectType.FunctionSoldierHeal:
                HealOwnUnits(s);
                break;
            case SacrificeEffectType.FunctionExploreEnemy:
                RevealTargetBuildings(s);
                break;
            case SacrificeEffectType.FunctionExploreHarbors:
                RevealHarbours(s, e.Arg1);
                break;
            case SacrificeEffectType.FunctionRunScript:
                World.Systems.OfType<ISacrificeScript>().FirstOrDefault()?.SacrificeExecute(s.DefinitionId);
                break;
            case SacrificeEffectType.FunctionExploreMap:
                if (World.TryGetSystem<MapSystem>(out var map)) map.ExploreArea(new MapPos(0, 0), RevealMapRadius, s.Owner);
                break;
            case SacrificeEffectType.FunctionDestroyShips:
                SinkTargetShips(s);
                break;
        }
    }

    /// <summary>
    /// <c>Sacrifice::ApplyGiveGoods</c> S 0065ffc0: <c>arg2</c> times one unit of good <c>arg1</c> into the building's output
    /// stock (its worker carries them to the flag, one per walk), then <c>Statistics::AddGoodAmount(building owner, good, arg2)</c>,
    /// also for a non-positive count.
    /// </summary>
    void GiveGoods(RunningSacrifice s, SacrificeEffect e)
    {
        if (BuildingOf(s.Building) is not { } b || e.Good?.Entry is not { } good) return;
        for (int i = 0; i < e.Arg2; i++) b.OutputStock.AddOne(good);
        if (World.TryGetSystem<StatisticsSystem>(out var statistics)) statistics.AddGoodAmount(b.Owner, good, e.Arg2);
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>Sacrifice::ApplyHealOwnUnits</c> S 00660270: every soldier of the owner, in the settler system's soldier list, gets the
    /// "heal" callback and full life points (<c>Livepoints::RestoreToMax</c> S 0065da20: the profession's <c>health</c>). The second
    /// half, clearing the remembered life points of the soldiers stocked in the owner's occupied barracks (<c>SettlerSpawn +0x10</c>),
    /// comes with the stocked soldiers (village-buildings.md §3.11).
    /// </summary>
    void HealOwnUnits(RunningSacrifice s)
    {
        if (!World.TryGetSystem<SettlerSystem>(out var settlers)) return;
        foreach (var settler in settlers.Of(SettlerType.Soldier).ToArray())
        {
            if (settler is not Soldier soldier || soldier.Player != s.Owner) continue;
            World.Emit(new SacrificeEffectApplied(SacrificeEffectKind.HealUnit, soldier.Id) { Sacrifice = s.Id, Owner = s.Owner, Cell = soldier.Cell });
            soldier.HitPoints = (soldier.Profession.Definition as GoodDef)?.Soldier.Health ?? soldier.HitPoints;
        }
    }

    /// <summary>
    /// <c>Sacrifice::ApplyRevealTargetBuildings</c> S 00660190: every building of the target, in the building vector, whose type
    /// has an explore radius above 0 and whose territory updater is active: the "reveal building" callback, then its explore
    /// radius explored around it for the owner.
    /// </summary>
    void RevealTargetBuildings(RunningSacrifice s)
    {
        if (Village is not { } village || !World.TryGetSystem<MapSystem>(out var map)) return;
        foreach (var b in village.Buildings.ToArray())
        {
            int radius = b.Definition.Military.ExploreRadius;
            if (b.Owner != s.Target || radius <= 0 || !b.TerritoryActive) continue;
            World.Emit(new SacrificeEffectApplied(SacrificeEffectKind.RevealBuilding, b.Id) { Sacrifice = s.Id, Owner = s.Owner, Cell = b.Cell });
            map.ExploreArea(b.Cell, radius, s.Owner);
        }
    }

    /// <summary>
    /// <c>Sacrifice::ApplyRevealHarbors</c> S 00660100: every harbour of the navy (no owner filter): the callback, then a disc of
    /// <c>arg1</c> explored for the owner.
    /// </summary>
    void RevealHarbours(RunningSacrifice s, int radius)
    {
        if (World.Systems.OfType<ISacrificeNavy>().FirstOrDefault() is not { } navy || !World.TryGetSystem<MapSystem>(out var map)) return;
        foreach (var (id, cell) in navy.Harbours())
        {
            World.Emit(new SacrificeEffectApplied(SacrificeEffectKind.RevealNavyObject, id) { Sacrifice = s.Id, Owner = s.Owner, Cell = cell });
            map.ExploreArea(cell, radius, s.Owner);
        }
    }

    /// <summary>
    /// <c>Sacrifice::ApplySinkTargetShips</c> S 00660360: every ship of the target whose construction is complete is scheduled to
    /// sink, then gets the callback; ships on the slipway are spared.
    /// </summary>
    void SinkTargetShips(RunningSacrifice s)
    {
        if (World.Systems.OfType<ISacrificeNavy>().FirstOrDefault() is not { } navy) return;
        foreach (var (id, cell) in navy.CompletedShipsOf(s.Target))
        {
            navy.ScheduleSinking(id);
            World.Emit(new SacrificeEffectApplied(SacrificeEffectKind.SinkShip, id) { Sacrifice = s.Id, Owner = s.Owner, Cell = cell });
        }
    }
}
