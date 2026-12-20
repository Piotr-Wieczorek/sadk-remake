using Sadk.Engine;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// The navy's side of the one-shot sacrifice effects (quests-sacrifices-stats.md §3.2.7): the harbours every
/// <c>FunctionExploreHarbors</c> reveals and the ships a <c>FunctionDestroyShips</c> sinks. The sacrifice system uses the first
/// system in tick order that implements it (<see cref="NavySystem"/>); without one (a mod that removes the navy) the two
/// effects do nothing but set their fired bit.
/// </summary>
[ModApi(Since = "0.4")]
[Service("sacrifice.navy")]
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
/// id)</c> called when a map script is loaded. The sacrifice system asks the service <c>sacrifice.script</c>
/// (<see cref="MapScriptSystem"/>); without one the effect does nothing.
/// </summary>
[ModApi(Since = "0.4")]
[Service("sacrifice.script")]
public interface ISacrificeScript
{
    /// <summary>
    /// Calls <c>sacrifice_execute(definitionId)</c> if the map's script is loaded.
    /// </summary>
    void SacrificeExecute(int definitionId);
}

/// <remarks>
/// <para>
/// The one-shot effects (quests-sacrifices-stats.md §3.2.7), read in Ghidra 2026-10-16: Sacrifice::UpdateTimedEffects S
/// 00660960, Sacrifice::ApplyEffect S 00660500, give goods S 0065ffc0, heal S 00660270, reveal the target's buildings S
/// 00660190, reveal harbours S 00660100, reveal the map S 00660020, sink ships S 00660360.
/// </para>
/// </remarks>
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
    /// without effects; else <c>progress = float(u32(tick − start)) / float(u32(duration))</c> in float32, and every effect that
    /// fires once (the original's types above 15, <see cref="ISacrificeEffect.FiresOnce"/>) whose threshold (as a float) is ≤ the
    /// progress and that has not fired is applied (<c>Sacrifice::ApplyEffect</c> S 00660500, the effect registered under its
    /// name: <see cref="ISacrificeEffect.Fire"/>) and marked, in list order. A duration of 0 is not guarded (the float division
    /// gives infinity, or NaN on the start tick, which no threshold passes).
    /// [decision: closed — a step of the sacrifices' tick; what an effect does when it fires is its ISacrificeEffect.Fire]
    /// </summary>
    void UpdateTimedEffects(RunningSacrifice s)
    {
        var effects = EffectsOf(s);
        if (effects.Length == 0) return;
        float elapsed = (float)unchecked((uint)(World.Tick - s.StartTick));
        float duration = (float)unchecked((uint)s.Def.Duration);
        for (int i = 0; i < effects.Length; i++)
        {
            var e = effects[i];
            if (!e.Code.FiresOnce) continue;
            float progress = elapsed / duration;
            if (!(SacrificeEffectValues.Threshold(e.Row, e.Use) <= progress) || s.Fired[i]) continue;
            e.Code.Fire(new SacrificeEffectContext(this, s, e.Row, e.Use));
            s.Fired[i] = true;
        }
    }

    /// <summary>
    /// One effect of a definition with the code its name resolves to: a row of the original's table (<see cref="Row"/>) or a
    /// named use (<see cref="Use"/>).
    /// </summary>
    internal readonly record struct ResolvedEffect(ISacrificeEffect Code, SacrificeEffect? Row, SlotUse? Use);

    readonly Dictionary<RegistryEntry, ResolvedEffect[]> resolvedEffects = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<SacrificeEffectType, ISacrificeEffect> unknownEffects = new();

    /// <summary>
    /// The effects of a sacrifice's definition in order, each with its code (<see cref="SacrificeEffectNames"/>): the rows of
    /// <see cref="SacrificeDef.Effects"/> by their type's name, then <see cref="SacrificeDef.NamedEffects"/> by theirs. A row
    /// whose type has no name, or whose name no mod registers, runs as the original runs an unknown type.
    /// </summary>
    internal ResolvedEffect[] EffectsOf(RunningSacrifice s)
    {
        if (resolvedEffects.TryGetValue(s.Definition, out var done)) return done;
        var def = s.Def;
        var named = World.Named;
        var list = new ResolvedEffect[def.Effects.Count + def.NamedEffects.Count];
        for (int i = 0; i < def.Effects.Count; i++)
        {
            var row = def.Effects[i];
            if (SacrificeEffectNames.Of(row.Type) is not { } name || !named.TryGet<ISacrificeEffect>(SacrificeEffectNames.Registry, name, out var code))
            {
                if (!unknownEffects.TryGetValue(row.Type, out code)) unknownEffects[row.Type] = code = new UnknownSacrificeEffect(row.Type);
            }
            list[i] = new ResolvedEffect(code, row, null);
        }
        for (int i = 0; i < def.NamedEffects.Count; i++)
        {
            var use = def.NamedEffects[i];
            if (!named.TryGet<ISacrificeEffect>(SacrificeEffectNames.Registry, use.Use, out var code))
                throw new InvalidOperationException($"the sacrifice {s.Definition.Key} names the effect {use.Use}, which no mod of the set registers");
            list[def.Effects.Count + i] = new ResolvedEffect(code, null, use);
        }
        resolvedEffects[s.Definition] = list;
        return list;
    }

    /// <summary>
    /// The map script's side of <c>FunctionRunScript</c> (1006): <c>sacrifice_execute(definition id)</c> when a script is loaded.
    /// What core.game's effect calls and a mod's effect may call.
    /// </summary>
    public void RunScript(RunningSacrifice s) => scriptSide?.SacrificeExecute(s.DefinitionId);

    /// <summary>
    /// <c>FunctionExploreMap</c> (1007, S 00660020): the whole map explored for the owner (<see cref="RevealMapRadius"/> from (0, 0)).
    /// What core.game's effect calls and a mod's effect may call.
    /// </summary>
    public void RevealMap(RunningSacrifice s)
    {
        if (World.TryGetSystem<MapSystem>(out var map)) map.ExploreArea(new MapPos(0, 0), RevealMapRadius, s.Owner);
    }

    /// <summary>
    /// The navy beside the sacrifices (<see cref="ISacrificeNavy"/>), null without one.
    /// </summary>
    internal ISacrificeNavy? NavySide => navySide;

    /// <summary>
    /// <c>Sacrifice::ApplyGiveGoods</c> S 0065ffc0: <c>arg2</c> times one unit of good <c>arg1</c> into the building's output
    /// stock (its worker carries them to the flag, one per walk), then <c>Statistics::AddGoodAmount(building owner, good, arg2)</c>,
    /// also for a non-positive count. What core.game's effect calls and a mod's effect may call.
    /// </summary>
    public void GiveGoods(RunningSacrifice s, RegistryEntry? good, int count)
    {
        if (BuildingOf(s.Building) is not { } b || good is null) return;
        for (int i = 0; i < count; i++) b.OutputStock.AddOne(good);
        if (World.TryGetSystem<StatisticsSystem>(out var statistics)) statistics.AddGoodAmount(b.Owner, good, count);
        World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// <c>Sacrifice::ApplyHealOwnUnits</c> S 00660270: every soldier of the owner, in the settler system's soldier list, gets the
    /// "heal" callback and full life points (<c>Livepoints::RestoreToMax</c> S 0065da20: the profession's <c>health</c>). The second
    /// half, clearing the remembered life points of the soldiers stocked in the owner's occupied barracks (<c>SettlerSpawn +0x10</c>),
    /// comes with the stocked soldiers (village-buildings.md §3.11). What core.game's effect calls and a mod's effect may call.
    /// </summary>
    public void HealOwnUnits(RunningSacrifice s)
    {
        if (!World.TryGetSystem<SettlerSystem>(out var settlers)) return;
        foreach (var settler in settlers.Of(SettlerType.Soldier).ToArray())
        {
            if (settler is not Soldier soldier || soldier.Player != s.Owner) continue;
            World.Emit(new SacrificeEffectApplied(SacrificeEffectKind.HealUnit, soldier.Id) { Sacrifice = s.Id, Definition = s.Definition, Owner = s.Owner, Cell = soldier.Cell });
            soldier.HitPoints = (soldier.Profession.Definition as GoodDef)?.Soldier.Health ?? soldier.HitPoints;
        }
    }

    /// <summary>
    /// <c>Sacrifice::ApplyRevealTargetBuildings</c> S 00660190: every building of the target, in the building vector, whose type
    /// has an explore radius above 0 and whose territory updater is active: the "reveal building" callback, then its explore
    /// radius explored around it for the owner. What core.game's effect calls and a mod's effect may call.
    /// </summary>
    public void RevealTargetBuildings(RunningSacrifice s)
    {
        if (Village is not { } village || !World.TryGetSystem<MapSystem>(out var map)) return;
        foreach (var b in village.Buildings.ToArray())
        {
            int radius = b.Definition.Military.ExploreRadius;
            if (b.Owner != s.Target || radius <= 0 || !b.TerritoryActive) continue;
            World.Emit(new SacrificeEffectApplied(SacrificeEffectKind.RevealBuilding, b.Id) { Sacrifice = s.Id, Definition = s.Definition, Owner = s.Owner, Cell = b.Cell });
            map.ExploreArea(b.Cell, radius, s.Owner);
        }
    }

    /// <summary>
    /// <c>Sacrifice::ApplyRevealHarbors</c> S 00660100: every harbour of the navy (no owner filter): the callback, then a disc of
    /// <c>arg1</c> explored for the owner. What core.game's effect calls and a mod's effect may call.
    /// </summary>
    public void RevealHarbours(RunningSacrifice s, int radius)
    {
        if (navySide is not { } navy || !World.TryGetSystem<MapSystem>(out var map)) return;
        foreach (var (id, cell) in navy.Harbours())
        {
            World.Emit(new SacrificeEffectApplied(SacrificeEffectKind.RevealNavyObject, id) { Sacrifice = s.Id, Definition = s.Definition, Owner = s.Owner, Cell = cell });
            map.ExploreArea(cell, radius, s.Owner);
        }
    }
}
