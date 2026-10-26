using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// Step 9: settlers (<c>NSettlers::System</c>, ctor S 00654dd0, vftable 007f8394; settlers-jobs.md §2.2, §3.1, §3.3, §4).
/// Six lists, one per settler type, each in creation order; every tick the lists are updated in the order Soldier,
/// Constructor, Worker, Specialist, Carrier, NPC (<c>NSettlers::System::Update</c> S 00654ce0) by
/// <see cref="SettlerLists{T}"/> (<c>UpdateSettlerVector</c> S 00654a10): the count of a list is read once, a settler in
/// state 2 returns its value to the owner's nearest home and is erased, one in state 6 is erased, every other one is
/// updated.
/// <para>
/// The creation-tick rule follows from that loop and the tick order: a settler made in an earlier step of the tick (the
/// village's order system) is updated in its creation tick, one made by a later step (the transport's
/// <c>SpawnCarrierWithPackage</c>) from the next tick.
/// </para>
/// <para>
/// The village, the street net, the transport and the military plug in through the interfaces of
/// <c>SettlerServices.cs</c> and <c>SettlerJobs.cs</c>: the first system in tick order that implements one serves it
/// (<c>SettlerSystem.Services.cs</c>). The presentation's views and motion samples are in <c>SettlerSystem.Output.cs</c>.
/// </para>
/// </summary>
[SimSystem("core.game.settlers", After = "core.game.mapbatch.end")]
public sealed partial class SettlerSystem : SimSystem
{
    readonly SettlerLists<Settler> lists = new();
    readonly Dictionary<EntityId, Settler> byId = new();
    EntityId entered = EntityId.None;

    /// <summary>
    /// <c>+0x64</c>: set by S 00654240 from <c>InitSubsystems</c>; stored and loaded, read by nothing else (settlers-jobs.md
    /// §2.2). Not in the checksum.
    /// </summary>
    public bool SetUp { get; private set; }

    /// <summary>
    /// The settlers of a type (<c>ESettlerType</c>) in creation order.
    /// </summary>
    public IReadOnlyList<Settler> Of(SettlerType type) => lists[(int)type];

    /// <summary>
    /// Every settler, list by list in type order 0..5.
    /// </summary>
    public IEnumerable<Settler> All
    {
        get
        {
            for (int t = 0; t < SettlerTypes.Count; t++)
                foreach (var s in lists[t]) yield return s;
        }
    }

    public int Count => byId.Count;

    /// <summary>
    /// A settler by id.
    /// </summary>
    public Settler? ById(EntityId id) => byId.GetValueOrDefault(id);

    public override void Start(MatchSetup setup)
    {
        SetUp = true;
        ResolveServices();
    }

    // ── creation and removal (settlers-jobs.md §3.1, §3.3) ──────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NSettlers::System::CreateSettler(player, cell, good)</c> S 00656500 with the creator's <c>leaveBuilding</c>: by the
    /// good's settler type the creator (S 006560d0..006563a0) makes the settler (a new unique id, then its movement on the
    /// cell, state 1) and appends it to its list; with <paramref name="leaveBuilding"/> (always for a constructor or
    /// specialist, whose constructors pass it) the settler is in state 0 and its <c>LeaveBuilding</c> walk has started.
    /// A good of no settler type creates nothing and draws no id. The settler is announced
    /// (<see cref="EntityAdded"/>, <see cref="AddReason.Spawned"/>) before its walk starts; nothing of the simulation lies
    /// between the two.
    /// </summary>
    public Settler? CreateSettler(int player, MapPos cell, RegistryEntry good, bool leaveBuilding)
    {
        if (good.Definition is not GoodDef def) return null;
        var type = def.SettlerType;
        if (type is < SettlerType.Worker or > SettlerType.Npc) return null;
        var id = World.Ids.NewId();
        Settler s = type switch
        {
            SettlerType.Worker => new Worker(this, id, player, good, cell),
            SettlerType.Constructor => new Constructor(this, id, player, good, cell),
            SettlerType.Carrier => new Carrier(this, id, player, good, cell),
            SettlerType.Soldier => new Soldier(this, id, player, good, cell),
            SettlerType.Specialist => new Specialist(this, id, player, good, cell),
            _ => new Npc(this, id, player, good, cell),
        };
        lists.Add((int)type, s);
        byId[id] = s;
        Emit(new EntityAdded(id, EntityKind.Settler, good, player, cell, s.FinePos, AddReason.Spawned));
        if (leaveBuilding || type is SettlerType.Constructor or SettlerType.Specialist) s.BeginLeavingBuilding();
        return s;
    }

    /// <summary>
    /// <c>se_createSettler(player, good, x, y)</c> S 005ae160: nothing for a player index of 8 or more, an inactive player or
    /// a cell outside the map; workers, constructors, specialists and NPCs leave a building, carriers and soldiers do not.
    /// </summary>
    public Settler? CreateFromScript(int player, RegistryEntry good, MapPos cell)
    {
        if (player is < 0 or >= 8 || !World.System<PlayerTable>().IsActive(player) || !World.System<MapSystem>().InMap(cell)) return null;
        var type = (good.Definition as GoodDef)?.SettlerType ?? SettlerType.None;
        return CreateSettler(player, cell, good, type is not (SettlerType.Carrier or SettlerType.Soldier));
    }

    /// <summary>
    /// <c>System::RemoveSettler</c> S 00654c20: erased and deleted at once (a street torn up, workers released), announced as
    /// <see cref="RemoveReason.Removed"/>.
    /// </summary>
    public bool RemoveSettler(Settler s)
    {
        if (!lists.Remove((int)s.SettlerType, s)) return false;
        Destroy(s, RemoveReason.Removed, EntityId.None);
        return true;
    }

    /// <summary>
    /// <c>NavyLink_UnlinkShipConstructor</c> S 0053c360 through the navy (<see cref="ISettlerShips"/>); without a navy only the
    /// builder's reference is cleared.
    /// </summary>
    internal void UnlinkShipConstructor(Constructor builder)
    {
        if (Ships is { } ships) ships.UnlinkShipConstructor(builder);
        else builder.ConstructionShip = EntityId.None;
    }

    // the destructors (S 006568b0 and the class dtors): a carrier's own (Carrier::dtor S 0065afb0, the carrier jobs), a
    // soldier's own (Soldier::dtor S 0065a4e0, the soldier jobs), a builder's ship link (Constructor::dtor S 0065e600), then the
    // carried package discarded and the home reference unlinked (Settler_UnlinkHomeBuilding S 0053bf80); the other links are
    // released by their owners
    void Destroy(Settler s, RemoveReason reason, EntityId into)
    {
        if (s is Carrier carrier) CarrierJobs?.Destroyed(carrier);
        if (s is Soldier soldier) SoldierJobs?.Destroyed(soldier);
        // Constructor::dtor S 0065e600: the ship link (the site link is the village's, Workplaces below)
        if (s is Constructor { ConstructionShip.IsValid: true } builder) UnlinkShipConstructor(builder);
        if (s.Package.IsValid) Transport?.DiscardPackage(s);
        Homes?.UnlinkHome(s);
        Workplaces?.SettlerDestroyed(s);
        // the ship link (+0xf8), then SettlerMovement::Destruct S 00657050: the flag queue and the cargo
        FlagQueue?.SettlerDestroyed(s.Movement);
        byId.Remove(s.Id);
        Emit(new EntityRemoved(s.Id, EntityKind.Settler, s.Profession, s.Player, s.Cell, s.FinePos, reason) { Into = into });
    }

    /// <summary>
    /// <c>NSettlers::System::Update</c> S 00654ce0.
    /// </summary>
    public override void Update() => lists.Update(OnEntered, OnErased);

    // UpdateSettlerVector S 00654a10, state 2: the owner's nearest home by distance without a limit (no distance test here)
    void OnEntered(Settler s)
    {
        var home = Homes?.FindNearest(s.Player, s.Cell, s.HomeListOf, -2, HomeSearch.ByDistance) ?? HomeBuilding.None;
        entered = home.Id;
        if (home.Found) Homes!.OnSettlerEntered(home.Id, s);
    }

    void OnErased(Settler s)
    {
        bool wasEntered = s.State == SettlerStates.Entered;
        Destroy(s, wasEntered ? RemoveReason.Entered : RemoveReason.Died, wasEntered ? entered : EntityId.None);
        entered = EntityId.None;
    }

    // ── checksum and state (settlers-jobs.md §7) ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NSettlers::System::StoreUntagged</c> S 00654490: the six lists in type order 0..5, each
    /// (<c>StoreUntaggedSettlerVector</c> S 00654300) its count, then per settler the owner's index and the settler's
    /// <c>StoreUntagged</c>. <c>flag64</c> is not in it.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            w.UInt32((uint)list.Count);
            foreach (var s in list)
            {
                w.Int32(s.Player);
                s.WriteUntagged(w);
            }
        }
    }

    /// <summary>
    /// The whole state: <c>flag64</c>, then per list the count and per settler its owner and whole state.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(SetUp);
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            w.UInt32((uint)list.Count);
            foreach (var s in list)
            {
                w.Int32(s.Player);
                s.WriteState(w);
            }
        }
    }
}
