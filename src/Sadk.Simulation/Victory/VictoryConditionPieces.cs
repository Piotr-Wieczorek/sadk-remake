using System.Globalization;
using System.Reflection;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Victory;

/// <summary>
/// The names of the victory conditions (<see cref="IVictoryCondition"/>): core.game registers the original's five modes
/// (<c>EWinCondition</c>, <see cref="WinConditions"/>), a mod adds its own and names it through the rule
/// <c>victory.condition</c> (<see cref="IVictoryConditionRule"/>).
/// </summary>
[ModApi]
public static class VictoryConditionNames
{
    /// <summary>
    /// The registry of the victory conditions.
    /// </summary>
    public const string Registry = "victoryCondition";

    /// <summary>
    /// Mode 0 and every number the original does not know: nobody wins (<see cref="EndlessVictory"/>).
    /// </summary>
    public const string Endless = "victory.endless";

    /// <summary>
    /// Mode 1: no enemy owns a headquarters (<see cref="DestroyAllEnemiesVictory"/>).
    /// </summary>
    public const string DestroyAllEnemies = "victory.destroyAllEnemies";

    /// <summary>
    /// Mode 2: the own side holds more than 74 % of the ownable land (<see cref="ConquerVictory"/>).
    /// </summary>
    public const string Conquer = "victory.conquer";

    /// <summary>
    /// Mode 3: the own side has minted more than 99 coins (<see cref="CoinVictory"/>).
    /// </summary>
    public const string Coin = "victory.coin";

    /// <summary>
    /// Mode 5: the main quests decide (<see cref="ScenarioVictory"/>).
    /// </summary>
    public const string Scenario = "victory.scenario";

    static readonly HashSet<string> Base = new(StringComparer.Ordinal) { Endless, DestroyAllEnemies, Conquer, Coin, Scenario };

    /// <summary>
    /// The conditions a mod set adds to the original's (every name of <see cref="Registry"/> but the five above), in name order,
    /// each with its lobby entry (<see cref="VictoryConditionAttribute.Title"/>, else the name): what the
    /// free game's lobby offers after the original's four.
    /// </summary>
    public static IReadOnlyList<(string Name, string Title)> Added(SimulationCatalog catalog) =>
        catalog.Named.Registry(Registry)?.Entries
            .Where(e => !Base.Contains(e.Name))
            .Select(e => (e.Name, VictoryConditionTitleAttribute.Of(e.Value.Type) ?? e.Name))
            .ToList() ?? new List<(string, string)>();
}

/// <summary>
/// The query of <c>victory.condition</c> (<see cref="IVictoryConditionRule"/>): the match's win condition number
/// (<c>MapInfo+0x1c8</c>, the setup's for a new game; a map script's <c>logic.victory_setupQuests</c> sets 5), and the
/// condition the set-up chose by its name (<see cref="MatchSetup.Victory"/>, the lobby's choice of a mod's condition), or
/// null.
/// </summary>
[ModApi]
public readonly record struct VictoryConditionQuery(int Mode, string? Chosen = null);

/// <summary>
/// Which victory condition a match runs (<see cref="IVictoryCondition"/>, by its name in
/// <see cref="VictoryConditionNames.Registry"/>), asked whenever the win condition number changes. The base game maps the
/// original's numbers (<see cref="OriginalVictoryCondition"/>); a mod names its own condition, usually behind a startup
/// setting, and leaves the numbers it does not take to the rule below:
/// <code><![CDATA[
/// [SlotImplementation(Setting = "holdTheHill")]
/// public sealed class HillMatches(IVictoryConditionRule below) : VictoryConditionLayer(below)
/// {
///     public override string Condition(in VictoryConditionQuery q) => q.Mode == WinConditions.Scenario ? base.Condition(q) : "hill.hold";
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot("victory.condition")]
public interface IVictoryConditionRule
{
    string Condition(in VictoryConditionQuery query);
}

/// <summary>
/// core.game's <c>victory.condition</c>, the original's dispatch over the mode (<c>VictoryCond_UpdateProgress</c> S 0053a770,
/// <c>IsVictoryReached</c> S 00535870, <c>VictoryCond_UpdateQuestText</c> S 0053a9d0, the mode-5 branch of
/// <c>VictoryCond_Update</c> S 00535d70): 1, 2, 3 and 5 their conditions, every other number the endless one.
/// </summary>
[SlotImplementation]
public sealed class OriginalVictoryCondition : IVictoryConditionRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static OriginalVictoryCondition Instance { get; } = new();

    public string Condition(in VictoryConditionQuery query)
    {
        // the set-up's chosen condition (a remake addition, null in every set-up of the original), unless a map script made the
        // match a scenario
        if (query.Chosen is { Length: > 0 } chosen && query.Mode != WinConditions.Scenario) return chosen;
        return query.Mode switch
        {
            WinConditions.DestroyAllEnemies => VictoryConditionNames.DestroyAllEnemies,
            WinConditions.Conquer => VictoryConditionNames.Conquer,
            WinConditions.Coin => VictoryConditionNames.Coin,
            WinConditions.Scenario => VictoryConditionNames.Scenario,
            _ => VictoryConditionNames.Endless,
        };
    }
}

/// <summary>
/// The match a victory condition decides for: the victory system (its state, <see cref="VictorySystem.DeclareWinner"/>) and the
/// win condition number the match stores.
/// </summary>
[ModApi]
public readonly record struct VictoryContext(VictorySystem Victory, int Mode)
{
    /// <summary>
    /// The match.
    /// </summary>
    public World World => Victory.World;

    /// <summary>
    /// The player table.
    /// </summary>
    public PlayerTable Players => World.System<PlayerTable>();

    /// <summary>
    /// The victory state: per slot the progress record, won, the state and its tick.
    /// </summary>
    public VictoryConditions Conditions => Victory.Conditions;

    /// <summary>
    /// The quest slots of the map script (slot 0 is the victory quest); null in a world without the map-script system.
    /// </summary>
    public QuestSlots? Quests => World.TryGetSystem<MapScriptSystem>(out var s) ? s.Quests : null;
}

/// <summary>
/// A way to win a match (players-victory.md §3.6): registered by name (<see cref="VictoryConditionAttribute"/>) and chosen by
/// the rule <c>victory.condition</c> (<see cref="IVictoryConditionRule"/>). The victory system keeps the mechanics around it in
/// the original's order (<c>VictoryCond_Update</c> S 00535d70): at tick 0 <see cref="Begin"/>, the eliminations
/// (<see cref="IsEliminated"/>, the defeat event and letters), every playing slot's <see cref="UpdateProgress"/>, the first playing slot that has not won and
/// <see cref="IsReached"/> declared the winner, the progress events (<see cref="ShowsProgress"/>, <see cref="Progress"/>), then
/// <see cref="UpdateLocalQuest"/>. Derive from <see cref="VictoryCondition"/> or one of core.game's conditions.
/// <para>
/// One object serves every match of the mod set: a condition keeps no state of a match. What it remembers of a player (how
/// long it held a place) is a component of that player (<c>c.World.Components.Ensure&lt;T&gt;(ComponentHolder.Player(player),
/// name)</c>, docs/remake/mods.md §14.2), saved, loaded and hashed by the world's store; what it remembers of the match is a
/// component of the world (<see cref="ComponentHolder.World"/>).
/// </para>
/// </summary>
[ModApi]
[Slot(VictoryConditionNames.Registry, Pieces = true)]
public interface IVictoryCondition
{
    /// <summary>
    /// The first tick (tick 0): the condition's quest (in every mode but 5 the win condition as quest 0,
    /// <c>VictoryCond_ActivateQuest</c> S 0053a8b0).
    /// </summary>
    void Begin(in VictoryContext c);

    /// <summary>
    /// Whether a slot still playing, active or not, is out of the match from this tick on
    /// (<c>VictoryConditions::CheckPlayerEliminated</c> S 00535b90: it owns no headquarters).
    /// </summary>
    bool IsEliminated(in VictoryContext c, int player);

    /// <summary>
    /// A slot still playing and active refreshes its progress (<c>VictoryCond_UpdateProgress</c> S 0053a770), every tick.
    /// </summary>
    void UpdateProgress(in VictoryContext c, int player);

    /// <summary>
    /// Whether an active slot has reached the condition (<c>VictoryConditions::IsVictoryReached</c> S 00535870).
    /// </summary>
    bool IsReached(in VictoryContext c, int player);

    /// <summary>
    /// A slot's own progress and goal (<c>VictoryCond_UpdateQuestText</c> S 0053a9d0); (0, 0) without one.
    /// </summary>
    (int Current, int Goal) Progress(in VictoryContext c, int player);

    /// <summary>
    /// Whether the condition has a progress: the quest text <c>current/goal</c> and the <see cref="VictoryProgress"/> events
    /// (modes 1..3 in the original).
    /// </summary>
    bool ShowsProgress(in VictoryContext c);

    /// <summary>
    /// The local player's outcome, the tail of S 00535d70: the victory quest's text and flags (or, in mode 5, the main quests'
    /// test).
    /// </summary>
    void UpdateLocalQuest(in VictoryContext c, int local);
}

/// <summary>
/// Registers a victory condition (<see cref="IVictoryCondition"/>) under its name; a later mod's class under the same name
/// wraps the earlier one when its constructor takes <see cref="IVictoryCondition"/> (<see cref="StackedPiece{TSelf, TContract}"/>),
/// else replaces it.
/// <para>
/// A condition the base game does not have shows in the free game's lobby after the original's four, under
/// <see cref="Title"/>; choosing it names it in the set-up (<see cref="MatchSetup.Victory"/>).
/// </para>
/// </summary>
[ModApi]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class VictoryConditionAttribute(string name) : NamedAttribute(name)
{
    /// <summary>
    /// The lobby's entry for the condition, a text key (<c>!HOLD_THE_HILL</c>) or a text; the name when not given.
    /// </summary>
    public string? Title { get; init; }
}

/// <summary>
/// The lobby's entry for a victory condition (<see cref="IVictoryCondition"/>) the base game does not have: a text key
/// (<c>!HOLD_THE_HILL</c>) or a text. It shows in the free game's lobby after the original's four; a condition without the
/// attribute shows under its name. Choosing it names it in the set-up (<see cref="MatchSetup.Victory"/>).
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class VictoryConditionTitleAttribute(string title) : Attribute
{
    public string Title { get; } = title;

    /// <summary>
    /// The title a condition's class gives (this attribute, or the deprecated <c>[VictoryCondition(…, Title = …)]</c>), or null.
    /// </summary>
#pragma warning disable SADK0005 // the deprecated name is read
    public static string? Of(Type condition) =>
        condition.GetCustomAttribute<VictoryConditionTitleAttribute>(false)?.Title ?? condition.GetCustomAttribute<VictoryConditionAttribute>(false)?.Title;
#pragma warning restore SADK0005
}

/// <summary>
/// What a victory condition's local outcome (<see cref="IVictoryCondition.UpdateLocalQuest"/>) writes. The original runs it
/// for the player of its own machine (<c>PlayerTable::FindLocalPlayer</c> S 005bdda0 at the head of <c>VictoryCond_Update</c>
/// S 00535d70), so in a network match each peer writes its own player's outcome there: two peers of one match hold different
/// values, in the original as well. Its net checksum (<c>ComputeChecksum</c> S 00784080) covers none of them (neither the
/// quest table nor the victory conditions are among its parts), and the remake's state hash leaves them out
/// (<see cref="VictorySystem.LocalOutcome"/>), so the peers' hashes stay equal; the saves keep them, as the original's do.
/// </summary>
[ModApi]
[Flags]
public enum LocalOutcomeWrites
{
    None = 0,
    /// <summary>
    /// Quest slot 0's text, its text tick, its finished, failed and visible flags (every mode but 5: S 0053a9d0, S 0053a730,
    /// S 0053a750).
    /// </summary>
    VictoryQuest = 1,
    /// <summary>
    /// Every quest slot's visible flag (mode 5: <c>Slots40_ClearFlagUnlessState2</c> S 00535fd0 after the local player's
    /// victory, which only a peer whose player still plays declares).
    /// </summary>
    QuestVisibility = 2,
    /// <summary>
    /// The victory conditions' won, state and state tick of every slot (mode 5: <c>DeclareWinner</c> S 00535990 for the local
    /// player writes its allies' won and its enemies' state, a failed main quest the local player's state 3). The victory
    /// code reads them again every tick, so a peer's later victory steps follow its own values.
    /// </summary>
    Conditions = 4,
}

/// <summary>
/// The base of the victory conditions, the steps every mode of the original shares: at tick 0 the win condition as quest 0
/// (S 0053a8b0), out without a headquarters (S 00535b90), no progress, never reached, the victory quest's text and flags for the local player (S 0053a9d0, S 0053a730,
/// S 0053a750). A condition over the one registered before it under its name (its constructor takes
/// <see cref="IVictoryCondition"/>) leaves the steps it does not override, and <c>base</c>, to that one.
/// </summary>
[ModApi]
public abstract class VictoryCondition : StackedPiece<VictoryCondition, IVictoryCondition>, IVictoryCondition
{
    /// <summary>
    /// A condition at the bottom of its name.
    /// </summary>
    protected VictoryCondition() { }

    /// <summary>
    /// A condition over the one registered before it under its name.
    /// </summary>
    protected VictoryCondition(IVictoryCondition below) : base(below) { }

    /// <summary>
    /// <c>VictoryCond_ActivateQuest</c> S 0053a8b0 at tick 0 (S 00535d70): quest 0 is <c>!VictoryCond_&lt;mode&gt;</c>, a visible
    /// main quest without a marker.
    /// </summary>
    public virtual void Begin(in VictoryContext c)
    {
        if (Below is { } below)
        {
            below.Begin(c);
            return;
        }
        c.Quests?.SetQuest(0, "!VictoryCond_" + c.Mode.ToString(CultureInfo.InvariantCulture), 0, MapPos.None, true, c.World.Tick, c.World);
    }

    /// <summary>
    /// S 00535b90: the slot owns no headquarters (<see cref="VictorySystem.FindHeadquarters"/>: a castle, a site or a
    /// building whose destroy countdown runs included).
    /// </summary>
    public virtual bool IsEliminated(in VictoryContext c, int player) => Below?.IsEliminated(c, player) ?? c.Victory.FindHeadquarters(player) is null;

    /// <summary>
    /// S 0053a770 in a mode without a progress record: nothing.
    /// </summary>
    public virtual void UpdateProgress(in VictoryContext c, int player) => Below?.UpdateProgress(c, player);

    /// <summary>
    /// S 00535870 in a mode without a test: never.
    /// </summary>
    public virtual bool IsReached(in VictoryContext c, int player) => Below?.IsReached(c, player) ?? false;

    /// <summary>
    /// S 0053a9d0 in a mode without a progress: (0, 0).
    /// </summary>
    public virtual (int Current, int Goal) Progress(in VictoryContext c, int player) => Below?.Progress(c, player) ?? (0, 0);

    /// <summary>
    /// No progress text and no progress events.
    /// </summary>
    public virtual bool ShowsProgress(in VictoryContext c) => Below?.ShowsProgress(c) ?? false;

    /// <summary>
    /// What <see cref="UpdateLocalQuest"/> writes for the local player only (<see cref="LocalOutcomeWrites"/>): quest 0, or what
    /// the condition below writes. A condition that overrides <see cref="UpdateLocalQuest"/> with writes of its own says so
    /// here, so the state hash leaves them out.
    /// </summary>
    public virtual LocalOutcomeWrites LocalOutcome => Below is null ? LocalOutcomeWrites.VictoryQuest
        : (Below as VictoryCondition)?.LocalOutcome ?? LocalOutcomeWrites.None;

    /// <summary>
    /// The tail of S 00535d70 for the local player outside mode 5: quest 0's text is the local player's progress
    /// (<c>VictoryCond_UpdateQuestText</c> S 0053a9d0: <c>"&lt;current&gt;/&lt;goal&gt;"</c> with a progress, empty otherwise);
    /// reached → finished and hidden (S 0053a730, only while not finished); else a state other than 0 → failed and hidden
    /// (S 0053a750, only while not failed). Slot 0 is written without a test of its kind.
    /// </summary>
    public virtual void UpdateLocalQuest(in VictoryContext c, int local)
    {
        if (Below is { } below)
        {
            below.UpdateLocalQuest(c, local);
            return;
        }
        if (c.Quests is not { } quests) return;
        var victory = c.Victory;
        var (current, goal) = victory.ProgressOf(local);
        string text = victory.Condition.ShowsProgress(c)
            ? current.ToString(CultureInfo.InvariantCulture) + "/" + goal.ToString(CultureInfo.InvariantCulture)
            : "";
        quests.SetText(0, text, c.World.Tick, c.World);
        if (victory.IsVictoryReached(local))
        {
            if (!quests[0].Finished) quests.Set(0, c.World, finished: true, visible: false);
        }
        else if (c.Conditions.State[local] != VictoryConditions.Playing && !quests[0].Failed)
            quests.Set(0, c.World, failed: true, visible: false);
    }
}

/// <summary>
/// Mode 0 (and every number the original does not know), <see cref="VictoryConditionNames.Endless"/>: nobody wins; the
/// eliminations are still tracked.
/// </summary>
[ModApi]
[SlotImplementation(VictoryConditionNames.Endless)]
public class EndlessVictory : VictoryCondition
{
    /// <summary>
    /// The original's endless mode.
    /// </summary>
    public EndlessVictory() { }

    /// <summary>
    /// A condition over the one registered before it under the name.
    /// </summary>
    protected EndlessVictory(IVictoryCondition below) : base(below) { }
}

/// <summary>
/// Mode 1, <see cref="VictoryConditionNames.DestroyAllEnemies"/>: no enemy owns a headquarters.
/// </summary>
[ModApi]
[SlotImplementation(VictoryConditionNames.DestroyAllEnemies)]
public class DestroyAllEnemiesVictory : VictoryCondition
{
    /// <summary>
    /// The original's mode 1.
    /// </summary>
    public DestroyAllEnemiesVictory() { }

    /// <summary>
    /// A condition over the one registered before it under the name.
    /// </summary>
    protected DestroyAllEnemiesVictory(IVictoryCondition below) : base(below) { }

    /// <summary>
    /// S 0053a770 mode 1: the active enemies counted, less the headquarters buildings of the depot list whose owner is an
    /// enemy.
    /// </summary>
    public override void UpdateProgress(in VictoryContext c, int player)
    {
        if (Below is { } below)
        {
            below.UpdateProgress(c, player);
            return;
        }
        var table = c.Players;
        var p = table[player];
        var e = c.Conditions.Entries[player];
        int enemies = 0;
        for (int j = 0; j < PlayerTable.SlotCount; j++)
            if (table[j].Active && table[j].IsEnemyOf(p)) enemies++;
        int castles = 0;
        if (c.World.TryGetSystem<VillageSystem>(out var village))
            foreach (var b in village.DepotBuildings)
                if (VillageSystem.IsHeadquartersType(b.Definition) && PlayerTable.IsSlot(b.Owner) && table[b.Owner].IsEnemyOf(p)) castles++;
        e.EnemyCount = enemies;
        e.EnemiesWithoutHq = enemies - castles;
    }

    /// <summary>
    /// S 00535870 mode 1: no enemy castle (<c>enemyCount == enemiesWithoutHq</c>, at once when there is no enemy).
    /// </summary>
    public override bool IsReached(in VictoryContext c, int player) =>
        Below?.IsReached(c, player) ?? c.Conditions.Entries[player].EnemyCount == c.Conditions.Entries[player].EnemiesWithoutHq;

    /// <summary>
    /// S 0053a9d0 mode 1: <c>enemiesWithoutHq / enemyCount</c>.
    /// </summary>
    public override (int Current, int Goal) Progress(in VictoryContext c, int player) =>
        Below?.Progress(c, player) ?? (c.Conditions.Entries[player].EnemiesWithoutHq, c.Conditions.Entries[player].EnemyCount);

    /// <summary>
    /// The quest shows the progress.
    /// </summary>
    public override bool ShowsProgress(in VictoryContext c) => Below?.ShowsProgress(c) ?? true;
}

/// <summary>
/// The modes 2 and 3: the own side's values (itself and its allies, every active slot that is not an enemy, eliminated ones
/// with their last value) summed above a threshold (S 00535870).
/// </summary>
[ModApi]
public abstract class SideSumVictory : VictoryCondition
{
    /// <summary>
    /// A condition at the bottom of its name.
    /// </summary>
    protected SideSumVictory() { }

    /// <summary>
    /// A condition over the one registered before it under its name.
    /// </summary>
    protected SideSumVictory(IVictoryCondition below) : base(below) { }

    /// <summary>
    /// The slot's value of the record.
    /// </summary>
    protected abstract int ValueOf(VictoryEntry entry);

    /// <summary>
    /// The side wins with a sum above this.
    /// </summary>
    protected abstract int Threshold { get; }

    /// <summary>
    /// S 00535870 modes 2 and 3: the side's sum above <see cref="Threshold"/>.
    /// </summary>
    public override bool IsReached(in VictoryContext c, int player)
    {
        if (Below is { } below) return below.IsReached(c, player);
        var table = c.Players;
        var p = table[player];
        int sum = 0;
        for (int j = 0; j < PlayerTable.SlotCount; j++)
            if (table[j].Active && !table[j].IsEnemyOf(p))
                sum += ValueOf(c.Conditions.Entries[j]);
        return sum > Threshold;
    }

    /// <summary>
    /// S 0053a9d0 modes 2 and 3: the own value of the threshold plus one (the quest shows 75 and 100).
    /// </summary>
    public override (int Current, int Goal) Progress(in VictoryContext c, int player) =>
        Below?.Progress(c, player) ?? (ValueOf(c.Conditions.Entries[player]), Threshold + 1);

    /// <summary>
    /// The quest shows the progress.
    /// </summary>
    public override bool ShowsProgress(in VictoryContext c) => Below?.ShowsProgress(c) ?? true;
}

/// <summary>
/// Mode 2, <see cref="VictoryConditionNames.Conquer"/>: the side's territory percent above
/// <see cref="VictorySystem.TerritoryThreshold"/>.
/// </summary>
[ModApi]
[SlotImplementation(VictoryConditionNames.Conquer)]
public class ConquerVictory : SideSumVictory
{
    /// <summary>
    /// The original's mode 2.
    /// </summary>
    public ConquerVictory() { }

    /// <summary>
    /// A condition over the one registered before it under the name.
    /// </summary>
    protected ConquerVictory(IVictoryCondition below) : base(below) { }

    /// <summary>
    /// S 0053a770 mode 2: the latest sample of statistics series 0 (0 while empty).
    /// </summary>
    public override void UpdateProgress(in VictoryContext c, int player)
    {
        if (Below is { } below)
        {
            below.UpdateProgress(c, player);
            return;
        }
        c.Conditions.Entries[player].Mode2Value = c.World.TryGetSystem<StatisticsSystem>(out var s) ? s[player].LatestValue(0) : 0;
    }

    protected override int ValueOf(VictoryEntry entry) => entry.Mode2Value;

    protected override int Threshold => VictorySystem.TerritoryThreshold;
}

/// <summary>
/// Mode 3, <see cref="VictoryConditionNames.Coin"/>: the side's coins above <see cref="VictorySystem.CoinThreshold"/>.
/// </summary>
[ModApi]
[SlotImplementation(VictoryConditionNames.Coin)]
public class CoinVictory : SideSumVictory
{
    /// <summary>
    /// The original's mode 3.
    /// </summary>
    public CoinVictory() { }

    /// <summary>
    /// A condition over the one registered before it under the name.
    /// </summary>
    protected CoinVictory(IVictoryCondition below) : base(below) { }

    /// <summary>
    /// S 0053a770 mode 3: the coin counter.
    /// </summary>
    public override void UpdateProgress(in VictoryContext c, int player)
    {
        if (Below is { } below)
        {
            below.UpdateProgress(c, player);
            return;
        }
        c.Conditions.Entries[player].Mode3Value = c.World.TryGetSystem<StatisticsSystem>(out var s) ? s[player].CoinCount : 0;
    }

    protected override int ValueOf(VictoryEntry entry) => entry.Mode3Value;

    protected override int Threshold => VictorySystem.CoinThreshold;
}

/// <summary>
/// Mode 5, <see cref="VictoryConditionNames.Scenario"/>: the main quests decide, for the local player.
/// </summary>
[ModApi]
[SlotImplementation(VictoryConditionNames.Scenario)]
public class ScenarioVictory : VictoryCondition
{
    /// <summary>
    /// The original's mode 5.
    /// </summary>
    public ScenarioVictory() { }

    /// <summary>
    /// A condition over the one registered before it under the name.
    /// </summary>
    protected ScenarioVictory(IVictoryCondition below) : base(below) { }

    /// <summary>
    /// S 00535d70: mode 5 sets no victory quest (the map script's quests are the conditions).
    /// </summary>
    public override void Begin(in VictoryContext c) => Below?.Begin(c);

    /// <summary>
    /// Mode 5's local outcome writes the victory conditions and the quests' visibility (<see cref="LocalOutcomeWrites"/>).
    /// </summary>
    public override LocalOutcomeWrites LocalOutcome => Below is null ? LocalOutcomeWrites.Conditions | LocalOutcomeWrites.QuestVisibility
        : base.LocalOutcome;

    /// <summary>
    /// The mode-5 tail of S 00535d70, while the local player has not won and still plays: all main quests finished
    /// (<c>GameQuery::AreAllMainQuestsFinished</c> S 0052da20) → the local player is declared the winner and every quest is
    /// hidden (S 00535fd0); else a main quest failed (<c>IsAnyMainQuestFailed</c> S 0052da60) → its state becomes 3.
    /// </summary>
    public override void UpdateLocalQuest(in VictoryContext c, int local)
    {
        if (Below is { } below)
        {
            below.UpdateLocalQuest(c, local);
            return;
        }
        if (c.Quests is not { } quests) return;
        if (c.Conditions.Won[local] || c.Conditions.State[local] != VictoryConditions.Playing) return;
        if (quests.AreAllMainQuestsFinished())
        {
            c.Victory.DeclareWinner(local);
            quests.HideAll(c.World);
        }
        else if (quests.IsAnyMainQuestFailed())
            c.Conditions.State[local] = VictoryConditions.QuestFailed;
    }
}
