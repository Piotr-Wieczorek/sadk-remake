using System.Collections;
using System.Reflection;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What a component is attached to (docs/remake/mods.md §14.2): an entity of any kind (a building, a settler, a flag, a
/// street, a package, a deposit, an animal, a ship, a mod's own), a player, or the world itself. The holders have one
/// order, the same on every machine: the world, the players by index, then the entities by their kind's name (ordinal) and
/// their id. A remake addition.
/// </summary>
/// <param name="Kind">the entity kind's name (<see cref="EntityKind.Name"/>), <see cref="PlayerKind"/> or <see cref="WorldKind"/></param>
/// <param name="Id">the entity's id, the player's index, 0 for the world</param>
[ModApi(Since = "0.4")]
public readonly record struct ComponentHolder(string Kind, long Id) : IComparable<ComponentHolder>
{
    /// <summary>
    /// The kind of the world's own holder.
    /// </summary>
    public const string WorldKind = "world";

    /// <summary>
    /// The kind of a player's holder.
    /// </summary>
    public const string PlayerKind = "player";

    /// <summary>
    /// The world (the match): one holder.
    /// </summary>
    public static ComponentHolder World => new(WorldKind, 0);

    /// <summary>
    /// The player of an index.
    /// </summary>
    public static ComponentHolder Player(int index) => new(PlayerKind, index);

    /// <summary>
    /// An entity of a kind.
    /// </summary>
    public static ComponentHolder Entity(EntityKind kind, EntityId id) => new(kind.Name, id.Value);

    /// <summary>
    /// Whether the holder is an entity (neither the world nor a player).
    /// </summary>
    public bool IsEntity => Kind is not (WorldKind or PlayerKind or null);

    /// <summary>
    /// The entity's id; <see cref="EntityId.None"/> for the world and a player.
    /// </summary>
    public EntityId EntityId => IsEntity ? new EntityId(Id) : EntityId.None;

    int Rank => Kind switch { WorldKind => 0, PlayerKind => 1, _ => 2 };

    /// <summary>
    /// The holders' order: the world, the players by index, the entities by kind name (ordinal) and id.
    /// </summary>
    public int CompareTo(ComponentHolder other)
    {
        int c = Rank.CompareTo(other.Rank);
        if (c == 0) c = string.CompareOrdinal(Kind, other.Kind);
        return c != 0 ? c : Id.CompareTo(other.Id);
    }

    public override string ToString() => Kind switch { WorldKind => "the world", PlayerKind => $"player {Id}", _ => $"{Kind} {Id}" };
}

/// <summary>
/// How a component came to its holder.
/// </summary>
[ModApi(Since = "0.4")]
public enum ComponentOrigin : byte
{
    /// <summary>
    /// The definition of the holder's type lists it (<see cref="Def.Components"/>).
    /// </summary>
    Definition,

    /// <summary>
    /// Its type attaches itself to every holder of the kind (<see cref="IComponentType.AttachTo"/>).
    /// </summary>
    Kind,

    /// <summary>
    /// An operation attached it (<see cref="ComponentStore.Attach(ComponentHolder, string)"/>).
    /// </summary>
    Attached,
}

/// <summary>
/// One component of a holder (mods.md §14.2): the use that names its type (a definition's, with its parameters, or the bare
/// name), the type and the state.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ComponentInstance
{
    internal ComponentInstance(ComponentHolder holder, SlotUse use, IComponentType type, ComponentState state, ComponentOrigin origin, bool ticks)
    {
        Holder = holder;
        Use = use;
        Type = type;
        State = state;
        Origin = origin;
        Ticks = ticks;
    }

    /// <summary>
    /// What it is attached to. A building that changes its owner is a new entity: its components go over to it.
    /// </summary>
    public ComponentHolder Holder { get; internal set; }

    public SlotUse Use { get; }
    public IComponentType Type { get; }
    public ComponentState State { get; }
    public ComponentOrigin Origin { get; internal set; }

    /// <summary>
    /// The component's name, the name of its type (<see cref="SlotUse.Use"/>).
    /// </summary>
    public string Name => Use.Use;

    /// <summary>
    /// False once it was detached or its holder went away.
    /// </summary>
    public bool Live { get; internal set; } = true;

    // whether the state's class has a tick of its own
    internal bool Ticks { get; }

    /// <summary>
    /// What the component's code sees of this instance.
    /// </summary>
    public ComponentContext Context(World world) => new(world, Holder.EntityId, Use) { Holder = Holder };
}

/// <summary>
/// The components of one holder, in their order: those its definition lists, in the definition's order, then the others
/// (attached by kind or by operation) by name.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ComponentSet : IReadOnlyList<ComponentInstance>
{
    readonly List<ComponentInstance> items = new();

    internal ComponentSet(ComponentHolder holder) => Holder = holder;

    public ComponentHolder Holder { get; internal set; }
    public int Count => items.Count;
    public ComponentInstance this[int index] => items[index];

    /// <summary>
    /// The component of a name, or null.
    /// </summary>
    public ComponentInstance? Get(string name)
    {
        foreach (var c in items)
            if (c.Name == name) return c;
        return null;
    }

    /// <summary>
    /// The state of the component of a name, or null when there is none of that name (or one of another state class).
    /// </summary>
    public T? State<T>(string name) where T : ComponentState => Get(name)?.State as T;

    /// <summary>
    /// One tick of every component, in the set's order. The system that owns the holder's kind calls it
    /// (<see cref="ComponentStore.Claim"/>); the world ticks the others.
    /// </summary>
    public void Tick(World world)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i];
            c.State.Tick(c.Context(world));
        }
    }

    public List<ComponentInstance>.Enumerator GetEnumerator() => items.GetEnumerator();
    IEnumerator<ComponentInstance> IEnumerable<ComponentInstance>.GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();

    internal List<ComponentInstance> Items => items;

    // where a component that no definition lists goes: behind the listed ones, by name
    internal void Insert(ComponentInstance c)
    {
        int at = items.Count;
        while (at > 0 && items[at - 1].Origin != ComponentOrigin.Definition && string.CompareOrdinal(items[at - 1].Name, c.Name) > 0) at--;
        items.Insert(at, c);
    }
}

/// <summary>
/// The system that owns an entity kind's components (<see cref="ComponentStore.Claim"/>): it brings them in line with the
/// entity's life itself, ticks them at its own place of the tick, and writes them into its own record of the save, the
/// checksum and the state hash. core.game's village owns the buildings', whose tick order and record are older than the
/// store.
/// </summary>
[ModApi(Since = "0.4")]
public interface IComponentKindOwner
{
    /// <summary>
    /// A holder of the kind got its first component (its set), or lost its last (null): an operation attached or detached
    /// one, so the owner's own reference follows.
    /// </summary>
    void ComponentsChanged(ComponentHolder holder, ComponentSet? set);
}

/// <summary>
/// A component came to a holder in play: made with the entity (its definition's or its kind's), or attached by an
/// operation. Not emitted for the components a load restores.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record ComponentAttached(ComponentHolder Holder, string Component) : SimEvent;

/// <summary>
/// A component left its holder while the holder lives on: detached by an operation, or no longer listed by the holder's
/// type after a change of type. A holder that goes away takes its components with it without this event.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record ComponentDetached(ComponentHolder Holder, string Component) : SimEvent;

/// <summary>
/// The world's components (docs/remake/mods.md §14.2; <see cref="World.Components"/>): the state mods keep on things that
/// exist. A component is a named <see cref="IComponentType"/> with one <see cref="ComponentState"/> per holder; it comes to
/// a holder in three ways:
/// <list type="bullet">
/// <item>the definition of the holder's type lists it (<see cref="Def.Components"/>, any kind of definition): every entity
/// of that type has it;</item>
/// <item>its type names a kind of holder (<see cref="IComponentType.AttachTo"/>: an entity kind, <c>player</c> or
/// <c>world</c>): every holder of the kind has it;</item>
/// <item>an operation attaches it to one holder (<see cref="Attach(EntityId, string)"/>) and may detach it again.</item>
/// </list>
/// The store makes the states, ticks them, saves and loads them, writes them into the checksum and the state hash, and
/// drops them with their holder, with no code of the mod. A remake addition without a counterpart in the original.
/// <para>
/// <b>Entities.</b> The store follows the world's events: an entity's components are made when its
/// <see cref="EntityAdded"/> is delivered (before the event's handlers run, after the system that emitted it returned), kept
/// through a change of type (<see cref="RemoveReason.TypeChanged"/>, where the components the new type does not list go),
/// through the map editor's taking off (<see cref="RemoveReason.Detached"/>) and an announcement again
/// (<see cref="RemoveReason.Reannounced"/>), and dropped when any other <see cref="EntityRemoved"/> of it was delivered
/// (after the handlers, which still read them). A kind whose
/// system owns its components (<see cref="Claim"/>: core.game's buildings) follows that system instead.
/// </para>
/// <para>
/// <b>Order and lockstep.</b> After the last system of a tick the world ticks the states whose class has a
/// <see cref="ComponentState.Tick"/> of its own, in the holders' order (<see cref="ComponentHolder"/>), a holder's in its
/// set's order. They are saved in a section of their own (<see cref="SectionId"/>) and written into the world's own part of
/// the lockstep check and into the state hash, in the same order, by name. While no holder has a component none of this
/// is written: a match of the base game has the bytes it had without the store.
/// </para>
/// <para>
/// <b>Cost.</b> A world whose mod set registers no component type does nothing here. Otherwise an entity without a
/// component costs one dictionary read when it appears and when it goes; the tick visits only states that tick, from an
/// array that is made again only when such a state comes or goes.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ComponentStore : IComponentView
{
    /// <summary>
    /// The id of the save's extension section that holds the components no system owns.
    /// </summary>
    public const string SectionId = "world.components";

    readonly World world;
    readonly Dictionary<long, ComponentSet> entities = new();
    readonly List<ComponentSet?> players = new();
    ComponentSet? worldSet;
    // the sets no system owns, in the holders' order: what the store itself ticks, saves and hashes
    readonly List<ComponentSet> own = new();
    readonly Dictionary<string, List<ComponentInstance>> byName = new(StringComparer.Ordinal);
    readonly Dictionary<string, IComponentKindOwner> owners = new(StringComparer.Ordinal);
    // per kind of holder the types that attach themselves to it, by name
    readonly Dictionary<string, (IComponentType Type, SlotUse Use)[]> kindTypes = new(StringComparer.Ordinal);
    readonly Dictionary<Type, bool> ticking = new();
    ComponentInstance[]? tickOrder;
    int ownTicking;
    bool restoring;

    internal ComponentStore(World world)
    {
        this.world = world;
        if (world.Named.Registry(ComponentTypes.Registry) is not { } types) return;
        var byKind = new SortedDictionary<string, List<(IComponentType, SlotUse)>>(StringComparer.Ordinal);
        foreach (string name in types.Names.Order(StringComparer.Ordinal))
        {
            Active = true;
            if (!world.Named.TryGet<IComponentType>(ComponentTypes.Registry, name, out var type) || type.AttachTo is not { } kind) continue;
            if (!byKind.TryGetValue(kind, out var list)) byKind[kind] = list = new();
            list.Add((type, new SlotUse(name)));
        }
        foreach (var (kind, list) in byKind) kindTypes[kind] = list.ToArray();
    }

    /// <summary>
    /// Whether the match's mod set registers a component type at all; without one the store does nothing.
    /// </summary>
    public bool Active { get; }

    /// <summary>
    /// The number of components in the world.
    /// </summary>
    public int Count { get; private set; }

    // ── reading ────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The components of an entity, or null when it has none.
    /// </summary>
    public ComponentSet? Of(EntityId entity) => Count != 0 && entities.TryGetValue(entity.Value, out var set) ? set : null;

    /// <summary>
    /// The components of a holder, or null when it has none.
    /// </summary>
    public ComponentSet? Of(ComponentHolder holder) => holder.Kind switch
    {
        ComponentHolder.WorldKind => worldSet,
        ComponentHolder.PlayerKind => holder.Id >= 0 && holder.Id < players.Count ? players[(int)holder.Id] : null,
        _ => Of(holder.EntityId),
    };

    /// <summary>
    /// The components of a player, or null.
    /// </summary>
    public ComponentSet? OfPlayer(int player) => Of(ComponentHolder.Player(player));

    /// <summary>
    /// The world's own components, or null.
    /// </summary>
    public ComponentSet? OfWorld => worldSet;

    /// <summary>
    /// The state of an entity's component of a name; null when it has none of that name (or one of another state class).
    /// </summary>
    public T? Get<T>(EntityId entity, string name) where T : ComponentState => Of(entity)?.Get(name)?.State as T;

    /// <summary>
    /// The state of a holder's component of a name; null when it has none of that name (or one of another state class).
    /// </summary>
    public T? Get<T>(ComponentHolder holder, string name) where T : ComponentState => Of(holder)?.Get(name)?.State as T;

    /// <summary>
    /// Every component of a name in the world, in the holders' order: the table of one component type. The list is the
    /// store's own and changes with it; copy it before a loop that attaches or detaches.
    /// </summary>
    public IReadOnlyList<ComponentInstance> All(string name) =>
        byName.TryGetValue(name, out var list) ? list : Array.Empty<ComponentInstance>();

    // ── operations ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Attaches the component of a name to an entity and returns it; the one it has already, when it has one of that name.
    /// Null when the world has no such entity. An unknown component name is an error (<see cref="ArgumentException"/>).
    /// The state is made by its type (<see cref="IComponentType.Create"/>) with the bare name as its use.
    /// </summary>
    public ComponentInstance? Attach(EntityId entity, string name)
    {
        if (Of(entity)?.Get(name) is { } has) return has;
        return world.TryGet<IEntityView>(entity, out var view) ? Attach(ComponentHolder.Entity(view.Kind, entity), name) : null;
    }

    /// <summary>
    /// Attaches the component of a name to a holder (an entity whose kind the caller knows, a player, the world) and
    /// returns it; the one it has already, when it has one of that name.
    /// </summary>
    public ComponentInstance Attach(ComponentHolder holder, string name)
    {
        if (Of(holder)?.Get(name) is { } has) return has;
        var use = new SlotUse(name);
        var type = ComponentTypes.Of(world, use) ?? throw new ArgumentException($"no component type '{name}' is registered", nameof(name));
        var c = Make(holder, use, type, ComponentOrigin.Attached);
        var set = SetFor(holder, out bool first);
        set.Insert(c);
        Added(c);
        if (first) NotifyOwner(holder, set);
        return c;
    }

    /// <summary>
    /// Attaches the component of a name to an entity when it has none, and returns its state; null when the world has no
    /// such entity or the state is of another class.
    /// </summary>
    public T? Ensure<T>(EntityId entity, string name) where T : ComponentState => Attach(entity, name)?.State as T;

    /// <summary>
    /// Attaches the component of a name to a holder (a player, the world, an entity) when it has none, and returns its
    /// state; null when the state is of another class.
    /// </summary>
    public T? Ensure<T>(ComponentHolder holder, string name) where T : ComponentState => Attach(holder, name).State as T;

    /// <summary>
    /// Takes a component an operation attached (<see cref="ComponentOrigin.Attached"/>) from an entity again; false when it
    /// has none of that name, or has it by its definition or its kind.
    /// </summary>
    public bool Detach(EntityId entity, string name) => Of(entity) is { } set && Detach(set.Holder, name);

    /// <summary>
    /// Takes a component an operation attached from a holder again; false when it has none of that name, or has it by its
    /// definition or its kind.
    /// </summary>
    public bool Detach(ComponentHolder holder, string name)
    {
        if (Of(holder) is not { } set || set.Get(name) is not { Origin: ComponentOrigin.Attached } c) return false;
        set.Items.Remove(c);
        Removed(c);
        world.Emit(new ComponentDetached(holder, name));
        if (set.Count == 0) Forget(set);
        return true;
    }

    // ── the owner of a kind ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A system takes an entity kind's components as its own (in its <see cref="SimSystem.Start"/>): the store keeps and
    /// finds them, and the system calls <see cref="Sync"/>, <see cref="Remove"/>, <see cref="Take"/> and <see cref="Give"/>
    /// as its entities live, ticks their sets (<see cref="ComponentSet.Tick"/>), and saves and hashes them in its own
    /// record (<see cref="Restore"/> for the load). The store then does none of that for the kind.
    /// </summary>
    public void Claim(EntityKind kind, IComponentKindOwner owner) => owners[kind.Name] = owner;

    /// <summary>
    /// Brings a holder's components in line with its definition and its kind: for every component the definition lists, in
    /// its order, the holder's state of that name and type is kept and a missing one made; then the same for the types
    /// that attach themselves to the holder's kind; a component an operation attached stays; one the definition no longer
    /// lists is dropped. With <paramref name="site"/> only the types made for a construction site
    /// (<see cref="IComponentType.OnConstructionSite"/>) are made or kept. Returns the holder's set, or null when it has no
    /// component. The store calls it for the kinds no system owns.
    /// </summary>
    public ComponentSet? Sync(ComponentHolder holder, Def? definition, bool site = false)
    {
        var uses = definition?.Components;
        var byKind = kindTypes.GetValueOrDefault(holder.Kind);
        var set = Of(holder);
        if (set is null && uses is not { Count: > 0 } && byKind is null) return null;
        List<ComponentInstance>? next = null, made = null;
        if (uses is not null)
            foreach (var use in uses)
            {
                var type = ComponentTypes.Of(world, use)
                    ?? throw new InvalidOperationException($"{holder}: no component type '{use.Use}' is registered");
                if (site && !type.OnConstructionSite) continue;
                var c = set?.Get(use.Use);
                if (c is null || !ReferenceEquals(c.Type, type)) (made ??= new()).Add(c = Make(holder, use, type, ComponentOrigin.Definition));
                else c.Origin = ComponentOrigin.Definition;
                (next ??= new()).Add(c);
            }
        int listed = next?.Count ?? 0;
        if (byKind is not null)
            foreach (var (type, use) in byKind)
            {
                if (Find(next, listed, use.Use) || (site && !type.OnConstructionSite)) continue;
                var c = set?.Get(use.Use);
                if (c is null || !ReferenceEquals(c.Type, type)) (made ??= new()).Add(c = Make(holder, use, type, ComponentOrigin.Kind));
                else c.Origin = ComponentOrigin.Kind;
                (next ??= new()).Add(c);
            }
        if (set is not null)
            foreach (var c in set)
                if (c.Origin == ComponentOrigin.Attached && !Find(next, next?.Count ?? 0, c.Name)) (next ??= new()).Add(c);
        // the tail (by kind, by operation) by name
        if (next is not null && next.Count - listed > 1)
            next.Sort(listed, next.Count - listed, Comparer<ComponentInstance>.Create(static (a, b) => string.CompareOrdinal(a.Name, b.Name)));
        if (set is not null)
        {
            foreach (var c in set)
                if (next is null || !next.Contains(c))
                {
                    Removed(c);
                    if (!restoring) world.Emit(new ComponentDetached(holder, c.Name));
                }
            set.Items.Clear();
        }
        if (next is null)
        {
            if (set is not null) Forget(set);
            return null;
        }
        bool first = false;
        set ??= SetFor(holder, out first);
        set.Items.AddRange(next);
        if (made is not null)
            foreach (var c in made) Added(c);
        if (first) NotifyOwner(holder, set);
        return set;
    }

    static bool Find(List<ComponentInstance>? list, int count, string name)
    {
        for (int i = 0; i < count; i++)
            if (list![i].Name == name) return true;
        return false;
    }

    /// <summary>
    /// A holder went away: its components go with it.
    /// </summary>
    public void Remove(ComponentHolder holder)
    {
        if (Of(holder) is not { } set) return;
        foreach (var c in set) Removed(c);
        set.Items.Clear();
        Forget(set);
    }

    /// <summary>
    /// Takes a holder's components out of the store, to hand them to another holder (<see cref="Give"/>): a building that
    /// changes its owner is a new entity with a new id. Null when it has none.
    /// </summary>
    public ComponentSet? Take(ComponentHolder holder)
    {
        if (Of(holder) is not { } set) return null;
        foreach (var c in set) Unlist(c);
        Unindex(set);
        return set;
    }

    /// <summary>
    /// Gives a set taken from one holder (<see cref="Take"/>) to another, which has none: the states go over as they are.
    /// </summary>
    public void Give(ComponentHolder holder, ComponentSet? set)
    {
        if (set is null) return;
        if (Of(holder) is not null) throw new InvalidOperationException($"{holder} has components already");
        set.Holder = holder;
        Index(set);
        foreach (var c in set)
        {
            c.Holder = holder;
            List(c);
        }
    }

    /// <summary>
    /// For a load: a new state of the component of a name on a holder, to read the saved state into; it takes the place
    /// of a state of that name the holder has. How it is there follows from the holder's definition and kind as in
    /// <see cref="Sync"/> (listed, by kind, else attached by an operation). Null when no component type of the name is
    /// registered in this mod set, or the holder's construction state has none yet (<paramref name="site"/>).
    /// </summary>
    public ComponentInstance? Restore(ComponentHolder holder, Def? definition, string name, bool site = false)
    {
        SlotUse? use = null;
        var origin = ComponentOrigin.Attached;
        if (definition is not null)
            foreach (var u in definition.Components)
                if (u.Use == name)
                {
                    use = u;
                    origin = ComponentOrigin.Definition;
                    break;
                }
        if (use is null && kindTypes.GetValueOrDefault(holder.Kind) is { } byKind)
            foreach (var (_, u) in byKind)
                if (u.Use == name)
                {
                    use = u;
                    origin = ComponentOrigin.Kind;
                    break;
                }
        use ??= new SlotUse(name);
        if (ComponentTypes.Of(world, use) is not { } type) return null;
        if (site && origin != ComponentOrigin.Attached && !type.OnConstructionSite) return null;
        restoring = true;
        try
        {
            var set = SetFor(holder, out bool first);
            if (set.Get(name) is { } old)
            {
                set.Items.Remove(old);
                Removed(old);
            }
            var c = Make(holder, use, type, origin);
            if (origin == ComponentOrigin.Definition) InsertListed(set, c, definition!);
            else set.Insert(c);
            Added(c);
            if (first) NotifyOwner(holder, set);
            return c;
        }
        finally { restoring = false; }
    }

    /// <summary>
    /// Runs a part of a load that attaches components: they are read, not come, so none is announced
    /// (<see cref="ComponentAttached"/>).
    /// </summary>
    internal void Quietly(Action load)
    {
        restoring = true;
        try { load(); }
        finally { restoring = false; }
    }

    // a listed component among the listed ones, in the definition's order
    static void InsertListed(ComponentSet set, ComponentInstance c, Def definition)
    {
        int Place(string name)
        {
            for (int i = 0; i < definition.Components.Count; i++)
                if (definition.Components[i].Use == name) return i;
            return int.MaxValue;
        }
        int place = Place(c.Name), at = 0;
        while (at < set.Count && set[at].Origin == ComponentOrigin.Definition && Place(set[at].Name) < place) at++;
        set.Items.Insert(at, c);
    }

    // ── the store's bookkeeping ────────────────────────────────────────────────────────────────────────────────────────

    ComponentInstance Make(ComponentHolder holder, SlotUse use, IComponentType type, ComponentOrigin origin)
    {
        var state = type.Create(new ComponentContext(world, holder.EntityId, use) { Holder = holder });
        var stateType = state.GetType();
        // its setting properties take the match's values, as a system's do (SimulationCatalog.StateParameters)
        if (world.Catalog.StateParameters.TryGetValue(stateType, out var parameters))
            for (int i = 0; i < parameters.Count; i++) parameters[i].Property.SetValue(state, parameters[i].Value(world.MatchSettings));
        if (!ticking.TryGetValue(stateType, out bool ticks))
            ticking[stateType] = ticks = stateType.GetMethod(nameof(ComponentState.Tick), BindingFlags.Public | BindingFlags.Instance,
                [typeof(ComponentContext).MakeByRefType()])!.DeclaringType != typeof(ComponentState);
        return new ComponentInstance(holder, use, type, state, origin, ticks);
    }

    ComponentSet SetFor(ComponentHolder holder, out bool first)
    {
        first = false;
        if (Of(holder) is { } set) return set;
        first = true;
        set = new ComponentSet(holder);
        Index(set);
        return set;
    }

    bool Owned(string kind) => owners.ContainsKey(kind);

    void Index(ComponentSet set)
    {
        var holder = set.Holder;
        switch (holder.Kind)
        {
            case ComponentHolder.WorldKind:
                worldSet = set;
                break;
            case ComponentHolder.PlayerKind:
                while (players.Count <= holder.Id) players.Add(null);
                players[(int)holder.Id] = set;
                break;
            default:
                entities[holder.Id] = set;
                break;
        }
        if (Owned(holder.Kind)) return;
        int at = own.BinarySearch(set, ByHolder.Sets);
        own.Insert(at < 0 ? ~at : at, set);
    }

    void Unindex(ComponentSet set)
    {
        var holder = set.Holder;
        switch (holder.Kind)
        {
            case ComponentHolder.WorldKind:
                worldSet = null;
                break;
            case ComponentHolder.PlayerKind:
                players[(int)holder.Id] = null;
                break;
            default:
                entities.Remove(holder.Id);
                break;
        }
        if (Owned(holder.Kind)) return;
        int at = own.BinarySearch(set, ByHolder.Sets);
        if (at >= 0) own.RemoveAt(at);
    }

    // a set without components leaves the store
    void Forget(ComponentSet set)
    {
        Unindex(set);
        NotifyOwner(set.Holder, null);
    }

    void NotifyOwner(ComponentHolder holder, ComponentSet? set)
    {
        if (owners.TryGetValue(holder.Kind, out var owner)) owner.ComponentsChanged(holder, set);
    }

    // a component came: counted, in its name's table, announced
    void Added(ComponentInstance c)
    {
        List(c);
        if (!restoring) world.Emit(new ComponentAttached(c.Holder, c.Name));
    }

    void Removed(ComponentInstance c)
    {
        c.Live = false;
        Unlist(c);
    }

    void List(ComponentInstance c)
    {
        Count++;
        if (!byName.TryGetValue(c.Name, out var list)) byName[c.Name] = list = new();
        int at = list.BinarySearch(c, ByHolder.Instances);
        list.Insert(at < 0 ? ~at : at, c);
        if (c.Ticks && !Owned(c.Holder.Kind))
        {
            ownTicking++;
            tickOrder = null;
        }
    }

    void Unlist(ComponentInstance c)
    {
        Count--;
        if (byName.TryGetValue(c.Name, out var list))
        {
            int at = list.BinarySearch(c, ByHolder.Instances);
            if (at >= 0) list.RemoveAt(at);
        }
        if (c.Ticks && !Owned(c.Holder.Kind))
        {
            ownTicking--;
            tickOrder = null;
        }
    }

    sealed class ByHolder : IComparer<ComponentSet>, IComparer<ComponentInstance>
    {
        public static readonly IComparer<ComponentSet> Sets = new ByHolder();
        public static readonly IComparer<ComponentInstance> Instances = new ByHolder();
        public int Compare(ComponentSet? a, ComponentSet? b) => a!.Holder.CompareTo(b!.Holder);
        public int Compare(ComponentInstance? a, ComponentInstance? b) => a!.Holder.CompareTo(b!.Holder);
    }

    // ── the world's side: events, the tick, the save, the hashes ───────────────────────────────────────────────────────

    /// <summary>
    /// An event before its handlers run: an entity or a player that appeared gets its components.
    /// </summary>
    internal void BeforeHandlers(SimEvent e)
    {
        if (e is EntityAdded added)
        {
            if (!Owned(added.Kind.Name)) Sync(ComponentHolder.Entity(added.Kind, added.Id), added.Type?.Definition);
        }
        else if (e is PlayerAdded player) Sync(ComponentHolder.Player(player.Index), null);
    }

    /// <summary>
    /// An event after its handlers ran: an entity or a player that went takes its components along. An entity that only
    /// changes its type, is taken off to come back (<see cref="RemoveReason.Detached"/>, the map editor's undo) or is
    /// announced again (<see cref="RemoveReason.Reannounced"/>) keeps them.
    /// </summary>
    internal void AfterHandlers(SimEvent e)
    {
        if (Count == 0) return;
        if (e is EntityRemoved removed)
        {
            if (removed.Reason is not (RemoveReason.TypeChanged or RemoveReason.Detached or RemoveReason.Reannounced) && !Owned(removed.Kind.Name))
                Remove(ComponentHolder.Entity(removed.Kind, removed.Id));
        }
        else if (e is PlayerRemoved player) Remove(ComponentHolder.Player(player.Index));
    }

    /// <summary>
    /// The end of the world's build: the loaded components whose entity is not there are dropped with a warning, the
    /// build's events are followed as a tick's are (the map's or the save's entities and players get the components the
    /// save does not hold), and the world's own holder gets its own.
    /// </summary>
    internal void AfterBuild(List<SimEvent> events, List<string> warnings)
    {
        if (!Active) return;
        restoring = world.LoadedFromSave;
        try
        {
            foreach (var set in own.ToArray())
                if (set.Holder.IsEntity && !world.TryGet<IEntityView>(set.Holder.EntityId, out _))
                {
                    warnings.Add($"the saved components of {set.Holder} have no entity in the world: dropped");
                    Remove(set.Holder);
                }
            int count = events.Count;   // the events the store emits meanwhile are not followed again
            for (int i = 0; i < count; i++)
            {
                BeforeHandlers(events[i]);
                AfterHandlers(events[i]);
            }
            Sync(ComponentHolder.World, null);
        }
        finally { restoring = false; }
    }

    /// <summary>
    /// One tick of the states no system owns, in the holders' order; false when there is none that ticks.
    /// </summary>
    internal bool Tick()
    {
        if (ownTicking == 0) return false;
        var order = tickOrder ??= TickOrder();
        foreach (var c in order)
            if (c.Live) c.State.Tick(c.Context(world));
        return true;
    }

    ComponentInstance[] TickOrder()
    {
        var order = new ComponentInstance[ownTicking];
        int n = 0;
        foreach (var set in own)
            foreach (var c in set)
                if (c.Ticks) order[n++] = c;
        return order;
    }

    /// <summary>
    /// Whether the store has components no system owns: only then its section, its part of the checksum and of the state
    /// hash are written.
    /// </summary>
    internal bool HasOwn => own.Count > 0;

    /// <summary>
    /// The section <c>Components</c> v0: the count of holders, then per holder in their order its kind, its id and its count
    /// of components, and per component in the set's order its name and the state's own block (what
    /// <see cref="ComponentState.Save"/> writes, its length first, so a load that does not know the component skips it).
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Components", 0);
        w.Count(own.Count);
        foreach (var set in own)
        {
            w.String(set.Holder.Kind);
            w.Int64(set.Holder.Id);
            w.Count(set.Count);
            foreach (var c in set)
            {
                w.String(c.Name);
                w.Block(c.State.Save);
            }
        }
    }

    /// <summary>
    /// Reads <see cref="Save"/>'s section: each state into one its type makes for the holder. A component whose type this
    /// mod set does not register is skipped with a warning; so are the components of an entity that is not in the world.
    /// </summary>
    internal void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Components", 0);
        // the kind (4), the id (8), the count (4)
        for (int n = r.Count(16); n > 0; n--)
        {
            var holder = new ComponentHolder(r.String(), r.Int64());
            Def? definition = null;
            bool there = true;
            if (holder.IsEntity)
            {
                there = world.TryGet<IEntityView>(holder.EntityId, out var view);
                if (there) definition = view.Type?.Definition;
                else load.Warn($"the saved components of {holder} have no entity in the world: skipped");
            }
            // the name (4), the block's length (4)
            for (int k = r.Count(8); k > 0; k--)
            {
                string name = r.String();
                var block = r.Block();
                if (!there) continue;
                if (Restore(holder, definition, name) is not { } c)
                {
                    load.Warn($"{holder} had the component {name}, which no mod of this set registers: skipped");
                    continue;
                }
                c.State.Load(block, load);
                block.ExpectEnd($"the component {name} of {holder}");
            }
        }
    }

    /// <summary>
    /// The components no system owns for the checksum (or, with <paramref name="state"/>, the state hash): per holder in
    /// their order its kind, id and count, per component its name and the state's part. Nothing while there is none.
    /// </summary>
    internal void Write(ChecksumWriter w, bool state)
    {
        foreach (var set in own)
        {
            w.String(set.Holder.Kind);
            w.Int64(set.Holder.Id);
            w.Int32(set.Count);
            foreach (var c in set)
            {
                w.String(c.Name);
                if (state) c.State.WriteState(w);
                else c.State.WriteChecksum(w);
            }
        }
    }

    // ── the presentation's read ────────────────────────────────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public IReadOnlyList<ComponentSection> SectionsOf(EntityId entity) => Sections(Of(entity));

    /// <inheritdoc/>
    public IReadOnlyList<ComponentSection> SectionsOf(ComponentHolder holder) => Sections(Of(holder));

    /// <inheritdoc/>
    public TView? StateOf<TView>(EntityId entity, string? component = null) where TView : class => View<TView>(Of(entity), component);

    /// <inheritdoc/>
    public TView? StateOf<TView>(ComponentHolder holder, string? component = null) where TView : class => View<TView>(Of(holder), component);

    IReadOnlyList<ComponentSection> Sections(ComponentSet? set)
    {
        if (set is null) return Array.Empty<ComponentSection>();
        List<ComponentSection>? sections = null;
        foreach (var c in set)
        {
            var context = c.Context(world);
            var rows = new List<ComponentRow>();
            string title;
            // a section written as data takes the place of the one the state describes
            if (world.Registry is { } registry && ComponentSections.Of(registry, c.Name) is { } written)
            {
                ComponentSections.Describe(written, c.State, context, rows);
                title = ComponentSections.TitleOf(written, c.State, context);
            }
            else if (c.State is IInspectable inspectable)
            {
                inspectable.Describe(context, rows);
                title = inspectable.Title;
            }
            else continue;
            (sections ??= new()).Add(new ComponentSection(c.Name, title, rows));
        }
        return (IReadOnlyList<ComponentSection>?)sections ?? Array.Empty<ComponentSection>();
    }

    TView? View<TView>(ComponentSet? set, string? component) where TView : class
    {
        if (typeof(ComponentState).IsAssignableFrom(typeof(TView)))
            throw new ArgumentException($"{typeof(TView).Name} is a component state; ask for a snapshot type of its own");
        if (set is null) return null;
        foreach (var c in set)
            if ((component is null || c.Name == component) && c.State is IComponentStateView<TView> view)
                return view.View(c.Context(world));
        return null;
    }
}
