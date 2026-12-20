using Core.Game.AI;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Sacrifices;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// A computer player as a map's script steers it (<see cref="MapScript.Computer"/>): what it may do. Everything is allowed when it
/// begins, and all of it is saved with the match.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MapComputer
{
    readonly AiPlayer ai;

    internal MapComputer(AiPlayer ai) => this.ai = ai;

    /// <summary>
    /// It attacks other players.
    /// </summary>
    public bool Attacks { get => ai.AttackAllowed; set => ai.AttackAllowed = value; }

    /// <summary>
    /// How often it may still weigh an attack, −1 for as often as it likes; each time counts, whether it attacks or not.
    /// </summary>
    public int AttackBudget { get => ai.Military.Attack.Budget; set => ai.Military.Attack.Budget = value; }

    /// <summary>
    /// It claims new land.
    /// </summary>
    public bool Expands { get => ai.ExpansionEnabled; set => ai.ExpansionEnabled = value; }

    /// <summary>
    /// It builds what its economy needs.
    /// </summary>
    public bool BuildsEconomy { get => ai.NeedsEnabled; set => ai.NeedsEnabled = value; }

    /// <summary>
    /// It makes coins.
    /// </summary>
    public bool MakesCoins { get => ai.CoinProductionEnabled; set => ai.CoinProductionEnabled = value; }

    /// <summary>
    /// It plants trees.
    /// </summary>
    public bool PlantsTrees { get => ai.ForestingEnabled; set => ai.ForestingEnabled = value; }

    /// <summary>
    /// It builds catapults near its enemies.
    /// </summary>
    public bool BuildsCatapults { get => ai.CatapultsLocalEnabled; set => ai.CatapultsLocalEnabled = value; }

    /// <summary>
    /// It offers sacrifices.
    /// </summary>
    public bool MakesSacrifices { get => ai.SacrificesEnabled; set => ai.SacrificesEnabled = value; }

    /// <summary>
    /// It builds ships.
    /// </summary>
    public bool BuildsShips { get => ai.ShipConstructionEnabled; set => ai.ShipConstructionEnabled = value; }

    /// <summary>
    /// It builds no harbour on this cell.
    /// </summary>
    public void ForbidHarbour(MapPos at)
    {
        if (!ai.ForbiddenHarborPositions.Contains(at)) ai.ForbidHarborPosition(at);
    }

    /// <summary>
    /// Ends <see cref="ForbidHarbour"/>.
    /// </summary>
    public void AllowHarbour(MapPos at) => ai.AllowHarborPosition(at);

    /// <summary>
    /// It leaves this player alone.
    /// </summary>
    public void Spare(int player)
    {
        if (PlayerTable.IsSlot(player) && !ai.EnemyExclusions.Contains(player)) ai.AddEnemyExclusion(player);
    }

    /// <summary>
    /// Ends <see cref="Spare"/>.
    /// </summary>
    public void SpareNoLonger(int player)
    {
        if (ai.EnemyExclusions.Contains(player)) ai.RemoveEnemyExclusion(player);
    }

    /// <summary>
    /// The computer does nothing more for the player; what it has built stays.
    /// </summary>
    public void Stop() => ai.Deactivate();
}

/// <remarks>
/// <para>
/// The players among each other: war and peace, the computer players, sacrifices.
/// </para>
/// </remarks>
public abstract partial class MapScript
{
    /// <summary>
    /// The computer that plays for the slot, or null when none does.
    /// <code><![CDATA[
    /// if (Computer(3) is { } pirates) pirates.Attacks = false;
    /// ]]></code>
    /// </summary>
    public MapComputer? Computer(int player) =>
        PlayerOf(player) is not null && System<ComputerPlayerSystem>() is { } ai && ai.AiPlayers.Count > player && ai.AiPlayers[player].Active
            ? new MapComputer(ai.AiPlayers[player]) : null;

    /// <summary>
    /// Lets the computer play for a slot that has none, people's included: its strength is one of the data's,
    /// <c>"ai_weak"</c>, <c>"ai_normal"</c>, <c>"ai_strong"</c>.
    /// </summary>
    public MapComputer? StartComputer(int player, string strength = "ai_normal")
    {
        int profile = Entry(BaseKinds.AiProfile, "computer player", strength).Id;
        if (Computer(player) is { } running) return running;
        if (PlayerOf(player) is not { } p || System<ComputerPlayerSystem>() is not { } ai || System<MapSystem>() is not { } map) return null;
        if (player < map.Info.StartPositions.Count && ai.AiPlayers.Count > player) ai.ActivateComputer(p, map.Info.StartPositions[player], profile);
        return Computer(player);
    }

    /// <summary>
    /// Puts a player into another team: players of one team are no enemies and see each other's land.
    /// </summary>
    public void SetTeam(int player, int team)
    {
        if (PlayerOf(player) is not null) System<PlayerTable>()!.ChangeTeam(player, team);
    }

    /// <summary>
    /// Gives a player another name.
    /// </summary>
    public void SetName(int player, string name)
    {
        if (PlayerOf(player) is not null) System<PlayerTable>()!.Rename(player, name);
    }

    /// <summary>
    /// Everything one player has goes to another: buildings, streets, ships. Its settlers stay behind, and new carriers come.
    /// </summary>
    public void GiveEverything(int from, int to)
    {
        if (from != to && PlayerOf(from) is not null && PlayerOf(to) is not null) System<PlayerTable>()!.TransferAssets(from, to);
    }

    /// <summary>
    /// The player has come upon the other's land.
    /// </summary>
    public bool HasReached(int player, int other) => PlayerOf(other) is not null && PlayerOf(player)?.HasReached(other) == true;

    /// <summary>
    /// Where the player came upon the other's land, null before that.
    /// </summary>
    public MapPos? WhereReached(int player, int other) => HasReached(player, other) ? PlayerOf(player)!.ReachedAt(other) : null;

    /// <summary>
    /// The player has seen the other's land.
    /// </summary>
    public bool HasSeen(int player, int other) => PlayerOf(other) is not null && PlayerOf(player)?.HasSpotted(other) == true;

    /// <summary>
    /// The player attacks the other one now.
    /// </summary>
    public bool IsAttacking(int player, int other) =>
        PlayerOf(player) is not null && PlayerOf(other) is not null && System<MilitarySystem>()?.IsPlayerAttacking(player, other) == true;

    /// <summary>
    /// Somebody attacks the player now.
    /// </summary>
    public bool IsUnderAttack(int player) => PlayerOf(player) is not null && System<MilitarySystem>()?.Fights.Any(f => f.DefenderPlayer == player) == true;

    /// <summary>
    /// The building of the player that is attacked now, the first when there are several; null without one.
    /// </summary>
    public Building? BuildingUnderAttack(int player) => PlayerOf(player) is null ? null : MapOperations.UnderAttack(World, player);

    /// <summary>
    /// The player's military strength, as the statistics last counted it.
    /// </summary>
    public int MilitaryStrength(int player) => PlayerOf(player) is null ? 0 : (int)(System<StatisticsSystem>()?[player].LatestValue(4) ?? 0);

    // ── Sacrifices ──────────────────────────────────────────────────────────────────────────────────────────────────

    int SacrificeId(string sacrifice) => Entry(BaseKinds.Sacrifice, "sacrifice", sacrifice).Id;

    /// <summary>
    /// Offers the player a sacrifice it would not have by itself; with <paramref name="tell"/> the player gets the message.
    /// </summary>
    public void AddSacrifice(int player, string sacrifice, bool tell = true)
    {
        int id = SacrificeId(sacrifice);
        if (PlayerOf(player) is not null) System<SacrificeSystem>()?.AddSacrificeOffer(player, id, tell);
    }

    /// <summary>
    /// The player cannot make the sacrifice until <see cref="AllowSacrifice"/>.
    /// </summary>
    public void ForbidSacrifice(int player, string sacrifice)
    {
        int id = SacrificeId(sacrifice);
        if (PlayerOf(player) is not null) System<SacrificeSystem>()?.LockSacrifice(player, id);
    }

    /// <summary>
    /// Ends <see cref="ForbidSacrifice"/>.
    /// </summary>
    public void AllowSacrifice(int player, string sacrifice)
    {
        int id = SacrificeId(sacrifice);
        if (PlayerOf(player) is not null) System<SacrificeSystem>()?.UnlockSacrifice(player, id);
    }

    /// <summary>
    /// The sacrifice of the player has been made and works now; with a cell, only one made on its continent counts.
    /// </summary>
    public bool IsSacrificeRunning(int player, string sacrifice, MapPos? onContinentOf = null)
    {
        int id = SacrificeId(sacrifice);
        if (PlayerOf(player) is null) return false;
        return onContinentOf is { } cell ? MapOperations.SacrificeRunsOn(World, player, id, Continent(cell)) : System<SacrificeSystem>()?.SacrificeStarted(player, id) == true;
    }

    /// <summary>
    /// How much of the goods for an ordered sacrifice has come, 0 to 1; null when none of the player's buildings waits for them.
    /// </summary>
    public float? SacrificeProgress(int player, string sacrifice)
    {
        int id = SacrificeId(sacrifice);
        return PlayerOf(player) is null ? null : System<SacrificeSystem>()?.OrderProgress(player, id);
    }

    /// <summary>
    /// The player has a finished place of sacrifice on the continent the cell lies on.
    /// </summary>
    public bool HasSacrificeBuilding(int player, MapPos onContinentOf) =>
        PlayerOf(player) is not null && MapOperations.SacrificeBuildingOn(World, player, Continent(onContinentOf));

    /// <summary>
    /// Orders a sacrifice at a place of sacrifice, as its player can; false when the game does not allow it there now.
    /// </summary>
    public bool OrderSacrifice(Building at, string sacrifice)
    {
        int id = SacrificeId(sacrifice);
        if (System<SacrificeSystem>() is not { } s || !s.IsSacrificeBuilding(at) || s.CheckCanOrder(at, id) != 0) return false;
        s.Order(at, id);
        return true;
    }

    /// <summary>
    /// Makes the sacrifice ordered at the place, for or against a player; false when it is not ready.
    /// </summary>
    public bool MakeSacrifice(Building at, int target)
    {
        if (PlayerOf(target) is null || System<SacrificeSystem>() is not { } s || !s.IsSacrificeBuilding(at) || s.CheckCanStart(at) != 0) return false;
        s.SetTarget(at, target);
        s.StartOrdered(at);
        return true;
    }

    /// <summary>
    /// Tells every other player that this one orders a sacrifice, and which (<c>logic.pl_sendOrderSacrificeMessage</c> S 005b1000).
    /// </summary>
    public void AnnounceSacrifice(int player, string sacrifice)
    {
        var def = (SacrificeDef)Entry(BaseKinds.Sacrifice, "sacrifice", sacrifice).Definition;
        if (PlayerOf(player) is not { } p) return;
        MapOperations.SendToAllExcept(World, player, "!Player orders sacrifice", p.Name);
        MapOperations.SendToAllExcept(World, player, "!Sacrifice ordered", def.Name);
    }
}
