using System.Globalization;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Victory;

/// <summary>
/// <c>EWinCondition</c>, the values of <c>MapInfo+0x1c8</c> <c>winCondition</c> (players-victory.md §2.4; the names are the UI
/// keys' <c>!LOBBY_MATCHMAKING_WINCONDITION_*</c>, 5 the one <c>logic.victory_setupQuests</c> S 005af7e0 sets): kept as the
/// original's numbers because the map info and saves store them.
/// </summary>
[ModApi]
public static class WinConditions
{
    /// <summary>
    /// Nobody can win; eliminations are still tracked.
    /// </summary>
    public const int Endless = 0;

    /// <summary>
    /// No enemy owns a headquarters.
    /// </summary>
    public const int DestroyAllEnemies = 1;

    /// <summary>
    /// The own side holds at least 75 % of the ownable land.
    /// </summary>
    public const int Conquer = 2;

    /// <summary>
    /// The own side has minted at least 100 coins.
    /// </summary>
    public const int Coin = 3;

    /// <summary>
    /// The main quests decide the match.
    /// </summary>
    public const int Scenario = 5;
}

/// <summary>
/// Step 20: eliminations, progress, the winner (<c>VictoryCond_Update</c> S 00535d70, read 2026-10-16; players-victory.md
/// §3.6, §3.7). The win condition is the map info's (<c>MapInfo+0x1c8</c>, the setup's for a new game). What the original
/// derives from its local player (the quest-0 text and flags, the victory and defeat screens, the profile's map completion,
/// the referee's <c>FinishGame</c>) is left to the presentation and the services, fed by <see cref="VictoryProgress"/>,
/// <see cref="PlayerDefeated"/>, <see cref="MatchDecided"/> and the view (sim-boundary.md §10: no state depends on the local
/// player).
/// <para>
/// [original-bug] S 00535d70 (players-victory.md §9), kept: unused slots are eliminated on the first tick (and raise
/// <see cref="PlayerDefeated"/>), and an ally eliminated before the declaration shares the win. Both are fix candidates;
/// whether the remake changes either is an open decision.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[SimSystem("core.game.victory", After = "core.game.chests")]
public sealed partial class VictorySystem : SimSystem, IVictoryView
{
    /// <summary>
    /// The territory test of mode 2: a side wins with a percent sum <c>&gt; 74</c> (S 00535870); the quest shows 75.
    /// </summary>
    public static int TerritoryThreshold => 74;

    /// <summary>
    /// The coin test of mode 3: a side wins with a coin sum <c>&gt; 99</c> (S 00535870); the quest shows 100.
    /// </summary>
    public static int CoinThreshold => 99;

    readonly (int Current, int Goal)[] shownProgress = new (int, int)[PlayerTable.SlotCount];

    /// <summary>
    /// The state (<see cref="VictoryConditions"/>).
    /// </summary>
    public VictoryConditions Conditions { get; } = new();

    /// <summary>
    /// <c>MapInfo+0x1c8</c> <c>winCondition</c>: one of <see cref="WinConditions"/>.
    /// </summary>
    public int WinCondition => World.TryGetSystem<MapSystem>(out var map) ? map.Info.WinCondition : World.Setup.WinCondition;

    /// <summary>
    /// The victory condition the match runs: the one the rule <c>victory.condition</c> (<see cref="IVictoryConditionRule"/>)
    /// names for <see cref="WinCondition"/> and the set-up's chosen condition (<see cref="MatchSetup.Victory"/>), the uppermost
    /// piece registered under that name; core.game's endless condition when
    /// no mod of the set registers the name. Asked again when the win condition number changes (a map script's
    /// <c>logic.victory_setupQuests</c> sets 5).
    /// </summary>
    [ModApi]
    public IVictoryCondition Condition
    {
        get
        {
            int mode = WinCondition;
            if (condition is null || conditionMode != mode)
            {
                conditionName = ConditionRule.Condition(new VictoryConditionQuery(mode, World.Setup.Victory));
                condition = World.Named.TryGet<IVictoryCondition>(VictoryConditionNames.Registry, conditionName, out var named) ? named
                    : BaseConditions.GetValueOrDefault(conditionName) ?? BaseConditions[VictoryConditionNames.Endless];
                conditionMode = mode;
            }
            return condition;
        }
    }

    /// <summary>
    /// The name of <see cref="Condition"/>, as the rule gave it.
    /// </summary>
    [ModApi]
    public string ConditionName
    {
        get
        {
            _ = Condition;
            return conditionName;
        }
    }

    string conditionName = "";
    IVictoryCondition? condition;
    int conditionMode;
    IVictoryConditionRule? conditionRule;

    IVictoryConditionRule ConditionRule => conditionRule ??=
        World.Rules.TryGet<IVictoryConditionRule>(out var r) ? r : OriginalVictoryCondition.Instance;

    // the base game's conditions, for a world whose mod set registers none (tests)
    static readonly Dictionary<string, IVictoryCondition> BaseConditions = new(StringComparer.Ordinal)
    {
        [VictoryConditionNames.Endless] = new EndlessVictory(),
        [VictoryConditionNames.DestroyAllEnemies] = new DestroyAllEnemiesVictory(),
        [VictoryConditionNames.Conquer] = new ConquerVictory(),
        [VictoryConditionNames.Coin] = new CoinVictory(),
        [VictoryConditionNames.Scenario] = new ScenarioVictory(),
    };

    /// <summary>
    /// The context the victory condition decides in.
    /// </summary>
    [ModApi]
    public VictoryContext Context => new(this, WinCondition);

    /// <summary>
    /// What the match's local outcome writes for this machine's player alone (<see cref="LocalOutcomeWrites"/>): the condition's
    /// <see cref="VictoryCondition.LocalOutcome"/>, nothing without a map script system (the outcome then does not run) or for a
    /// condition that does not derive from <see cref="VictoryCondition"/>. The state hash leaves it out.
    /// </summary>
    public LocalOutcomeWrites LocalOutcome =>
        World.TryGetSystem<MapScriptSystem>(out _) && Condition is VictoryCondition v ? v.LocalOutcome : LocalOutcomeWrites.None;

    /// <summary>
    /// <c>VictoryCond_Update</c> S 00535d70 (read 2026-10-16), once per logic tick, last of the systems, with the steps of the
    /// match's <see cref="Condition"/>:
    /// <list type="number">
    /// <item><description>at tick 0 <see cref="IVictoryCondition.Begin"/> (in every mode but 5 the win condition becomes quest 0,
    /// <c>VictoryCond_ActivateQuest</c> S 0053a8b0);</description></item>
    /// <item><description>every slot still playing is checked for elimination (<see cref="CheckPlayerEliminated"/>), slots 0..7;</description></item>
    /// <item><description>every slot still playing refreshes its progress (<see cref="UpdateProgress"/>);</description></item>
    /// <item><description>the lowest slot that plays, has not won and has reached the condition (<see cref="IsVictoryReached"/>)
    /// is declared the winner (<see cref="DeclareWinner"/>): at most one declaration per tick;</description></item>
    /// <item><description>the local player's outcome (<see cref="IVictoryCondition.UpdateLocalQuest"/>): in mode 5 the quest
    /// test, in the others quest 0's text and flags; the local player is the machine's own (<see cref="MapScriptSystem.LocalPlayer"/>,
    /// <c>FindLocalPlayer</c> S 005bdda0), so what it writes differs per machine and stays out of the state hash
    /// (<see cref="LocalOutcome"/>).</description></item>
    /// </list>
    /// </summary>
    public override void Update()
    {
        var c = Context;
        var cond = Condition;
        int tick = World.Tick;
        bool script = World.TryGetSystem<MapScriptSystem>(out var mapScript);
        if (tick == 0) cond.Begin(c);
        var state = Conditions.State;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (state[i] == VictoryConditions.Playing) CheckPlayerEliminated(i);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (state[i] == VictoryConditions.Playing) UpdateProgress(i);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (state[i] == VictoryConditions.Playing && !Conditions.Won[i] && IsVictoryReached(i))
            {
                DeclareWinner(i);
                break;
            }
        EmitProgress();
        if (script) cond.UpdateLocalQuest(c, mapScript!.LocalPlayer);
    }

    /// <summary>
    /// <c>NVillage::System::FindPlayerBuildingWithDefFlags</c> S 005579a0: the first building of the village's depot list
    /// (+0x20) owned by the player whose type is a headquarters type (depot, casern and territory building: the castle),
    /// whatever its state (a site or a building whose destroy countdown runs counts until it is removed); null for none.
    /// </summary>
    public Building? FindHeadquarters(int player)
    {
        if (!World.TryGetSystem<VillageSystem>(out var village)) return null;
        var depots = village.DepotBuildings;
        for (int i = 0; i < depots.Count; i++)
            if (depots[i] is var b && b.Owner == player && VillageSystem.IsHeadquartersType(b.Definition)) return b;
        return null;
    }

    /// <summary>
    /// <c>VictoryConditions::CheckPlayerEliminated</c> S 00535b90: a slot the condition finds out
    /// (<see cref="IVictoryCondition.IsEliminated"/>: in every mode of the original a slot without a headquarters,
    /// <see cref="FindHeadquarters"/>) is eliminated (state 1, its tick), active or not, so the unused slots go on the first tick.
    /// <para>
    /// The original then writes the <c>!DEFEAT</c> letter to its local player when the local player is not eliminated, the slot is active, the network mode is not 0
    /// (<c>NComm_Manager_IsRole0</c> S 004083d0 false: NComm manager <c>+0x3c8</c>, <see cref="MatchSetup.Network"/>) and the
    /// slot's kind is 3 (a human on another machine). Here the letter goes, in a network match, to every active human slot
    /// that is not this one and not eliminated (each as the local player of its machine). [known] The letter's text is
    /// <c>Localization::GetTextCStr("!DEFEAT") + ": " + name + " (" + index + ")"</c> (a stringstream, the index as a decimal
    /// <c>long</c>), added by <c>PlayerMessages_SendLetterToPlayer</c> S 005c05b0 → <c>AddWithText2</c> S 005c2440 as type 8 with
    /// the second text "" and no cell; the saved message holds that composed string (<c>Messages::Store</c> S 005c1900). Here it
    /// is a <see cref="MessagePosted"/> with <see cref="MessagePosted.TextFormat"/> <c>"{0}: {1} ({2})"</c>, which the
    /// presentation composes in its language and keeps as the message's text. Offline it never goes, whatever kind the map stores for a slot (the
    /// campaign maps C01 and C04 store a kind-3 slot).
    /// </para>
    /// <para>
    /// The tick asks it for every slot still playing; a mod's system that took a slot's last castle by its own means may ask it
    /// at once. A slot outside 0..7 or one that no longer plays is left as it is.
    /// </para>
    /// </summary>
    public void CheckPlayerEliminated(int player)
    {
        if (!PlayerTable.IsSlot(player) || Conditions.State[player] != VictoryConditions.Playing) return;
        if (!Condition.IsEliminated(Context, player)) return;
        int tick = World.Tick;
        Conditions.State[player] = VictoryConditions.Eliminated;
        Conditions.StateTime[player] = tick;
        var table = World.System<PlayerTable>();
        var p = table[player];
        World.Emit(new PlayerDefeated(player, tick, p.Active));
        if (!p.Active || !World.Setup.Network || !IsHuman(p)) return;
        foreach (var r in table.ActivePlayers)
            if (r.Index != player && IsHuman(r) && Conditions.State[r.Index] != VictoryConditions.Eliminated)
                World.Emit(new MessagePosted(r.Index, "!DEFEAT", 8, MapPos.None)
                    { Args = new[] { p.Name, player.ToString(CultureInfo.InvariantCulture) }, TextFormat = DefeatLetterFormat });
    }

    /// <summary>
    /// The composition of the <c>!DEFEAT</c> letter (S 00535b90): the key's text, ": ", the name, " (", the index, ")".
    /// </summary>
    public const string DefeatLetterFormat = "{0}: {1} ({2})";

    static bool IsHuman(Player p) => p.Kind is SlotKind.LocalHuman or SlotKind.RemoteHuman;

    /// <summary>
    /// <c>VictoryCond_UpdateProgress</c> S 0053a770, only for an active player: the condition's
    /// <see cref="IVictoryCondition.UpdateProgress"/> (mode 1 counts the enemies and their castles, mode 2 takes the latest
    /// territory sample, mode 3 the coin counter).
    /// [decision: closed — a step of the victory tick; the progress is the condition's UpdateProgress, which a mod's condition overrides]
    /// </summary>
    void UpdateProgress(int i)
    {
        if (!World.System<PlayerTable>()[i].Active) return;
        Condition.UpdateProgress(Context, i);
    }

    /// <summary>
    /// <c>VictoryConditions::IsVictoryReached(i)</c> S 00535870: false for a slot outside 0..7 or an inactive one, else the
    /// condition's <see cref="IVictoryCondition.IsReached"/> (mode 1: no enemy castle; mode 2: the side's territory above 74;
    /// mode 3: its coins above 99; any other mode never).
    /// </summary>
    public bool IsVictoryReached(int i)
    {
        if (!PlayerTable.IsSlot(i)) return false;
        if (!World.System<PlayerTable>()[i].Active) return false;
        return Condition.IsReached(Context, i);
    }

    /// <summary>
    /// <c>VictoryConditions::DeclareWinner(w)</c> S 00535990: for every active slot in order, an enemy of <c>w</c> still playing
    /// has lost (state 2) and every other slot (w, its allies, eliminated ones too) has won; each of those writes the tick into
    /// <b><c>stateTime[w]</c></b>, never into its own entry (players-victory.md §3.7, the live cases of 2026-10-12). Then
    /// <see cref="MatchDecided"/>: the referee message and the profile's map completion are the services'. A victory
    /// condition that decides by itself (mode 5) declares through it.
    /// </summary>
    [ModApi]
    public void DeclareWinner(int w)
    {
        var table = World.System<PlayerTable>();
        var winner = table[w];
        int tick = World.Tick;
        var losers = new List<int>();
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            var p = table[i];
            if (!p.Active) continue;
            if (p.IsEnemyOf(winner))
            {
                if (Conditions.State[i] != VictoryConditions.Playing) continue;
                Conditions.State[i] = VictoryConditions.Lost;
                Conditions.StateTime[w] = tick;
                losers.Add(i);
            }
            else
            {
                Conditions.Won[i] = true;
                Conditions.StateTime[w] = tick;
            }
        }
        var winners = Enumerable.Range(0, PlayerTable.SlotCount).Where(i => Conditions.Won[i]).ToArray();
        World.Emit(new MatchDecided(winners, w, losers, tick));
    }

    /// <summary>
    /// A player's own progress in the quest's form (<c>VictoryCond_UpdateQuestText</c> S 0053a9d0), the condition's
    /// <see cref="IVictoryCondition.Progress"/>: mode 1 <c>enemiesWithoutHq / enemyCount</c>, mode 2 <c>mode2Value / 75</c>,
    /// mode 3 <c>mode3Value / 100</c>; (0, 0) for a slot outside 0..7 and in the modes without one.
    /// </summary>
    public (int Current, int Goal) ProgressOf(int player) => PlayerTable.IsSlot(player) ? Condition.Progress(Context, player) : (0, 0);

    // the original writes the quest text every tick; the event goes out when an active player's value changes
    void EmitProgress()
    {
        if (!Condition.ShowsProgress(Context)) return;
        var table = World.System<PlayerTable>();
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            if (!table[i].Active) continue;
            var progress = ProgressOf(i);
            if (progress == shownProgress[i]) continue;
            shownProgress[i] = progress;
            World.Emit(new VictoryProgress(i, progress.Current, progress.Goal));
        }
    }

    int IVictoryView.StateOf(int player) => PlayerTable.IsSlot(player) ? Conditions.State[player] : VictoryConditions.Playing;

    bool IVictoryView.HasWon(int player) => PlayerTable.IsSlot(player) && Conditions.Won[player];

    int IVictoryView.StateTimeOf(int player) => PlayerTable.IsSlot(player) ? Conditions.StateTime[player] : 0;
}
