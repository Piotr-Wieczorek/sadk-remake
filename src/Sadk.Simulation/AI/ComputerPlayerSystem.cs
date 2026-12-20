using Sadk.Engine;
using Core.Game.AI;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// Step 16: computer players (<c>NAI::System::Tick</c> S 00581a30; ai-player.md). For a new game its grids are sized and filled
/// right before the players are created (<c>Game_LoadWorldFromDescriptor</c> S 005ac770). A new game's computer slots are activated through <see cref="INewPlayerHandler"/>
/// (<c>NAI::System::ActivatePlayer</c>); the AI's own id allocations (an AI cell per new building at a new coarse position,
/// needs, productions) come with it.
/// <para>
/// The AI plays through the simulation's own functions from inside the tick, as the original does (ai-player.md §1): it
/// places buildings, flags and streets directly, not through commands.
/// </para>
/// </summary>
[SimSystem("core.game.ai", After = "core.game.statistics")]
[BuildOrder(WorldBuildPhase.NewGame, Before = "core.game.players")]
public sealed partial class ComputerPlayerSystem : SimSystem, INewPlayerHandler, IVillageAi, IMilitaryAi, INavyAi
{
    AiPlayer[] players = Array.Empty<AiPlayer>();
    AiData? data;
    // ProducerOf's answers by good (the registry is read-only after the data stage) and the tribes' tables
    readonly Dictionary<int, BuildingDef?> producers = new();
    readonly List<AiTribeData> tribes = new();

    /// <summary>
    /// +0x10: the eight computer players, one per slot, active or not.
    /// </summary>
    public IReadOnlyList<AiPlayer> AiPlayers => players;

    /// <summary>
    /// +0x80: the AI tick counter, raised at every tick while <see cref="Enabled"/>.
    /// </summary>
    public uint AiTick { get; private set; }

    /// <summary>
    /// +0x8c: true from the constructor; the cinematic pair clears and restores it (§4, <see cref="MapScript.GameCinematic"/>).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// <c>nGame::System +0x634</c>: <see cref="Enabled"/> as it was when a cinematic began, restored when it ends
    /// (<see cref="MapScript.GameCinematic"/>, S 00782b60, S 00782bb0). Not saved, as the game system's field is not; true
    /// before any cinematic [inferred: a save made while a cinematic runs cannot be made through the original's interface].
    /// </summary>
    public bool EnabledBeforeCinematic { get; set; } = true;

    /// <summary>
    /// The initialized flag the original writes first (<c>NAI::System::Store</c> S 00581ad0).
    /// </summary>
    public bool Initialized { get; private set; }

    public AiData Data => data ??= new AiData(World.Registry,
        World.Rules.TryGet<Economy.IAiBuildingRoleRule>(out var roles) ? roles : Economy.CoreGameAiBuildingRole.Instance);

    public MapSystem Map => World.System<MapSystem>();

    public VillageSystem Village => World.System<VillageSystem>();

    public PlayerTable Players => playerTable ??= World.System<PlayerTable>();

    // held: the update asks it for every slot each tick (a world's systems are fixed)
    PlayerTable? playerTable;

    public MilitaryConfigDef? MilitaryConfig => World.TryGetSystem<VillageSystem>(out var v) ? v.MilitaryConfig : null;

    public override void Start(MatchSetup setup)
    {
        players = Enumerable.Range(0, PlayerTable.SlotCount).Select(i => new AiPlayer(this, i)).ToArray();
        Initialized = true;
        StartShared();
    }

    /// <summary>
    /// The computer players' clock: <c>GameSystem+0x78</c> (<see cref="VillageSystem.NextTickTime"/>).
    /// </summary>
    public float Now => Village.NextTickTime;

    /// <summary>
    /// <c>NAI::System::ActivatePlayer(player, start, level)</c> S 00581c40 (read 2026-10-16): <c>Player::Activate</c> with the
    /// profile of id <paramref name="profile"/> (the original's parameter <c>level</c> is the profile's id; a new match's comes
    /// from <see cref="ProfileFor"/>), then <c>OnBuildingAdded</c> for every own building of the village (its order) and
    /// <c>AddHarbor</c> for every own flag.
    /// </summary>
    public void ActivateComputer(Player player, MapPos start, int profile)
    {
        var ai = players[player.Index];
        ai.Activate(start, profile);
        foreach (var b in Village.Buildings.ToList())
            if (b.Owner == player.Index && ai.Active) ai.OnBuildingAdded(b);
        if (World.TryGetSystem<StreetNetSystem>(out var net))
            foreach (var f in net.FlagsOf(player.Index).ToList()) ai.AddHarbor(f);
    }

    /// <summary>
    /// <c>AIPlayers_NotifyBuildingAdded</c> S 0053bdd0, at the end of the building constructors (placement and transfer): the
    /// owner's computer player, when active, mirrors it.
    /// </summary>
    public void BuildingAdded(Building b)
    {
        if (PlayerTable.IsSlot(b.Owner) && players.Length > b.Owner && players[b.Owner].Active) players[b.Owner].OnBuildingAdded(b);
    }

    /// <summary>
    /// <c>AIPlayers_NotifyBuildingRemoved</c> S 0053bdf0, from the building destructor after its orders are cancelled.
    /// </summary>
    public void BuildingRemoved(Building b)
    {
        if (PlayerTable.IsSlot(b.Owner) && players.Length > b.Owner && players[b.Owner].Active) players[b.Owner].OnBuildingRemoved(b);
    }

    /// <summary>
    /// <c>AIPlayers_NotifyHarborAdded</c> S 0053be50, from <c>Flag::LinkNavyObject</c> S 00669e60 when a flag is linked to the
    /// harbour on its cell: the flag owner's computer player, when active, files the harbour (<see cref="AiPlayer.AddHarbor"/>).
    /// [deviation: crash] S 0053be50: the original indexes its players with the owner unchecked; an owner that is no slot files
    /// nothing.
    /// </summary>
    public void HarborAdded(Flag flag)
    {
        if (PlayerTable.IsSlot(flag.Owner) && players.Length > flag.Owner && players[flag.Owner].Active) players[flag.Owner].AddHarbor(flag);
    }

    /// <summary>
    /// <c>AIPlayers_NotifyHarborRemoved</c> S 0053be70, from <c>Flag::UnlinkNavyObject</c> S 00669eb0 while the flag still holds
    /// its harbour: the flag owner's computer player, when active, drops it (<see cref="AiPlayer.RemoveHarbor"/>).
    /// </summary>
    public void HarborRemoved(Flag flag)
    {
        if (PlayerTable.IsSlot(flag.Owner) && players.Length > flag.Owner && players[flag.Owner].Active) players[flag.Owner].RemoveHarbor(flag);
    }

    /// <summary>
    /// <c>NAI::System::Tick</c> S 00581a30 (read 2026-10-16): while enabled the AI tick raised; per slot 0..7 the military map
    /// stepped when the slot's game player is active, then an active computer player is deactivated when it has no cell, else
    /// updated with the AI tick; then the shared resource maps stepped.
    /// </summary>
    public override void Update()
    {
        if (!Enabled) return;
        if (RepairPending) RepairUnsavedComputers();
        if (FormerHumansPending) ActivateFormerHumans();
        AiTick++;
        for (int i = 0; i < players.Length; i++)
        {
            if (Players[i].Active) StepMilitaryMap(i);
            var p = players[i];
            if (!p.Active) continue;
            if (p.Cells.All.Count == 0) p.Deactivate();
            else p.Update((int)AiTick);
        }
        StepResourceMaps();
    }

    /// <summary>
    /// <c>PropertiesDb::FindBuildingProducingGood</c>: the first building type of the registry (in the building map's order)
    /// whose slot 0 or 1 produces the good; null when none.
    /// </summary>
    public BuildingDef? ProducerOf(int good)
    {
        if (producers.TryGetValue(good, out var known)) return known;
        BuildingDef? found = null;
        if (World.Registry is { } r && r.TryGetKind(BaseKinds.Building, out _))
            foreach (var e in r.EntriesById(BaseKinds.Building))
                if (e.Definition is BuildingDef b && (AiData.Product(b, 0).Good == good || AiData.Product(b, 1).Good == good))
                {
                    found = b;
                    break;
                }
        producers[good] = found;
        return found;
    }

    /// <summary>
    /// The lists and first-building answers of a tribe (<see cref="AiTribeData"/>), resolved at the first ask.
    /// </summary>
    public AiTribeData TribeData(TribeDef tribe)
    {
        foreach (var t in tribes)
            if (t.Tribe == tribe) return t;
        var made = new AiTribeData(Data, tribe);
        tribes.Add(made);
        return made;
    }

    /// <summary>
    /// <c>MinDistanceToEnemyMilitaryBuilding(pos, player, 1, 1)</c> S 005337e0 (military.md §3.1), the military's own query
    /// (<see cref="EnemyDistances.MinDistanceToEnemyMilitaryBuilding"/> with the ignore flags); 1000 without a military system.
    /// </summary>
    public int MinDistanceToEnemyMilitary(MapPos pos, int player) =>
        World.TryGetSystem<MilitarySystem>(out var military) ? military.EnemyDistances.MinDistanceToEnemyMilitaryBuilding(pos, player, true) : 1000;
}

/// <summary>
/// The computer players' side of the harbours (<c>AIPlayers_NotifyHarborAdded</c> / <c>Removed</c>): the navy calls the first
/// system in tick order that implements it when a flag is linked to its harbour and when that link goes.
/// </summary>
[ModApi(Since = "0.4")]
[Service("navy.ai")]
public interface INavyAi
{
    /// <summary>
    /// S 0053be50.
    /// </summary>
    void HarborAdded(Flag flag);

    /// <summary>
    /// S 0053be70.
    /// </summary>
    void HarborRemoved(Flag flag);
}

/// <summary>
/// The computer players' side of the village (<c>AIPlayers_NotifyBuildingAdded</c> / <c>Removed</c>): the village calls the
/// service <c>village.ai</c> at the end of a building's constructor and in its destructor.
/// </summary>
[ModApi(Since = "0.4")]
[Service("village.ai")]
public interface IVillageAi
{
    /// <summary>
    /// S 0053bdd0.
    /// </summary>
    void BuildingAdded(Building b);

    /// <summary>
    /// S 0053bdf0.
    /// </summary>
    void BuildingRemoved(Building b);
}
