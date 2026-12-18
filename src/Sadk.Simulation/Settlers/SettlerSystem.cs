using Sadk.Engine;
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
[ModApi]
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
    [ModApi]
    public IReadOnlyList<Settler> Of(SettlerType type) => lists[(int)type];

    /// <summary>
    /// Every settler, list by list in type order 0..5.
    /// </summary>
    [ModApi]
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
    /// The records of movies not made yet, as fresh movies write them (<see cref="FreshMovieRecords"/>).
    /// </summary>
    internal FreshMovieRecords FreshMovies { get; } = new();

    /// <summary>
    /// A settler by id.
    /// </summary>
    [ModApi]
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
    /// cell, state 1) and appends it to its list; the creator is the good's settler class (<see cref="ClassOf"/>: a mod's class
    /// the good names, else the base class of its type, the original's). With <paramref name="leaveBuilding"/> (always for a
    /// constructor or specialist, whose constructors pass it: <see cref="ISettlerClass.AlwaysLeavesBuilding"/>) the settler is
    /// in state 0 and its <c>LeaveBuilding</c> walk has started. A good of no settler type creates nothing and draws no id. The
    /// settler is announced (<see cref="EntityAdded"/>, <see cref="AddReason.Spawned"/>, then its state,
    /// <see cref="EntityStateChanged"/>) before its walk starts; nothing of the simulation lies between the two.
    /// </summary>
    public Settler? CreateSettler(int player, MapPos cell, RegistryEntry good, bool leaveBuilding)
    {
        if (good.Definition is not GoodDef def) return null;
        var type = def.SettlerType;
        if (type is < SettlerType.Worker or > SettlerType.Npc) return null;
        var id = World.Ids.NewId();
        var c = ClassNamed(SettlerClassNames.Of(def)!);
        var s = Make(c, new SettlerInit(this, id, player, good, cell), type);
        lists.Add((int)type, s);
        byId[id] = s;
        Emit(new EntityAdded(id, EntityKind.Settler, good, player, cell, s.FinePos, AddReason.Spawned));
        // the state it is made in (1), which no change announces: the original's scene polls it from the first tick
        Emit(new EntityStateChanged(id, s.State));
        s.DrawnStateChanged();
        if (leaveBuilding || c.AlwaysLeavesBuilding) s.BeginLeavingBuilding();
        return s;
    }

    /// <summary>
    /// A remake addition: <paramref name="settler"/> is drawn as the settler of <paramref name="look"/> (a good of a settler
    /// type) while it keeps its own profession and job (<see cref="Settler.Look"/>); null, or its own profession, draws it as
    /// itself again. A change is announced (<see cref="SettlerLookChanged"/>). False and nothing changed when the settler is not
    /// held here or the good is of no settler type. The base game neither calls it nor reads the look.
    /// </summary>
    [ModApi]
    public bool SetLook(Settler settler, RegistryEntry? look)
    {
        if (!ReferenceEquals(ById(settler.Id), settler)) return false;
        if (look is not null && (look.Definition as GoodDef)?.SettlerType is null or SettlerType.None) return false;
        if (ReferenceEquals(look, settler.Profession)) look = null;
        if (ReferenceEquals(settler.Look, look)) return true;
        settler.Look = look;
        Emit(new SettlerLookChanged(settler.Id, settler.Player, look));
        return true;
    }

    /// <summary>
    /// A remake addition: <paramref name="settler"/> changes its profession to <paramref name="profession"/> in place. The
    /// original has no such step (its order system always makes a new settler, <c>SettlerSpawn::SpawnSettlerOfGood</c>
    /// S 00564e00, and a builder whose site is done goes home, S 0065e1d0); the base game never calls this, so a match
    /// without a mod that does keeps the original's state. The change is built from the original's pieces:
    /// <list type="number">
    /// <item>the old settler's links released as its destructor releases them (S 006568b0: the class's own,
    /// <c>Constructor::dtor</c> S 0065e600 and the like; the home, <c>Settler_UnlinkHomeBuilding</c> S 0053bf80; the
    /// workplace or site, <c>VillageLink_UnlinkWorker</c> S 0053c440 or the builder reference; the flag queue,
    /// <c>SettlerMovement::Destruct</c> S 00657050), without its removal: it is not counted as dead or entered;</item>
    /// <item>a settler of the new profession's class (<see cref="ClassOf"/>, made as the creator makes one,
    /// S 00656500) with the <b>same id</b>, in state 1 (its class's job starts at its next update), facing the old one's way,
    /// standing on the centre of <paramref name="at"/> (the old one's cell without it) as a new settler stands on its cell. A
    /// job that starts with a street walk needs a settler on the street net: a caller whose settler stands off it (a builder
    /// hammering beside its site) names the cell the new job starts from;</item>
    /// <item>it takes the old one's place in the lists: the same slot when the settler type stays, else appended to the
    /// new type's list (updated in this tick when that list's loop has not run yet, as a new settler).</item>
    /// </list>
    /// The presentation sees the settler go and come back with its new type (<see cref="EntityRemoved"/>,
    /// <see cref="EntityAdded"/> with <see cref="RemoveReason.TypeChanged"/> / <see cref="AddReason.TypeChanged"/>), then
    /// <see cref="SettlerProfessionChanged"/>. The caller links the new settler (a workplace, a site, a street); the
    /// village's <c>TakeAsWorker</c> does it for a building's worker. Returns the new settler, or null and nothing changed when
    /// the settler is not held here, is dying, carries a package or sits aboard a ship, or the good is of no settler type.
    /// The per-type statistics (the population count, <c>S 00534110</c>) read the lists, so they follow the move.
    /// </summary>
    [ModApi]
    public Settler? ChangeProfession(Settler settler, RegistryEntry profession, MapPos? at = null)
    {
        if (profession.Definition is not GoodDef def) return null;
        var type = def.SettlerType;
        if (type is < SettlerType.Worker or > SettlerType.Npc) return null;
        if (!ReferenceEquals(byId.GetValueOrDefault(settler.Id), settler) || settler.IsDying || settler.Package.IsValid
            || settler.Ship.IsValid || settler.Movement.IsAboard)
            return null;
        var c = ClassNamed(SettlerClassNames.Of(def)!);
        var from = settler.Profession;
        var cell = settler.Cell;
        var fine = settler.FinePos;
        settler.DestroyClass();
        Homes?.UnlinkHome(settler);
        Workplaces?.SettlerDestroyed(settler);
        FlagQueue?.SettlerDestroyed(settler.Movement);
        var made = Make(c, new SettlerInit(this, settler.Id, settler.Player, profession, at ?? cell), type);
        made.Heading = settler.Heading;
        if (!lists.Exchange((int)settler.SettlerType, settler, (int)type, made))
            throw new InvalidOperationException($"{settler} is held by id but in no list");
        byId[settler.Id] = made;
        Emit(new EntityRemoved(settler.Id, EntityKind.Settler, from, settler.Player, cell, fine, RemoveReason.TypeChanged) { Look = settler.Look });
        Emit(new EntityAdded(made.Id, EntityKind.Settler, profession, made.Player, made.Cell, made.FinePos, AddReason.TypeChanged));
        Emit(new EntityStateChanged(made.Id, made.State));
        made.DrawnStateChanged();
        Emit(new SettlerProfessionChanged(made.Id, made.Player, from, profession));
        return made;
    }

    /// <summary>
    /// The settler class the settlers of a profession are made of (<see cref="SettlerClassNames.Of(GoodDef)"/>) in the world's
    /// mod set; null for a good of no settler type.
    /// </summary>
    [ModApi]
    public ISettlerClass? ClassOf(GoodDef good) => SettlerClassNames.Of(good) is { } name ? ClassNamed(name) : null;

    /// <summary>
    /// Whether a settler of the profession that a map script or a building sends out walks out of the building first: its
    /// class's <see cref="ISettlerClass.LeavesBuilding"/> (every class of the original but the carrier and the soldier); false
    /// for a good of no settler type.
    /// </summary>
    [ModApi]
    public bool LeavesBuilding(RegistryEntry good) => good.Definition is GoodDef def && ClassOf(def) is { LeavesBuilding: true };

    readonly Dictionary<string, ISettlerClass> classes = new(StringComparer.Ordinal);

    // the class registered under the name; a name no mod registers is an InvalidOperationException (a mod set checks its goods when it
    // loads, SettlerClassNames.Check)
    ISettlerClass ClassNamed(string name)
    {
        if (classes.TryGetValue(name, out var c)) return c;
        if (!World.Named.TryGet<ISettlerClass>(SettlerClassNames.Registry, name, out c))
            throw new InvalidOperationException($"the settler class {name} is registered by no mod of the set");
        return classes[name] = c;
    }

    // a settler of the class, which must be in the list of the profession's type
    static Settler Make(ISettlerClass c, in SettlerInit init, SettlerType type)
    {
        var s = c.Create(init);
        if (s.SettlerType != type || !ReferenceEquals(s.System, init.System))
            throw new InvalidOperationException($"the settler class {c.GetType().FullName} made a {s.SettlerType} settler of {init.Profession.Key} for the list {type}");
        return s;
    }

    /// <summary>
    /// <c>se_createSettler(player, good, x, y)</c> S 005ae160: nothing for a player index of 8 or more, an inactive player or
    /// a cell outside the map; workers, constructors, specialists and NPCs leave a building, carriers and soldiers do not
    /// (<see cref="LeavesBuilding"/>).
    /// </summary>
    public Settler? CreateFromScript(int player, RegistryEntry good, MapPos cell)
    {
        if (player is < 0 or >= 8 || !World.System<PlayerTable>().IsActive(player) || !World.System<MapSystem>().InMap(cell)) return null;
        return CreateSettler(player, cell, good, LeavesBuilding(good));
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

    // the destructors (S 006568b0 and the class dtors): the class's own first (Settler.DestroyClass: Carrier::dtor S 0065afb0,
    // Soldier::dtor S 0065a4e0, Constructor::dtor S 0065e600), then the carried package discarded and the home reference
    // unlinked (Settler_UnlinkHomeBuilding S 0053bf80); the other links are released by their owners
    void Destroy(Settler s, RemoveReason reason, EntityId into)
    {
        s.DestroyClass();
        if (s.Package.IsValid) Transport?.DiscardPackage(s);
        Homes?.UnlinkHome(s);
        Workplaces?.SettlerDestroyed(s);
        // the ship link (+0xf8), then SettlerMovement::Destruct S 00657050: the flag queue and the cargo
        FlagQueue?.SettlerDestroyed(s.Movement);
        byId.Remove(s.Id);
        Emit(new EntityRemoved(s.Id, EntityKind.Settler, s.Profession, s.Player, s.Cell, s.FinePos, reason) { Into = into, Look = s.Look });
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

}
