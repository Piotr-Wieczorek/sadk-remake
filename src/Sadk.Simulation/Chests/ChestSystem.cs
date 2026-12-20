using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Chests;

/// <summary>
/// Step 19: the map chests (<c>LogicChestSystem</c>, 0x28 bytes, ctor S 0052d400; logic-core.md §3.5,
/// quests-sacrifices-stats.md §3.4). The chests in creation order (<c>+0x14</c>, a vector the update walks by index); a chest
/// opens on the tick the player whose territory has covered its cell for <see cref="OwningTime"/> ticks takes it
/// (<see cref="Update"/>). Chests come from <c>logic.map_createChest</c> (goods), from a network match's distribution after the
/// players (<see cref="DistributeForNetworkMatch"/>) or from a mod (<see cref="AddChest(int, MapPos)"/>). Nothing removes a chest in a
/// running match: an open one stays, drawn as the open-chest doodad (<c>Reset</c> S 0052d360 runs only before a load).
/// <para>
/// The chests are not in the original's lockstep checksum (logic-core.md §3.6): they are in the state hash only
/// (<see cref="WriteState"/>). Its post-load (the "chest added" events, <c>PostLoad</c> S 0052d2c0) runs before the spawn
/// points', as in <c>NLogic::System::PostLoad</c>.
/// </para>
/// </summary>
[ModApi]
[SimSystem("core.game.chests", After = "core.game.spawns")]
[BuildOrder(WorldBuildPhase.PostLoad, Before = "core.game.spawns")]
public sealed partial class ChestSystem : SimSystem, IEntityProvider
{
    /// <summary>
    /// The message type of the chest messages (<c>PlayerMessages_SendToPlayer(5, ...)</c>).
    /// </summary>
    public const int MessageType = 5;

    readonly List<Chest> chests = new();
    readonly Dictionary<EntityId, Chest> byId = new();
    GameConfigDef? config;
    IChestOpenedRule? opened;

    /// <summary>
    /// <c>+0x10</c>: set at the world's set-up (<c>SetInitialized</c> S 0052d080 from <c>InitSubsystems</c> S 00527f70), else
    /// what the save holds.
    /// </summary>
    public bool Initialized { get; private set; } = true;

    /// <summary>
    /// <c>+0x24</c>: true from the constructor (S 0052d400); a cinematic clears it and <c>Enable</c> S 0052d090 sets it again
    /// (<see cref="MapScript.GameCinematic"/>); while it is false the update does nothing (no progress, no opening). Saved.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// The chests in creation order.
    /// </summary>
    public IReadOnlyList<Chest> Chests => chests;

    /// <summary>
    /// <c>GameConfig+0x5c</c> (<c>cfg_setChestOwningTime</c> S 0054c1e0): the ticks a player's territory must hold a chest's
    /// cell before it opens.
    /// </summary>
    public int OwningTime => Config.ChestOwningTime;

    GameConfigDef Config => config ??= World.Config<GameConfigDef>(BaseKinds.GameConfigKey) ?? new GameConfigDef();

    IChestOpenedRule Opened => opened ??= World.Rules.TryGet<IChestOpenedRule>(out var r) ? r : OriginalChestOpened.Instance;

    /// <summary>
    /// The chest with the id, or null.
    /// </summary>
    public Chest? ById(EntityId id) => byId.GetValueOrDefault(id);

    /// <summary>
    /// <c>LogicChestSystem::FindChestAt</c> S 0052d250: the first chest (creation order) on the cell, or null.
    /// </summary>
    public Chest? FindAt(MapPos cell)
    {
        foreach (var c in chests)
            if (c.Cell == cell) return c;
        return null;
    }

    public bool TryGetEntity(EntityId id, out object entity)
    {
        bool found = byId.TryGetValue(id, out var c);
        entity = c!;
        return found;
    }

    /// <summary>
    /// The chests on the cells, in creation order (the original walks its vector, <see cref="FindAt"/>).
    /// </summary>
    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.Chest) return;
        foreach (var c in chests)
            if (cells.Contains(c.Cell)) into.Add(c.Id);
    }

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.PostLoad)
        {
            // LogicChestSystem::PostLoad S 0052d2c0: "chest added" for each chest in vector order (the render side picks the
            // open or closed model from IsOpenable)
            foreach (var c in chests)
            {
                SetLook(c);
                World.Emit(c.Added(AddReason.Loaded));
            }
        }
        else if (phase == WorldBuildPhase.LoadMap) LoadMapChests(build);
        else if (phase == WorldBuildPhase.NewGame)
        {
            PlaceMapChests(build);
            DistributeForNetworkMatch(build);
        }
    }

    /// <summary>
    /// <c>LogicChestSystem::AddChest(kind, cell)</c> S 0052d560: the cell cleared for the chest
    /// (<c>LogicChest_ClearCellForChest</c> S 0052d110: its deposit removed, then the doodad at its sample vertex), a new chest
    /// of the content kind (ctor S 00539240: no owner, no content, a new unique id, grid bit 0x400 on the cell) appended, and
    /// "chest added" (<c>NotifyChestAdded</c> S 00531ba0). The original checks nothing; a cell outside the map or a kind no
    /// content of the match has (<see cref="Contents"/>) throws here.
    /// </summary>
    public Chest AddChest(int contentKind, MapPos cell)
    {
        var map = World.System<MapSystem>();
        if (!map.InMap(cell)) throw new ArgumentOutOfRangeException(nameof(cell), $"the cell {cell} is outside the map");
        if (ContentOf(contentKind) is null) throw new ArgumentException($"no chest content has the id {contentKind}", nameof(contentKind));
        if (World.TryGetSystem<ResourceSystem>(out var resources)) resources.RemoveDepositAt(cell);
        if (World.TryGetSystem<DoodadSystem>(out var doodads) && doodads.FindAt(cell.SampleVertex) is { } d)
            doodads.Remove(d, RemoveReason.Removed);
        var chest = new Chest { Id = World.Ids.NewId(), Cell = cell, FinePos = cell.SampleVertex, ContentKind = contentKind };
        map.SetBits(cell, GridBits.LogicObject);
        SetLook(chest);
        chests.Add(chest);
        byId[chest.Id] = chest;
        World.Emit(chest.Added(AddReason.Placed));
        return chest;
    }

    /// <summary>
    /// <c>LogicChestSystem::Update</c> S 0052d660: nothing while not <see cref="Enabled"/>; else each chest that is not open, in
    /// creation order, has its opening updated (<see cref="UpdateOpening"/>), and one that is open after it opens
    /// (<see cref="Open"/>). An open chest is never touched again.
    /// </summary>
    public override void Update()
    {
        if (!Enabled) return;
        int time = OwningTime;
        var map = World.System<MapSystem>();
        var players = World.System<PlayerTable>();
        for (int i = 0; i < chests.Count; i++)
        {
            var c = chests[i];
            if (c.IsOpen(time)) continue;
            UpdateOpening(c, map, players);
            if (c.IsOpen(time)) Open(c, players);
        }
    }

    /// <summary>
    /// <c>LogicChest::UpdateOpening</c> S 00539520: the cell's territory owner read; the same owner as last time (−1 included)
    /// counts one tick of progress; another one restarts it at 0 and, when the cell is a player's, tells the others
    /// (<c>!Player is trying to open a chest!</c> with the player's name) and the player (<c>!chest found</c>), type-5 messages at
    /// the chest. The owner is then the cell's.
    /// </summary>
    void UpdateOpening(Chest c, MapSystem map, PlayerTable players)
    {
        int owner = map.TerritoryAt(c.Cell);
        if (c.Owner == owner) c.OpenProgress++;
        else
        {
            c.OpenProgress = 0;
            if (owner != -1)
            {
                SendToAllExcept(players, owner, "!Player is trying to open a chest!", NameOf(players, owner), c.Cell);
                Send(owner, "!chest found", "", c.Cell);
            }
        }
        c.Owner = owner;
    }

    /// <summary>
    /// The opening in <c>LogicChestSystem::Update</c> S 0052d660: the observers (<c>chests.opened</c>,
    /// <see cref="IChestOpenedRule"/>; then <see cref="ChestOpened"/>), the look turned to the open-chest doodad (slot 0xd0,
    /// <c>OnChestOpened</c> S 00680c80), <c>!chest opened!</c> to the owner and <c>!chest opened by Player!</c> with the owner's
    /// name to every other active player, type-5 messages at the chest.
    /// </summary>
    void Open(Chest c, PlayerTable players)
    {
        Opened.Open(new ChestOpenedQuery(c, this));
        World.Emit(new ChestOpened(c.Id, c.Owner, c.ContentKind, c.Cell));
        World.Emit(c.Removed(RemoveReason.TypeChanged));
        SetLook(c);
        World.Emit(c.Added(AddReason.TypeChanged));
        Send(c.Owner, "!chest opened!", "", c.Cell);
        SendToAllExcept(players, c.Owner, "!chest opened by Player!", NameOf(players, c.Owner), c.Cell);
    }

    void SetLook(Chest c)
    {
        var look = (c.IsOpen(OwningTime) ? Config.OpenChestDoodad : Config.ChestDoodad)?.Entry;
        c.Type = look;
        c.TypeId = look?.Id ?? -1;
    }

    static string NameOf(PlayerTable players, int p) => PlayerTable.IsSlot(p) ? players[p].Name : "";

    /// <summary>
    /// <c>PlayerMessages_SendToPlayer(5, player, key, arg, cell)</c> S 005c00e0.
    /// </summary>
    void Send(int player, string key, string arg, MapPos cell) =>
        World.Emit(new MessagePosted(player, key, MessageType, cell) { Args = new[] { arg } });

    /// <summary>
    /// <c>PlayerMessages_SendToAllExcept(5, except, key, arg, cell)</c> S 005c0120: every active player but one.
    /// </summary>
    void SendToAllExcept(PlayerTable players, int except, string key, string arg, MapPos cell)
    {
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (i != except && players[i].Active) Send(i, key, arg, cell);
    }

    /// <summary>
    /// The chests' state for the state hash; not in the lockstep checksum (logic-core.md §3.6).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Bool(Enabled);
        w.Int32(chests.Count);
        foreach (var c in chests)
        {
            w.Int64(c.Id.Value);
            w.Int32(c.Cell.X);
            w.Int32(c.Cell.Y);
            w.Int32(c.Owner);
            w.Int32(c.ContentKind);
            w.Int32(c.GoodId);
            w.Int32(c.GoodCount);
            w.UInt32(c.ChestId);
            w.Int32(c.OpenProgress);
        }
    }
}
