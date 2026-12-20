using System.Globalization;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// What one effect of a sacrifice does, registered by name (<see cref="SacrificeEffectAttribute"/>, mods.md §14.4): the
/// original's effect types under their names (<see cref="SacrificeEffectNames.Of"/>), a mod's own under its. The sacrifice
/// system asks every effect of a running sacrifice at four moments, each the place the original runs its effects:
/// <list type="bullet">
/// <item><description><see cref="Modify"/>: whenever the modifier tables are rebuilt (<c>RecomputeModifiers</c> S 00662fb0),
/// for the table of the sacrifice's target, as long as the sacrifice runs; the original's types below 15;</description></item>
/// <item><description><see cref="Started"/> and <see cref="Ended"/>: when the sacrifice starts (S 006624f0) and when it ends
/// by expiry, abort or the building's loss (S 006620a0), after the tables were rebuilt; the original's territory toggle of
/// type 14;</description></item>
/// <item><description><see cref="Fire"/>: once, on the first tick its threshold (a fraction of the duration) is reached, when
/// <see cref="FiresOnce"/> (<c>UpdateTimedEffects</c> S 00660960); the original's types above 15.</description></item>
/// </list>
/// Derive from <see cref="NamedSacrificeEffect"/> and override what your effect needs. One object serves every match, so it
/// keeps no state: what an effect remembers lives in a system of its mod (saved and checksummed there), found through the
/// context's <c>World.System&lt;T&gt;()</c>.
/// </summary>
[ModApi]
[Slot(SacrificeEffectNames.Registry, Pieces = true)]
public interface ISacrificeEffect : ISlotUseCheck
{
    /// <summary>
    /// The effect's part in a modifier table while the sacrifice runs (the table is reset before every rebuild).
    /// </summary>
    void Modify(in SacrificeModifierContext c);

    /// <summary>
    /// The sacrifice started (its costs were delivered).
    /// </summary>
    void Started(in SacrificeEffectContext c);

    /// <summary>
    /// The sacrifice ended: expired (<see cref="SacrificeEffectContext.Expired"/>), aborted or lost with its building.
    /// </summary>
    void Ended(in SacrificeEffectContext c);

    /// <summary>
    /// Whether the effect fires once at its threshold (<see cref="Fire"/>).
    /// </summary>
    bool FiresOnce { get; }

    /// <summary>
    /// The one-shot action, on the first tick the sacrifice's progress reaches the effect's threshold.
    /// </summary>
    void Fire(in SacrificeEffectContext c);

    /// <summary>
    /// The good a named use of the effect gives the sacrificing player, if any (the computer players score a sacrifice by it,
    /// <c>AiSacrificeState.GivenGood</c>); null by default.
    /// </summary>
    RegistryEntry? GivenGood(SlotUse use, Registry registry) => null;
}

/// <summary>
/// Registers a sacrifice effect (<see cref="ISacrificeEffect"/>) under its name.
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class SacrificeEffectAttribute(string name) : NamedAttribute(name);

/// <summary>
/// One effect of a running sacrifice at the moment the sacrifice system asks it: the sacrifice, and the effect as its
/// definition states it, a row of the original's table (<see cref="Row"/>, <see cref="SacrificeDef.Effects"/>) or a named use
/// (<see cref="Use"/>, <see cref="SacrificeDef.NamedEffects"/>) with its parameters.
/// </summary>
[ModApi]
public readonly record struct SacrificeEffectContext(SacrificeSystem Sacrifices, RunningSacrifice Sacrifice, SacrificeEffect? Row, SlotUse? Use)
{
    /// <summary>
    /// The match.
    /// </summary>
    public World World => Sacrifices.World;

    /// <summary>
    /// The player who made the sacrifice.
    /// </summary>
    public int Owner => Sacrifice.Owner;

    /// <summary>
    /// The player whose modifier table it changes (the owner, or an enemy for a hostile sacrifice).
    /// </summary>
    public int Target => Sacrifice.Target;

    /// <summary>
    /// The sacrifice building; null once the sacrifice was unlinked from it (at its end).
    /// </summary>
    public Building? Building => Sacrifices.BuildingOf(Sacrifice.Building);

    /// <summary>
    /// The effect's first value: the row's <c>arg1</c>, or the use's parameter <c>arg1</c> (0).
    /// </summary>
    public int Arg1 => SacrificeEffectValues.Arg(Row, Use, 1);

    /// <summary>
    /// The effect's second value: the row's <c>arg2</c>, or the use's parameter <c>arg2</c> (0).
    /// </summary>
    public int Arg2 => SacrificeEffectValues.Arg(Row, Use, 2);

    /// <summary>
    /// The fraction of the duration at which a one-shot fires: the row's threshold, or the use's parameter <c>threshold</c>
    /// (0: on the sacrifice's first tick).
    /// </summary>
    public float Threshold => SacrificeEffectValues.Threshold(Row, Use);

    /// <summary>
    /// The sacrifice ran its whole duration (at <see cref="ISacrificeEffect.Ended"/>: it expired, it was not aborted or lost).
    /// </summary>
    public bool Expired => Sacrifice.IsExpired(World.Tick);
}

/// <summary>
/// One effect of a running sacrifice offered to one player's modifier table (<c>SacrificeModifiers::ApplySacrifice</c>
/// S 00663630): the table is the target's, <see cref="Own"/> when the sacrifice is the table player's own.
/// </summary>
[ModApi]
public readonly record struct SacrificeModifierContext(SacrificeModifiers Table, RunningSacrifice Sacrifice, SacrificeEffect? Row, SlotUse? Use)
{
    /// <summary>
    /// The table's player made the sacrifice (the original's own rule; otherwise its hostile rule).
    /// </summary>
    public bool Own => Sacrifice.Owner == Table.Player;

    /// <summary>
    /// The effect's first value (<see cref="SacrificeEffectContext.Arg1"/>).
    /// </summary>
    public int Arg1 => SacrificeEffectValues.Arg(Row, Use, 1);
}

static class SacrificeEffectValues
{
    internal static int Arg(SacrificeEffect? row, SlotUse? use, int which) =>
        row is { } r ? (which == 1 ? r.Arg1 : r.Arg2) : use?.Int(which == 1 ? "arg1" : "arg2", 0) ?? 0;

    internal static float Threshold(SacrificeEffect? row, SlotUse? use)
    {
        if (row is { } r) return r.Threshold;
        if (use?.Get("threshold") is not { } v) return 0f;
        return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
            ? f
            : throw new FormatException($"{use.Use}: parameter threshold=\"{v}\" is not a number");
    }
}

/// <summary>
/// The base of a sacrifice effect: every moment does nothing, the effect fires once (at its threshold, 0 by default). A mod's
/// effect derives from it and overrides what it needs. A mod's effect under a name another registers (core.game's, a mod's
/// before it) wraps that one when its constructor takes <see cref="ISacrificeEffect"/> (<see cref="StackedPiece{TSelf, TContract}"/>):
/// then every member it does not override, and <c>base</c>, is the effect below.
/// <code><![CDATA[
/// [SlotImplementation("alchemy.restoreDeposits")]              // <Effect use="alchemy.restoreDeposits"/>
/// public sealed class RestoreDeposits : NamedSacrificeEffect
/// {
///     public override void Fire(in SacrificeEffectContext c) =>
///         c.World.System<AlchemySystem>().Restore(c.Owner);
/// }
///
/// [SlotImplementation("humanWave.superiority")]                // while it runs: the mod's modifier (ISacrificeModifier)
/// public sealed class Superiority() : ModifierEffect("humanWave.superiority");
/// ]]></code>
/// </summary>
[ModApi]
public abstract class NamedSacrificeEffect : StackedPiece<NamedSacrificeEffect, ISacrificeEffect>, ISacrificeEffect
{
    /// <summary>
    /// An effect of its own (or one that replaces the name).
    /// </summary>
    protected NamedSacrificeEffect() { }

    /// <summary>
    /// An effect over the one registered under its name before it.
    /// </summary>
    protected NamedSacrificeEffect(ISacrificeEffect below) : base(below) { }

    /// <inheritdoc/>
    public virtual void Modify(in SacrificeModifierContext c) => Below?.Modify(c);

    /// <inheritdoc/>
    public virtual void Started(in SacrificeEffectContext c) => Below?.Started(c);

    /// <inheritdoc/>
    public virtual void Ended(in SacrificeEffectContext c) => Below?.Ended(c);

    /// <inheritdoc/>
    public virtual bool FiresOnce => Below?.FiresOnce ?? true;

    /// <inheritdoc/>
    public virtual void Fire(in SacrificeEffectContext c) => Below?.Fire(c);

    /// <inheritdoc/>
    public virtual RegistryEntry? GivenGood(SlotUse use, Registry registry) => Below?.GivenGood(use, registry);

    /// <summary>
    /// The problems of a named use's parameters; the base checks <c>arg1</c>, <c>arg2</c> (integers) and <c>threshold</c>
    /// (a number), or asks the effect below.
    /// </summary>
    public virtual IEnumerable<string> CheckParameters(SlotUse use, Registry registry) =>
        Below?.CheckParameters(use, registry) ?? CheckArguments(use);

    static IEnumerable<string> CheckArguments(SlotUse use)
    {
        foreach (var name in new[] { "arg1", "arg2" })
            if (use.Get(name) is { } v && !int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                yield return $"{name}=\"{v}\" is not an integer";
        if (use.Get("threshold") is { } t && !float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            yield return $"threshold=\"{t}\" is not a number";
    }
}

// ── The original's modifier types 0..14 (ApplyOwnEffect S 006630b0, ApplyHostileEffect S 006631e0) ────────────────────

/// <summary>
/// An effect that sets a sacrifice modifier (<see cref="ISacrificeModifier"/>, the original's types below 15 under their
/// names, a mod's own): its part in the target's table, the modifier's own rule for the owner's own table, its hostile rule
/// otherwise (<see cref="SacrificeModifiers.Apply"/>); it never fires.
/// </summary>
[ModApi]
public abstract class ModifierEffect(string modifier) : NamedSacrificeEffect
{
    /// <summary>
    /// The name of the modifier the effect sets (<see cref="SacrificeModifierNames"/>, a mod's own).
    /// </summary>
    public string Modifier { get; } = modifier;

    /// <inheritdoc/>
    public override bool FiresOnce => false;

    /// <summary>
    /// <c>ApplyEffectList</c> S 00663560 for one effect: the modifier's rules (<c>ApplyOwnEffect</c> S 006630b0 or
    /// <c>ApplyHostileEffect</c> S 006631e0 for the original's types).
    /// </summary>
    /// <exception cref="InvalidOperationException">no mod of the match registers the modifier</exception>
    public override void Modify(in SacrificeModifierContext c)
    {
        var kinds = c.Table.Kinds ?? throw new InvalidOperationException("the sacrifice modifiers are not resolved");
        c.Table.Apply(kinds.Named(Modifier) ?? throw new InvalidOperationException($"the effect sets the sacrifice modifier {Modifier}, which no mod of the match registers"), c);
    }
}

#pragma warning disable CS1591 // the names say it: each is the original's type of that name
[ModApi, SlotImplementation("sacrifice.noEffect")] public class NoEffectModifier() : ModifierEffect("sacrifice.noEffect");
[ModApi, SlotImplementation("sacrifice.carrierSpeed")] public class CarrierSpeedEffect() : ModifierEffect("sacrifice.carrierSpeed");
[ModApi, SlotImplementation("sacrifice.soldierArmor")] public class SoldierArmorEffect() : ModifierEffect("sacrifice.soldierArmor");
[ModApi, SlotImplementation("sacrifice.soldierDamage")] public class SoldierDamageEffect() : ModifierEffect("sacrifice.soldierDamage");
[ModApi, SlotImplementation("sacrifice.productionSpeed")] public class ProductionSpeedEffect() : ModifierEffect("sacrifice.productionSpeed");
[ModApi, SlotImplementation("sacrifice.archerAttackSpeed")] public class ArcherAttackSpeedEffect() : ModifierEffect("sacrifice.archerAttackSpeed");
[ModApi, SlotImplementation("sacrifice.archerHitChance")] public class ArcherHitChanceEffect() : ModifierEffect("sacrifice.archerHitChance");
[ModApi, SlotImplementation("sacrifice.minerNeedNoFood")] public class MinerNeedNoFoodEffect() : ModifierEffect("sacrifice.minerNeedNoFood");
[ModApi, SlotImplementation("sacrifice.soldierSpeed")] public class SoldierSpeedEffect() : ModifierEffect("sacrifice.soldierSpeed");
[ModApi, SlotImplementation("sacrifice.shipSpeed")] public class ShipSpeedEffect() : ModifierEffect("sacrifice.shipSpeed");
[ModApi, SlotImplementation("sacrifice.peaceTime")] public class PeaceTimeEffect() : ModifierEffect("sacrifice.peaceTime");
[ModApi, SlotImplementation("sacrifice.buildingArmor")] public class BuildingArmorEffect() : ModifierEffect("sacrifice.buildingArmor");
[ModApi, SlotImplementation("sacrifice.cornDoubleProduction")] public class CornDoubleProductionEffect() : ModifierEffect("sacrifice.cornDoubleProduction");
[ModApi, SlotImplementation("sacrifice.workerPause")] public class WorkerPauseEffect() : ModifierEffect("sacrifice.workerPause");
#pragma warning restore CS1591

/// <summary>
/// Type 14, <c>Effect_ExpandTerritory</c>: the flag <c>arg1</c> in the own table (the territory bonus of every building of
/// the owner), and the territory recomputed when the sacrifice starts and when it ends (<c>StartToggleEffects</c> S 00661cf0,
/// <c>StopToggleEffects</c> S 00661d60 → <c>Logic_RecalcTerritoryForPlayer</c> S 00538d10).
/// </summary>
[ModApi, SlotImplementation("sacrifice.expandTerritory")]
public class ExpandTerritoryEffect() : ModifierEffect("sacrifice.expandTerritory")
{
    /// <inheritdoc/>
    public override void Started(in SacrificeEffectContext c) => c.Sacrifices.RecalcTerritoryForPlayer(c.Owner, true);

    /// <inheritdoc/>
    public override void Ended(in SacrificeEffectContext c) => c.Sacrifices.RecalcTerritoryForPlayer(c.Owner, false);
}

// ── The original's one-shot types above 15 (Sacrifice::ApplyEffect S 00660500) ──────────────────────────────────────────

/// <summary>
/// 1000, <c>Effect_FunctionSpawnSoldier</c>: <c>ApplyEffect</c> S 00660500 has no case for it; it fires and does nothing.
/// </summary>
[ModApi, SlotImplementation("sacrifice.functionSpawnSoldier")]
public class SpawnSoldierEffect : NamedSacrificeEffect;

/// <summary>
/// 1001, <c>Sacrifice::ApplyGiveGoods</c> S 0065ffc0: <c>arg2</c> units of good <c>arg1</c> into the building's output stock
/// (<see cref="SacrificeSystem.GiveGoods"/>). A named use names the good by key: <c>good="plank"</c>.
/// </summary>
[ModApi, SlotImplementation("sacrifice.functionGoodExchange")]
public class GoodExchangeEffect : NamedSacrificeEffect
{
    /// <inheritdoc/>
    public override void Fire(in SacrificeEffectContext c)
    {
        RegistryEntry? good = c.Row is { } row ? row.Good?.Entry
            : c.Use?.Get("good") is { } key && c.World.Registry is { } r && r.TryGet(BaseKinds.Good, key, out var e) ? e : null;
        c.Sacrifices.GiveGoods(c.Sacrifice, good, c.Arg2);
    }

    /// <summary>
    /// The good the use names (<c>good="plank"</c>), or the one below's.
    /// </summary>
    public override RegistryEntry? GivenGood(SlotUse use, Registry registry) =>
        Below is not null ? base.GivenGood(use, registry)
        : use.Get("good") is { } key && registry.TryGet(BaseKinds.Good, key, out var good) ? good : null;

    /// <inheritdoc/>
    public override IEnumerable<string> CheckParameters(SlotUse use, Registry registry)
    {
        foreach (var p in base.CheckParameters(use, registry)) yield return p;
        if (use.Get("good") is not { } key) yield return "the parameter good is missing";
        else if (!registry.TryGet(BaseKinds.Good, key, out _)) yield return $"good=\"{key}\" is no good";
    }
}

/// <summary>
/// 1003, <c>Sacrifice::ApplyHealOwnUnits</c> S 00660270 (<see cref="SacrificeSystem.HealOwnUnits"/>).
/// </summary>
[ModApi, SlotImplementation("sacrifice.functionSoldierHeal")]
public class SoldierHealEffect : NamedSacrificeEffect
{
    /// <inheritdoc/>
    public override void Fire(in SacrificeEffectContext c) => c.Sacrifices.HealOwnUnits(c.Sacrifice);
}

/// <summary>
/// 1004, <c>Sacrifice::ApplyRevealTargetBuildings</c> S 00660190 (<see cref="SacrificeSystem.RevealTargetBuildings"/>).
/// </summary>
[ModApi, SlotImplementation("sacrifice.functionExploreEnemy")]
public class ExploreEnemyEffect : NamedSacrificeEffect
{
    /// <inheritdoc/>
    public override void Fire(in SacrificeEffectContext c) => c.Sacrifices.RevealTargetBuildings(c.Sacrifice);
}

/// <summary>
/// 1005, <c>Sacrifice::ApplyRevealHarbors</c> S 00660100: every harbour, a disc of <c>arg1</c> explored
/// (<see cref="SacrificeSystem.RevealHarbours"/>).
/// </summary>
[ModApi, SlotImplementation("sacrifice.functionExploreHarbors")]
public class ExploreHarborsEffect : NamedSacrificeEffect
{
    /// <inheritdoc/>
    public override void Fire(in SacrificeEffectContext c) => c.Sacrifices.RevealHarbours(c.Sacrifice, c.Arg1);
}

/// <summary>
/// 1006, <c>FunctionRunScript</c> S 005b2410: the map script's <c>sacrifice_execute(definition id)</c>.
/// </summary>
[ModApi, SlotImplementation("sacrifice.functionRunScript")]
public class RunScriptEffect : NamedSacrificeEffect
{
    /// <inheritdoc/>
    public override void Fire(in SacrificeEffectContext c) => c.Sacrifices.RunScript(c.Sacrifice);
}

/// <summary>
/// 1007, <c>Sacrifice::ApplyRevealMap</c> S 00660020: the whole map explored for the owner.
/// </summary>
[ModApi, SlotImplementation("sacrifice.functionExploreMap")]
public class ExploreMapEffect : NamedSacrificeEffect
{
    /// <inheritdoc/>
    public override void Fire(in SacrificeEffectContext c) => c.Sacrifices.RevealMap(c.Sacrifice);
}

/// <summary>
/// 1008, <c>Sacrifice::ApplySinkTargetShips</c> S 00660360: every finished ship of the target scheduled to sink, then the
/// callback; ships on the slipway are spared. <see cref="Sinks"/> is the step a mod overrides to spare more (a docked fleet):
/// derive from this class, wrap the effect before it (a constructor taking <see cref="ISacrificeEffect"/>) and register it
/// under the same name; <c>base.Sinks</c> asks the mods below.
/// </summary>
[ModApi, SlotImplementation("sacrifice.functionDestroyShips")]
public class DestroyShipsEffect : NamedSacrificeEffect
{
    /// <summary>
    /// The base game's effect.
    /// </summary>
    public DestroyShipsEffect() { }

    /// <summary>
    /// The effect over the one registered before it.
    /// </summary>
    protected DestroyShipsEffect(ISacrificeEffect below) : base(below) { }

    /// <inheritdoc/>
    public override void Fire(in SacrificeEffectContext c)
    {
        if (Below is { } below)
        {
            below.Fire(c);
            return;
        }
        if (c.Sacrifices.NavySide is not { } navy) return;
        var top = TopmostOf<DestroyShipsEffect>();
        foreach (var (id, cell) in navy.CompletedShipsOf(c.Target))
        {
            if (!top.Sinks(c, id)) continue;
            navy.ScheduleSinking(id);
            c.World.Emit(new SacrificeEffectApplied(SacrificeEffectKind.SinkShip, id) { Sacrifice = c.Sacrifice.Id, Definition = c.Sacrifice.Definition, Owner = c.Owner, Cell = cell });
        }
    }

    /// <summary>
    /// Whether a finished ship of the target sinks; the original sinks every one (true).
    /// </summary>
    protected virtual bool Sinks(in SacrificeEffectContext c, EntityId ship) => NextBelowOf<DestroyShipsEffect>()?.Sinks(c, ship) ?? true;
}

/// <summary>
/// A value of the original's table the original has no name for (15, 1002, a script's own number): above 15 it fires and
/// does nothing, as <c>ApplyEffect</c> S 00660500 ignores it; at 15 (neither modifier nor one-shot) and below 0 nothing.
/// <para>
/// [deviation: crash] S 006630b0: a negative type indexes the table's arrays out of bounds in the original; the remake does
/// nothing for it.
/// </para>
/// </summary>
sealed class UnknownSacrificeEffect(SacrificeEffectType type) : NamedSacrificeEffect
{
    public override bool FiresOnce => (int)type > SacrificeSystem.OneShotTypeAbove;
}

/// <summary>
/// The sacrifice operations as mods write them (the SDK guide's "Friendly forms"): each calls the sacrifice system's
/// operation and adds nothing.
/// </summary>
[ModApi]
public static class SacrificeExtensions
{
    /// <summary>
    /// <see cref="SacrificeSystem.AddSacrificeOffer"/> (<c>menu.addSacrifice</c> S 005dac60): the sacrifice offered to the
    /// player at its temples; <paramref name="notify"/> posts the original's "new sacrifice available".
    /// </summary>
    public static void OfferTo(this SacrificeDef sacrifice, World world, int player, bool notify = false) =>
        world.System<SacrificeSystem>().AddSacrificeOffer(player,
            (sacrifice.Entry ?? throw new ArgumentException("the sacrifice is no registry entry's definition", nameof(sacrifice))).Id, notify);

    /// <summary>
    /// The player's modifier table (<see cref="SacrificeSystem.Modifiers"/>), whose modifiers a mod's rules read
    /// (<see cref="SacrificeModifiers.Effective(SacrificeModifier)"/>, the modifier found once in
    /// <see cref="SacrificeSystem.ModifierKinds"/>).
    /// </summary>
    public static SacrificeModifiers SacrificeModifiers(this World world, int player) => world.System<SacrificeSystem>().Modifiers(player);
}
