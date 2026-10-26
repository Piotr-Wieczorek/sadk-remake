using System.Globalization;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Victory;

/// <summary>
/// <c>EWinCondition</c>, the values of <c>MapInfo+0x1c8</c> <c>winCondition</c> (players-victory.md §2.4; the names are the UI
/// keys' <c>!LOBBY_MATCHMAKING_WINCONDITION_*</c>, 5 the one <c>logic.victory_setupQuests</c> S 005af7e0 sets): kept as the
/// original's numbers because the map info and saves store them.
/// </summary>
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
/// <see cref="PlayerDefeated"/>), and an ally eliminated before the declaration shares the win. Whether the Refined mod
/// changes either is an open decision.
/// </para>
/// </summary>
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
    /// <c>VictoryCond_Update</c> S 00535d70 (read 2026-10-16), once per logic tick, last of the systems:
    /// <list type="number">
    /// <item><description>in every mode but 5, at tick 0: the win condition becomes quest 0 (<c>VictoryCond_ActivateQuest</c>
    /// S 0053a8b0: <c>!VictoryCond_&lt;mode&gt;</c>, a visible main quest without marker, in the map script's quest slots);</description></item>
    /// <item><description>every slot still playing is checked for elimination (<see cref="CheckPlayerEliminated"/>), slots 0..7;</description></item>
    /// <item><description>every slot still playing refreshes its progress (<see cref="UpdateProgress"/>);</description></item>
    /// <item><description>the lowest slot that plays, has not won and has reached the condition (<see cref="IsVictoryReached"/>)
    /// is declared the winner (<see cref="DeclareWinner"/>): at most one declaration per tick;</description></item>
    /// <item><description>the local player's outcome (<see cref="UpdateLocalQuest"/>): in mode 5 the quest test, in the others
    /// quest 0's text and flags.</description></item>
    /// </list>
    /// </summary>
    public override void Update()
    {
        int mode = WinCondition;
        int tick = World.Tick;
        var quests = World.TryGetSystem<MapScriptSystem>(out var script) ? script.Quests : null;
        if (mode != WinConditions.Scenario && tick == 0)
            quests?.SetQuest(0, "!VictoryCond_" + mode.ToString(CultureInfo.InvariantCulture), 0, MapPos.None, true, tick, World);
        var state = Conditions.State;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (state[i] == VictoryConditions.Playing) CheckPlayerEliminated(i);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (state[i] == VictoryConditions.Playing) UpdateProgress(i, mode);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (state[i] == VictoryConditions.Playing && !Conditions.Won[i] && IsVictoryReached(i))
            {
                DeclareWinner(i);
                break;
            }
        EmitProgress(mode);
        if (script is not null) UpdateLocalQuest(mode, script);
    }

    /// <summary>
    /// The tail of <c>VictoryCond_Update</c> S 00535d70 for the local player (<see cref="MapScriptSystem.LocalPlayer"/>,
    /// <c>PlayerTable::FindLocalPlayer</c>). Mode 5, while the local player has not won and still plays: all main quests finished
    /// (<c>GameQuery::AreAllMainQuestsFinished</c> S 0052da20) → the local player is declared the winner and every quest is hidden
    /// (S 00535fd0); else a main quest failed (<c>IsAnyMainQuestFailed</c> S 0052da60) → its state becomes 3. Other modes: quest 0's
    /// text is the local player's progress (<c>VictoryCond_UpdateQuestText</c> S 0053a9d0: <c>"&lt;current&gt;/&lt;goal&gt;"</c> in modes
    /// 1..3, empty otherwise); reached → finished and hidden (S 0053a730, only while not finished); else a state other than 0 →
    /// failed and hidden (S 0053a750, only while not failed). Slot 0 is written without a test of its kind.
    /// </summary>
    void UpdateLocalQuest(int mode, MapScriptSystem script)
    {
        int local = script.LocalPlayer;
        var quests = script.Quests;
        if (mode == WinConditions.Scenario)
        {
            if (Conditions.Won[local] || Conditions.State[local] != VictoryConditions.Playing) return;
            if (quests.AreAllMainQuestsFinished())
            {
                DeclareWinner(local);
                quests.HideAll(World);
            }
            else if (quests.IsAnyMainQuestFailed())
                Conditions.State[local] = VictoryConditions.QuestFailed;
            return;
        }
        var (current, goal) = ProgressOf(local);
        string text = mode is WinConditions.DestroyAllEnemies or WinConditions.Conquer or WinConditions.Coin
            ? current.ToString(CultureInfo.InvariantCulture) + "/" + goal.ToString(CultureInfo.InvariantCulture)
            : "";
        quests.SetText(0, text, World.Tick, World);
        if (IsVictoryReached(local))
        {
            if (!quests[0].Finished) quests.Set(0, World, finished: true, visible: false);
        }
        else if (Conditions.State[local] != VictoryConditions.Playing && !quests[0].Failed)
            quests.Set(0, World, failed: true, visible: false);
    }

    /// <summary>
    /// <c>NVillage::System::FindPlayerBuildingWithDefFlags</c> S 005579a0: the first building of the village's depot list
    /// (+0x20) owned by the player whose type is a headquarters type (depot, casern and territory building: the castle),
    /// whatever its state (a site or a building whose destroy countdown runs counts until it is removed); null for none.
    /// </summary>
    public Building? FindHeadquarters(int player)
    {
        if (!World.TryGetSystem<VillageSystem>(out var village)) return null;
        foreach (var b in village.DepotBuildings)
            if (b.Owner == player && VillageSystem.IsHeadquartersType(b.Definition)) return b;
        return null;
    }

    /// <summary>
    /// <c>VictoryConditions::CheckPlayerEliminated</c> S 00535b90: a slot without a headquarters (<see cref="FindHeadquarters"/>)
    /// is eliminated (state 1, its tick), active or not, so the unused slots go on the first tick.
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
    /// </summary>
    void CheckPlayerEliminated(int i)
    {
        if (FindHeadquarters(i) is not null) return;
        int tick = World.Tick;
        Conditions.State[i] = VictoryConditions.Eliminated;
        Conditions.StateTime[i] = tick;
        var table = World.System<PlayerTable>();
        var p = table[i];
        World.Emit(new PlayerDefeated(i, tick, p.Active));
        if (!p.Active || !World.Setup.Network || !IsHuman(p)) return;
        foreach (var r in table.ActivePlayers)
            if (r.Index != i && IsHuman(r) && Conditions.State[r.Index] != VictoryConditions.Eliminated)
                World.Emit(new MessagePosted(r.Index, "!DEFEAT", 8, MapPos.None)
                    { Args = new[] { p.Name, i.ToString(CultureInfo.InvariantCulture) }, TextFormat = DefeatLetterFormat });
    }

    /// <summary>
    /// The composition of the <c>!DEFEAT</c> letter (S 00535b90): the key's text, ": ", the name, " (", the index, ")".
    /// </summary>
    public const string DefeatLetterFormat = "{0}: {1} ({2})";

    static bool IsHuman(Player p) => p.Kind is SlotKind.LocalHuman or SlotKind.RemoteHuman;

    /// <summary>
    /// <c>VictoryCond_UpdateProgress</c> S 0053a770, only for an active player: mode 1 counts the active enemies and subtracts
    /// the headquarters buildings of the depot list whose owner is an enemy; mode 2 takes the latest sample of statistics
    /// series 0 (0 while empty); mode 3 the coin counter.
    /// </summary>
    void UpdateProgress(int i, int mode)
    {
        var table = World.System<PlayerTable>();
        var p = table[i];
        if (!p.Active) return;
        var e = Conditions.Entries[i];
        switch (mode)
        {
            case WinConditions.DestroyAllEnemies:
                int enemies = 0;
                for (int j = 0; j < PlayerTable.SlotCount; j++)
                    if (table[j].Active && table[j].IsEnemyOf(p)) enemies++;
                int castles = 0;
                if (World.TryGetSystem<VillageSystem>(out var village))
                    foreach (var b in village.DepotBuildings)
                        if (VillageSystem.IsHeadquartersType(b.Definition) && PlayerTable.IsSlot(b.Owner) && table[b.Owner].IsEnemyOf(p)) castles++;
                e.EnemyCount = enemies;
                e.EnemiesWithoutHq = enemies - castles;
                break;
            case WinConditions.Conquer:
                e.Mode2Value = World.TryGetSystem<StatisticsSystem>(out var s2) ? s2[i].LatestValue(0) : 0;
                break;
            case WinConditions.Coin:
                e.Mode3Value = World.TryGetSystem<StatisticsSystem>(out var s3) ? s3[i].CoinCount : 0;
                break;
        }
    }

    /// <summary>
    /// <c>VictoryConditions::IsVictoryReached(i)</c> S 00535870: false for an inactive slot; mode 1: no enemy castle
    /// (<c>enemyCount == enemiesWithoutHq</c>, at once when there is no enemy); mode 2: the territory values of every active
    /// slot that is not an enemy (itself and allies, eliminated ones with their last value) sum to more than 74; mode 3: their
    /// coin values to more than 99; any other mode never.
    /// </summary>
    public bool IsVictoryReached(int i)
    {
        if (!PlayerTable.IsSlot(i)) return false;
        var table = World.System<PlayerTable>();
        var p = table[i];
        if (!p.Active) return false;
        int mode = WinCondition;
        switch (mode)
        {
            case WinConditions.DestroyAllEnemies:
                return Conditions.Entries[i].EnemyCount == Conditions.Entries[i].EnemiesWithoutHq;
            case WinConditions.Conquer:
            case WinConditions.Coin:
                int sum = 0;
                for (int j = 0; j < PlayerTable.SlotCount; j++)
                    if (table[j].Active && !table[j].IsEnemyOf(p))
                        sum += mode == WinConditions.Conquer ? Conditions.Entries[j].Mode2Value : Conditions.Entries[j].Mode3Value;
                return sum > (mode == WinConditions.Conquer ? TerritoryThreshold : CoinThreshold);
            default:
                return false;
        }
    }

    /// <summary>
    /// <c>VictoryConditions::DeclareWinner(w)</c> S 00535990: for every active slot in order, an enemy of <c>w</c> still playing
    /// has lost (state 2) and every other slot (w, its allies, eliminated ones too) has won; each of those writes the tick into
    /// <b><c>stateTime[w]</c></b>, never into its own entry (players-victory.md §3.7, the live cases of 2026-10-12). Then
    /// <see cref="MatchDecided"/>: the referee message and the profile's map completion are the services'.
    /// </summary>
    void DeclareWinner(int w)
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
    /// A player's own progress in the quest's form (<c>VictoryCond_UpdateQuestText</c> S 0053a9d0): mode 1
    /// <c>enemiesWithoutHq / enemyCount</c>, mode 2 <c>mode2Value / 75</c>, mode 3 <c>mode3Value / 100</c>; (0, 0) otherwise.
    /// </summary>
    public (int Current, int Goal) ProgressOf(int player)
    {
        if (!PlayerTable.IsSlot(player)) return (0, 0);
        var e = Conditions.Entries[player];
        return WinCondition switch
        {
            WinConditions.DestroyAllEnemies => (e.EnemiesWithoutHq, e.EnemyCount),
            WinConditions.Conquer => (e.Mode2Value, TerritoryThreshold + 1),
            WinConditions.Coin => (e.Mode3Value, CoinThreshold + 1),
            _ => (0, 0),
        };
    }

    // the original writes the quest text every tick; the event goes out when an active player's value changes
    void EmitProgress(int mode)
    {
        if (mode is not (WinConditions.DestroyAllEnemies or WinConditions.Conquer or WinConditions.Coin)) return;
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

    /// <summary>
    /// The full state hash only: the original hashes no victory state (players-victory.md §8).
    /// </summary>
    public override void WriteState(ChecksumWriter w) => Conditions.WriteState(w);
}
