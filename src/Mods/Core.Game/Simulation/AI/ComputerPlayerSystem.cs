using Core.Game.AI;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// Step 16: computer players (<c>NAI::System::Tick</c> S 00581a30; ai-player.md). Its post-load runs after the resources', as
/// in <c>NLogic::System::PostLoad</c>. A new game's computer slots are activated through <see cref="INewPlayerHandler"/>
/// (<c>NAI::System::ActivatePlayer</c>); the AI's own id allocations (an AI cell per new building at a new coarse position,
/// needs, productions) come with it.
/// <para>
/// The AI plays through the simulation's own functions from inside the tick, as the original does (ai-player.md §1): it
/// places buildings, flags and streets directly, not through commands.
/// </para>
/// </summary>
[SimSystem("core.game.ai", After = "core.game.statistics")]
[BuildOrder(WorldBuildPhase.PostLoad, After = "core.game.resources")]
public sealed partial class ComputerPlayerSystem : SimSystem, INewPlayerHandler, IVillageAi, IMilitaryAi
{
    AiPlayer[] players = Array.Empty<AiPlayer>();
    AiData? data;
    float nextTickTime;
    int nextTickTimeTick = int.MinValue;

    /// <summary>
    /// +0x10: the eight computer players, one per slot, active or not.
    /// </summary>
    public IReadOnlyList<AiPlayer> AiPlayers => players;

    /// <summary>
    /// +0x80: the AI tick counter, raised at every tick while <see cref="Enabled"/>.
    /// </summary>
    public uint AiTick { get; private set; }

    /// <summary>
    /// +0x8c: true from the constructor; the cinematic pair clears and restores it (§4).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// The initialized flag the original writes first (<c>NAI::System::Store</c> S 00581ad0).
    /// </summary>
    public bool Initialized { get; private set; }

    public AiData Data => data ??= new AiData(World.Registry);

    public MapSystem Map => World.System<MapSystem>();

    public VillageSystem Village => World.System<VillageSystem>();

    public PlayerTable Players => World.System<PlayerTable>();

    public MilitaryConfigDef? MilitaryConfig => World.TryGetSystem<VillageSystem>(out var v) ? v.MilitaryConfig : null;

    public override void Start(MatchSetup setup)
    {
        players = Enumerable.Range(0, PlayerTable.SlotCount).Select(i => new AiPlayer(this, i)).ToArray();
        Initialized = true;
        StartShared();
    }

    /// <summary>
    /// The shared grids of the system (resource maps, military maps; Expansion/).
    /// </summary>
    partial void StartShared();

    /// <summary>
    /// <c>GameSystem+0x78</c> (<c>nextTickTime</c>, logic-core.md §3.1) during the current tick: the start clock's value plus the
    /// f32 tick interval (<c>cfg_setGameSpeed</c>) once for every tick run since the start, added one at a time in float32 (as
    /// the catapults keep it, <c>Military/Catapult.cs</c>).
    /// </summary>
    public float Now
    {
        get
        {
            if (nextTickTimeTick == int.MinValue || nextTickTimeTick > World.Tick)
            {
                nextTickTime = World.StartClock.NextTickTime;
                nextTickTimeTick = World.BuiltTick + 1;
            }
            float interval = Village.GameConfig.GameSpeed;
            while (nextTickTimeTick < World.Tick)
            {
                nextTickTime += interval;
                nextTickTimeTick++;
            }
            return nextTickTime;
        }
    }

    /// <summary>
    /// <c>NAI::System::ActivatePlayer(player, start, level)</c> S 00581c40 (read 2026-10-16): <c>Player::Activate</c> with the
    /// profile of key <c>level</c>, then <c>OnBuildingAdded</c> for every own building of the village (its order) and
    /// <c>AddHarbor</c> for every own flag.
    /// </summary>
    public void ActivateComputer(Player player, MapPos start, int level)
    {
        var ai = players[player.Index];
        ai.Activate(start, level);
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
    /// <c>NAI::System::Tick</c> S 00581a30 (read 2026-10-16): while enabled the AI tick raised; per slot 0..7 the military map
    /// stepped when the slot's game player is active, then an active computer player is deactivated when it has no cell, else
    /// updated with the AI tick; then the shared resource maps stepped.
    /// </summary>
    public override void Update()
    {
        if (!Enabled) return;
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

    partial void StepMilitaryMap(int slot);

    partial void StepResourceMaps();

    /// <summary>
    /// <c>PropertiesDb::FindBuildingProducingGood</c>: the first building type of the registry (in the building map's order)
    /// whose slot 0 or 1 produces the good; null when none.
    /// </summary>
    public BuildingDef? ProducerOf(int good)
    {
        if (World.Registry is not { } r || !r.TryGetKind(BaseKinds.Building, out _)) return null;
        foreach (var e in r.EntriesByOriginalId(BaseKinds.Building))
            if (e.Definition is BuildingDef b && (AiData.Product(b, 0).Good == good || AiData.Product(b, 1).Good == good)) return b;
        return null;
    }

    /// <summary>
    /// <c>MinDistanceToEnemyMilitaryBuilding(pos, player, 1, 1)</c> S 005337e0 (military.md §3.1): the hex distance to the nearest
    /// territory building of an enemy whose distance the player's military settings do not ignore; 1000 when there is none.
    /// The harbour branch comes with the navy [inferred: the routes to enemy harbours are not counted here].
    /// </summary>
    public int MinDistanceToEnemyMilitary(MapPos pos, int player)
    {
        int best = 1000;
        var me = Players[player];
        foreach (var b in Village.TerritoryBuildings)
        {
            if (!PlayerTable.IsSlot(b.Owner) || b.Owner == player) continue;
            var other = Players[b.Owner];
            if (!me.IsEnemyOf(other) || me.Military.IgnoresDistanceTo(b.Owner)) continue;
            best = Math.Min(best, HexGrid.Distance(b.Cell, pos));
        }
        return best;
    }

    /// <summary>
    /// <c>NAI::System::StoreBody</c> S 00581b90, item 9 of the lockstep checksum (§7): initialized; per slot the player (and the
    /// military map of an active slot); the AI tick; the resource maps; enabled.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialized);
        for (int i = 0; i < players.Length; i++)
        {
            players[i].Write(w);
            if (Players[i].Active) WriteMilitaryMap(w, i);
        }
        w.UInt32(AiTick);
        WriteResourceMaps(w);
        w.Bool(Enabled);
    }

    partial void WriteMilitaryMap(ChecksumWriter w, int slot);

    partial void WriteResourceMaps(ChecksumWriter w);
}

/// <summary>
/// The computer players' side of the village (<c>AIPlayers_NotifyBuildingAdded</c> / <c>Removed</c>): the village calls the
/// first system in tick order that implements it at the end of a building's constructor and in its destructor.
/// </summary>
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
