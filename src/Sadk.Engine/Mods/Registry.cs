using System.Collections.Concurrent;

namespace Sadk.Engine.Mods;

/// <summary>
/// How a registry orders entries of the same <see cref="RegistryEntry{T}.Order"/>.
/// </summary>
[ModApi(Since = "0.4")]
public enum RegistryTie
{
    /// <summary>
    /// By name (ordinal): the order is the same whatever order the mods loaded in.
    /// </summary>
    Name,

    /// <summary>
    /// In the order the names were first registered (a later registration of a name keeps the name's place).
    /// </summary>
    Registration,
}

/// <summary>
/// The name and entry type of a registry (docs/remake/mods.md §14.5): what a registration names to say where it goes, and
/// what a reader asks a scope for (<see cref="RegistrySet.Get{T}"/>). The owner of a vocabulary declares one key per registry
/// as a static field (<c>HudWidgets.Registry</c>); a mod declares its own under its id. Two keys of the same name are the
/// same registry.
/// <code><![CDATA[
/// public static readonly RegistryKey<Func<Thing>> Registry = new("mymod.things");
/// ]]></code>
/// </summary>
/// <typeparam name="T">the entry type</typeparam>
[ModApi(Since = "0.4")]
public sealed class RegistryKey<T>
{
    /// <summary>
    /// The registry's name: the owner's id and a word (<c>core.game.hudWidgets</c>).
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// How entries of the same order are listed.
    /// </summary>
    public RegistryTie Tie { get; }

    /// <summary>
    /// How entry names compare (ordinal by default).
    /// </summary>
    public StringComparer Comparer { get; }

    /// <summary>
    /// The order of an entry registered without one (0 unless the registry says otherwise: core.game's match parts run
    /// before the mods' this way).
    /// </summary>
    public int DefaultOrder { get; init; }

    public RegistryKey(string name, RegistryTie tie = RegistryTie.Name, StringComparer? comparer = null)
    {
        Name = name;
        Tie = tie;
        Comparer = comparer ?? StringComparer.Ordinal;
    }

    /// <summary>
    /// The registry of this key in the current scope (<see cref="RegistrySet.Current"/>): what code without a scope at hand reads.
    /// </summary>
    public Registry<T> Current => RegistrySet.Current.Get(this);

    public override string ToString() => Name;
}

/// <summary>
/// An entry of a <see cref="Registry{T}"/> in effect: its name, its value (the latest registration of the name still standing,
/// with the wrappers over it applied), the mod that registered it, its order and its place among the registrations.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record RegistryEntry<T>(string Name, T Value, string Owner, int Order, long Sequence)
{
    /// <summary>
    /// The name of the entry this one is listed right after, whatever its order; null for none.
    /// </summary>
    public string? After { get; init; }

    /// <summary>
    /// The name of the entry this one is listed right before, whatever its order; null for none.
    /// </summary>
    public string? Before { get; init; }
}

/// <summary>
/// An open registry of entries by name (docs/remake/mods.md §14.5): the one shape of every presentation registry. Every
/// registration has an owner (the id of the mod that made it) and belongs to the scope the registry is part of
/// (<see cref="RegistrySet"/>): unloading a mod takes its registrations away (<see cref="RemoveOwner"/>) and the end of the
/// scope takes all of them, so nobody has to keep a handle.
/// <para>
/// A registration of a name stacks on the ones before it: the latest one still standing is the name's entry, and taking a
/// registration away gives back exactly what it covered. <see cref="Wrap"/> registers a function over the entry of a name
/// instead of a value: it gets the value below it and returns the entry's value, so a mod changes an entry without replacing
/// it. A registry of a nested scope shows the entries of the scope around it, with its own registrations over them.
/// </para>
/// <para>
/// Reads take an immutable snapshot without a lock, from any thread; a registration builds the next snapshot.
/// </para>
/// </summary>
/// <typeparam name="T">the entry type</typeparam>
[ModApi(Since = "0.4")]
public sealed class Registry<T>
{
    static long sequence;

    readonly object gate = new();
    readonly List<Registration> registrations = new();
    readonly Registry<T>? parent;
    volatile Snapshot? snapshot;

    sealed class Registration(Registry<T> registry) : IDisposable
    {
        public required string Name;
        public required string Owner;
        public int Order;
        public string? After, Before;
        public long Sequence;
        public T Value = default!;
        public Func<T, T>? Wrapper;

        public void Dispose() => registry.Remove(this);
    }

    sealed class Snapshot(Snapshot? below, RegistryEntry<T>[] entries, Dictionary<string, RegistryEntry<T>> byName)
    {
        public readonly Snapshot? Below = below;
        public readonly RegistryEntry<T>[] Entries = entries;
        public readonly Dictionary<string, RegistryEntry<T>> ByName = byName;
    }

    /// <summary>
    /// The registry's key: its name and how it lists and compares.
    /// </summary>
    public RegistryKey<T> Key { get; }

    /// <summary>
    /// A registry of a key; with <paramref name="parent"/> it shows that registry's entries under its own.
    /// </summary>
    public Registry(RegistryKey<T> key, Registry<T>? parent = null)
    {
        Key = key;
        this.parent = parent;
        if (parent is not null) parent.Changed += ParentChanged;
    }

    /// <summary>
    /// The entries changed (a registration came or went, here or in the scope around); raised on the thread that made the change.
    /// </summary>
    public event Action? Changed;

    void ParentChanged() => Changed?.Invoke();

    /// <summary>
    /// Registers <paramref name="value"/> under <paramref name="name"/> for the mod <paramref name="owner"/>, over any earlier
    /// registration of the name. The result takes exactly this registration away again (more than once does nothing); a mod
    /// need not keep it, since its registrations go with it.
    /// </summary>
    /// <param name="name">the entry's name; a mod's own start with its id</param>
    /// <param name="value">the entry</param>
    /// <param name="owner">the id of the mod that registers</param>
    /// <param name="order">the entry's order in <see cref="Entries"/> (lower first); null: the key's
    /// <see cref="RegistryKey{T}.DefaultOrder"/></param>
    /// <param name="after">the name of an entry to be listed right after, or null</param>
    /// <param name="before">the name of an entry to be listed right before, or null</param>
    public IDisposable Register(string name, T value, string owner, int? order = null, string? after = null, string? before = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(owner);
        return Add(new Registration(this) { Name = name, Owner = owner, Order = order ?? Key.DefaultOrder, After = after, Before = before, Value = value });
    }

    /// <summary>
    /// Registers a wrapper of the entry of <paramref name="name"/> for the mod <paramref name="owner"/>: whenever the name has
    /// an entry, <paramref name="wrap"/> gets its value (the registration below, with the wrappers registered before this one
    /// applied) and returns the value in effect. A wrapper of a name nobody registers does nothing until somebody does. The
    /// entry keeps the owner and order of the registration below.
    /// </summary>
    public IDisposable Wrap(string name, Func<T, T> wrap, string owner)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(wrap);
        ArgumentNullException.ThrowIfNull(owner);
        return Add(new Registration(this) { Name = name, Owner = owner, Wrapper = wrap });
    }

    Registration Add(Registration r)
    {
        lock (gate)
        {
            r.Sequence = Interlocked.Increment(ref sequence);
            registrations.Add(r);
            snapshot = null;
        }
        Changed?.Invoke();
        return r;
    }

    void Remove(Registration r)
    {
        lock (gate)
        {
            if (!registrations.Remove(r)) return;
            snapshot = null;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Takes away every registration of a mod made in this scope; the number taken.
    /// </summary>
    public int RemoveOwner(string owner)
    {
        int removed;
        lock (gate)
        {
            removed = registrations.RemoveAll(r => r.Owner == owner);
            if (removed > 0) snapshot = null;
        }
        if (removed > 0) Changed?.Invoke();
        return removed;
    }

    /// <summary>
    /// Takes away every registration made in this scope and lets go of the scope around it (the scope ends).
    /// </summary>
    public void Close()
    {
        if (parent is not null) parent.Changed -= ParentChanged;
        lock (gate)
        {
            registrations.Clear();
            snapshot = null;
        }
        Changed = null;
    }

    Snapshot Current()
    {
        var below = parent?.Current();
        var s = snapshot;
        if (s is not null && ReferenceEquals(s.Below, below)) return s;
        lock (gate)
        {
            s = snapshot;
            if (s is not null && ReferenceEquals(s.Below, below)) return s;
            return snapshot = Build(below);
        }
    }

    // the entries in effect: the scope around's, then per name the latest value registered here (else the one from around)
    // with the wrappers registered here over it, in registration order
    Snapshot Build(Snapshot? below)
    {
        var byName = new Dictionary<string, RegistryEntry<T>>(Key.Comparer);
        if (below is not null)
            foreach (var e in below.Entries) byName[e.Name] = e;
        var first = new Dictionary<string, long>(Key.Comparer);
        foreach (var r in registrations)
        {
            if (r.Wrapper is not null) continue;
            if (!first.TryGetValue(r.Name, out long at))
                first[r.Name] = at = below is not null && below.ByName.TryGetValue(r.Name, out var covered) ? covered.Sequence : r.Sequence;
            byName[r.Name] = new RegistryEntry<T>(r.Name, r.Value, r.Owner, r.Order, at) { After = r.After, Before = r.Before };
        }
        // a wrapper applies to the value standing when it was registered or later: a value registered after it is wrapped too
        foreach (var r in registrations)
            if (r.Wrapper is not null && byName.TryGetValue(r.Name, out var e))
                byName[r.Name] = e with { Value = r.Wrapper(e.Value) };
        var entries = byName.Values.ToList();
        entries.Sort(Key.Tie == RegistryTie.Name
            ? (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : Key.Comparer.Compare(a.Name, b.Name)
            : (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Sequence.CompareTo(b.Sequence));
        Anchor(entries);
        return new Snapshot(below, entries.ToArray(), byName);
    }

    // entries naming an anchor go right after or before it, in their sorted order; an anchor nobody registers leaves the
    // entry at its order
    void Anchor(List<RegistryEntry<T>> entries)
    {
        if (!entries.Exists(e => e.After is not null || e.Before is not null)) return;
        foreach (var e in entries.Where(e => e.After is not null || e.Before is not null).ToList())
        {
            string anchor = (e.After ?? e.Before)!;
            if (Key.Comparer.Equals(anchor, e.Name) || !entries.Exists(a => Key.Comparer.Equals(a.Name, anchor))) continue;
            entries.Remove(e);
            int at = entries.FindIndex(a => Key.Comparer.Equals(a.Name, anchor));
            if (e.After is not null)
            {
                // after the anchor and after the entries already placed after it
                at++;
                while (at < entries.Count && entries[at].After is { } other && Key.Comparer.Equals(other, anchor)) at++;
            }
            entries.Insert(at, e);
        }
    }

    /// <summary>
    /// The entries in effect, by order and then as the key says (<see cref="RegistryKey{T}.Tie"/>), entries with an anchor
    /// beside it. An immutable snapshot: a later registration does not change a list already taken.
    /// </summary>
    public IReadOnlyList<RegistryEntry<T>> Entries => Current().Entries;

    /// <summary>
    /// The entry of a name, or null.
    /// </summary>
    public RegistryEntry<T>? Find(string? name) => name is not null && Current().ByName.TryGetValue(name, out var e) ? e : null;

    /// <summary>
    /// The value of a name's entry.
    /// </summary>
    public bool TryGet(string name, out T value)
    {
        if (Current().ByName.TryGetValue(name, out var e))
        {
            value = e.Value;
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>
    /// Whether a name has an entry.
    /// </summary>
    public bool Contains(string name) => Current().ByName.ContainsKey(name);

    /// <summary>
    /// The names with an entry, in ordinal order.
    /// </summary>
    public IReadOnlyList<string> Names => Current().ByName.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>
    /// The entries as text, one line each in the order of <see cref="Entries"/>: <c>name owner order</c>.
    /// </summary>
    public IReadOnlyList<string> Dump() => Entries.Select(e => $"{e.Name} {e.Owner} {e.Order}").ToList();
}

/// <summary>
/// A scope of registries (docs/remake/mods.md §14.5): the registries of a loaded mod set, or of something that lives shorter
/// inside it (a match, an open map editor, a screen). A registry is found by its key (<see cref="Get{T}"/>) and made when first
/// asked for; a nested scope (<see cref="OpenScope"/>) shows everything of the scope around it and takes its own registrations
/// away when it is disposed. Unloading a mod set takes each of its mods' registrations away by owner
/// (<see cref="RemoveOwner"/>).
/// <para>
/// Code that has a scope at hand reads from it (a mod's <c>ModContext.Registries</c>, a match's, an editor's). Code that has
/// none reads <see cref="Current"/>: the innermost scope the host made active, which is the loaded mod set's, or the open
/// match's, editor's or screen's inside it.
/// </para>
/// <code><![CDATA[
/// // a mod's client OnLoad: the registration is the mod's, and goes with it
/// ctx.Register(HudWidgets.Registry, "mymod.btHello", () => new HelloButton(), order: 1000);
/// // a match part registering for this match only
/// c.Registries.Register(SelectionActions.Registry, "mymod.once", action, owner: "mymod");
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class RegistrySet : IDisposable
{
    static readonly RegistrySet processWide = new("process");
    static volatile RegistrySet? active;
    [ThreadStatic] static RegistrySet? used;

    readonly ConcurrentDictionary<string, object> registries = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, Action<string>> removers = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, Action> closers = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, Func<RegistrySet, IReadOnlyList<string>>> dumpers = new(StringComparer.Ordinal);

    /// <summary>
    /// What the scope is: <c>set</c> for a mod set's, <c>match</c>, <c>editor</c>, <c>screen</c> for the nested ones.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The scope around this one, or null.
    /// </summary>
    public RegistrySet? Parent { get; }

    /// <summary>
    /// The scope's services by interface (<see cref="ServiceContainer"/>): what its parts offer one another.
    /// </summary>
    public ServiceContainer Services { get; } = new();

    /// <summary>
    /// A scope with nothing around it: a mod set's.
    /// </summary>
    public RegistrySet(string name = "set") => Name = name;

    RegistrySet(string name, RegistrySet parent)
    {
        Name = name;
        Parent = parent;
    }

    /// <summary>
    /// A scope inside this one: it shows this scope's entries, takes registrations of its own over them and takes those away
    /// when it is disposed.
    /// </summary>
    public RegistrySet OpenScope(string name) => new(name, this);

    /// <summary>
    /// The scope's registry of a key, made at the first call.
    /// </summary>
    public Registry<T> Get<T>(RegistryKey<T> key)
    {
        if (registries.TryGetValue(key.Name, out var found)) return Typed(found, key);
        var made = registries.GetOrAdd(key.Name, _ => new Registry<T>(key, Parent?.Get(key)));
        var registry = Typed(made, key);
        removers.TryAdd(key.Name, owner => registry.RemoveOwner(owner));
        closers.TryAdd(key.Name, registry.Close);
        dumpers.TryAdd(key.Name, scope => scope.Get(key).Dump());
        return registry;
    }

    static Registry<T> Typed<T>(object registry, RegistryKey<T> key) =>
        registry as Registry<T> ?? throw new InvalidOperationException(
            $"the registry {key.Name} holds {registry.GetType().GetGenericArguments()[0].FullName}, not {typeof(T).FullName}: two keys of one name with different entry types");

    /// <summary>
    /// Registers an entry in this scope's registry of <paramref name="key"/> (<see cref="Registry{T}.Register"/>).
    /// </summary>
    public IDisposable Register<T>(RegistryKey<T> key, string name, T value, string owner, int? order = null, string? after = null, string? before = null) =>
        Get(key).Register(name, value, owner, order, after, before);

    /// <summary>
    /// Registers a wrapper of an entry in this scope's registry of <paramref name="key"/> (<see cref="Registry{T}.Wrap"/>).
    /// </summary>
    public IDisposable Wrap<T>(RegistryKey<T> key, string name, Func<T, T> wrap, string owner) => Get(key).Wrap(name, wrap, owner);

    /// <summary>
    /// This scope with an owner for what is registered through the result.
    /// </summary>
    public Registrar For(string owner) => new(this, owner);

    /// <summary>
    /// Takes away every registration a mod made in this scope, in all its registries.
    /// </summary>
    public void RemoveOwner(string owner)
    {
        foreach (var remove in removers.Values) remove(owner);
    }

    /// <summary>
    /// Every registry of the scope (its own and those of the scopes around it) that has entries, as text: per registry (by name) a line <c>[name]</c> and its entries'
    /// lines (<see cref="Registry{T}.Dump"/>).
    /// </summary>
    public IReadOnlyList<string> Dump()
    {
        var all = new SortedDictionary<string, Func<RegistrySet, IReadOnlyList<string>>>(StringComparer.Ordinal);
        for (var scope = this; scope is not null; scope = scope.Parent)
            foreach (var (name, dump) in scope.dumpers) all.TryAdd(name, dump);
        var lines = new List<string>();
        foreach (var (name, dump) in all)
        {
            var entries = dump(this);
            if (entries.Count == 0) continue;
            lines.Add($"[{name}]");
            lines.AddRange(entries);
        }
        return lines;
    }

    /// <summary>
    /// Ends the scope: its registrations and services go, and it is no longer the active scope.
    /// </summary>
    public void Dispose()
    {
        lock (activations)
        {
            if (activations.RemoveAll(a => ReferenceEquals(a[0], this)) > 0)
                active = activations.Count > 0 ? (RegistrySet)activations[^1][0] : null;
        }
        foreach (var close in closers.Values) close();
        registries.Clear();
        removers.Clear();
        closers.Clear();
        dumpers.Clear();
        Services.Clear();
    }

    /// <summary>
    /// The scope that code without one at hand reads: the one in use on this thread (<see cref="Use"/>), else the one the
    /// host made active (<see cref="Activate"/>), else a scope of the process that a run without mods registers into (tools,
    /// tests).
    /// </summary>
    public static RegistrySet Current => used ?? active ?? processWide;

    /// <summary>
    /// The scope of the process that is current while no other is: what a run without a mod set registers into (tools, tests).
    /// </summary>
    public static RegistrySet Default => processWide;

    /// <summary>
    /// Makes a scope the active one for every thread (the host: when a mod set is loaded, a match or an editor opens); the
    /// result makes the scope active that was before.
    /// </summary>
    public static IDisposable Activate(RegistrySet scope)
    {
        var entry = new object[] { scope };
        lock (activations)
        {
            activations.Add(entry);
            active = scope;
        }
        return new Restore(() =>
        {
            lock (activations)
            {
                activations.Remove(entry);
                active = activations.Count > 0 ? (RegistrySet)activations[^1][0] : null;
            }
        });
    }

    // the scopes made active and not yet taken back, the latest last (one taken back out of turn leaves the latest active)
    static readonly List<object[]> activations = new();

    /// <summary>
    /// Makes a scope the current one for the calling thread only, until the result is disposed: a test's own registries, a
    /// tool that reads a set that is not the active one.
    /// </summary>
    public static IDisposable Use(RegistrySet scope)
    {
        var before = used;
        used = scope;
        return new Restore(() => used = before);
    }

    sealed class Restore(Action undo) : IDisposable
    {
        Action? undo = undo;

        public void Dispose() => Interlocked.Exchange(ref undo, null)?.Invoke();
    }
}

/// <summary>
/// A scope of registries with the owner of what is registered in it: what a helper that registers several entries takes, a
/// mod's (<c>ModContext.Registrar</c>) or a scope's with an owner named (<see cref="RegistrySet.For"/>).
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct Registrar(RegistrySet Scope, string Owner)
{
    /// <summary>
    /// Registers an entry for the owner (<see cref="Registry{T}.Register"/>).
    /// </summary>
    public IDisposable Register<T>(RegistryKey<T> key, string name, T value, int? order = null, string? after = null, string? before = null) =>
        Scope.Register(key, name, value, Owner, order, after, before);

    /// <summary>
    /// Registers a wrapper of an entry for the owner (<see cref="Registry{T}.Wrap"/>).
    /// </summary>
    public IDisposable Wrap<T>(RegistryKey<T> key, string name, Func<T, T> wrap) => Scope.Wrap(key, name, wrap, Owner);
}

/// <summary>
/// Declares a class as an entry of a registry (docs/remake/mods.md §14.5): the base of the attributes a registry's owner
/// offers for the entries that are classes (<c>[HudWidget("miniMap", Order = 200)]</c>, <c>[MapLayer("mymod.grid", Order = 500)]</c>).
/// When a mod set is loaded, every class of a mod's client code that carries one is registered for the mod in the set's
/// scope, after the mods' <c>OnLoad</c>; the registration goes with the mod.
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public abstract class RegistryEntryAttribute : Attribute
{
    /// <summary>
    /// The entry's order in its registry (lower first).
    /// </summary>
    public int Order { get; set; }

    /// <summary>
    /// Registers the class in <paramref name="scope"/> for the mod <paramref name="owner"/>; <paramref name="create"/> makes
    /// an object of it (with the constructor parameters a mod's classes may ask for: its context, its entry point).
    /// </summary>
    public abstract void Register(RegistrySet scope, Type type, string owner, Func<object> create);

    /// <summary>
    /// Registers every class of the assemblies that carries such an attribute, in the order of the classes' full names.
    /// </summary>
    /// <returns>the problems: a class that could not be registered</returns>
    public static IReadOnlyList<string> RegisterAll(RegistrySet scope, IEnumerable<System.Reflection.Assembly> assemblies, string owner,
                                                    Func<Type, object> create)
    {
        var problems = new List<string>();
        foreach (var assembly in assemblies)
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types.Where(t => t is not null).ToArray()!; }
            foreach (var type in types.Where(t => t.IsClass && !t.IsAbstract).OrderBy(t => t.FullName, StringComparer.Ordinal))
                foreach (var attribute in type.GetCustomAttributes(typeof(RegistryEntryAttribute), false).Cast<RegistryEntryAttribute>())
                {
                    try { attribute.Register(scope, type, owner, () => create(type)); }
                    catch (Exception e) { problems.Add($"{type.FullName}: [{attribute.GetType().Name}]: {e.Message}"); }
                }
        }
        return problems;
    }
}

/// <summary>
/// The services of a scope by interface (docs/remake/mods.md §14.5): what the parts of a renderer, a HUD or a match offer one
/// another. A part asks for the interface, never for the class behind it, so a mod replaces or wraps one service without the
/// parts that use it noticing. The latest offer of an interface still standing is its service.
/// <code><![CDATA[
/// services.Provide<IFogOfWar>(this);                  // a part offers
/// fog = services.Get<IFogOfWar>();                    // another asks, once
/// services.Wrap<IFogOfWar>(fog => new RevealAll(fog)) // a mod wraps or replaces the one in place
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public class ServiceContainer
{
    // per interface, the services offered in order: the last one still offered is the interface's service
    readonly Dictionary<Type, List<Offer>> offered = new();

    sealed class Offer(ServiceContainer owner, Type type, object service) : IDisposable
    {
        public readonly Type Type = type;
        public readonly object Service = service;

        public void Dispose() => owner.Withdraw(this);
    }

    /// <summary>
    /// The service of an interface: the latest offer still standing, or null when nothing offers it.
    /// </summary>
    public T? Get<T>() where T : class
    {
        lock (offered) return offered.TryGetValue(typeof(T), out var offers) ? (T)offers[^1].Service : null;
    }

    /// <summary>
    /// The service of a type, as <see cref="Get{T}"/>: what constructor injection asks for a parameter of that type.
    /// </summary>
    public object? Get(Type service)
    {
        lock (offered) return offered.TryGetValue(service, out var offers) ? offers[^1].Service : null;
    }

    /// <summary>
    /// Offers <paramref name="service"/> as the scope's <typeparamref name="T"/>, over any earlier offer. Disposing the
    /// result withdraws exactly this offer, so the one it covered is the service again; the scope withdraws every offer
    /// when it ends.
    /// </summary>
    public IDisposable Provide<T>(T service) where T : class
    {
        ArgumentNullException.ThrowIfNull(service);
        var offer = new Offer(this, typeof(T), service);
        lock (offered)
        {
            if (!offered.TryGetValue(typeof(T), out var offers)) offered[typeof(T)] = offers = new List<Offer>();
            offers.Add(offer);
        }
        return offer;
    }

    /// <summary>
    /// Wraps or replaces the service of <typeparamref name="T"/>: <paramref name="create"/> gets the one in place (null when
    /// none is) and returns the scope's service, or null to leave the one in place. Null when nothing was offered.
    /// </summary>
    public IDisposable? Wrap<T>(Func<T?, T?> create) where T : class =>
        create(Get<T>()) is { } service ? Provide(service) : null;

    void Withdraw(Offer offer)
    {
        lock (offered)
            if (offered.TryGetValue(offer.Type, out var offers) && offers.Remove(offer) && offers.Count == 0) offered.Remove(offer.Type);
    }

    /// <summary>
    /// The interfaces offered, with the type of the object that serves each, by interface name.
    /// </summary>
    public IReadOnlyList<(Type Service, Type By)> Offered
    {
        get
        {
            lock (offered)
                return offered.OrderBy(p => p.Key.FullName, StringComparer.Ordinal).Select(p => (p.Key, p.Value[^1].Service.GetType())).ToList();
        }
    }

    /// <summary>
    /// Withdraws every offer (the scope ends).
    /// </summary>
    public void Clear()
    {
        lock (offered) offered.Clear();
    }
}

/// <summary>
/// A service a mod puts over a kind of scope's own (docs/remake/mods.md §14.5): an entry of that kind's service registry
/// (<c>MapServices.Registry</c>, <c>HudServices.Registry</c>, <c>MatchServices.Registry</c>). Every time a scope of the kind is
/// built, after its own parts offered their services, each entry is asked in registration order for its service and handed
/// the one in place to wrap or replace.
/// <code><![CDATA[
/// ctx.Register(MapServices.Registry, "mymod.revealAll", ScopeService<MapRenderer>.Of<IFogOfWar>((renderer, fog) => new RevealAll(fog)));
/// ]]></code>
/// </summary>
/// <typeparam name="TScope">what the services belong to: a renderer, a HUD frame, a match's context</typeparam>
[ModApi(Since = "0.4")]
public sealed class ScopeService<TScope>
{
    readonly Action<TScope, ServiceContainer> apply;

    /// <summary>
    /// The interface the entry serves.
    /// </summary>
    public Type Service { get; }

    ScopeService(Type service, Action<TScope, ServiceContainer> apply)
    {
        Service = service;
        this.apply = apply;
    }

    /// <summary>
    /// A service of <typeparamref name="T"/>: <paramref name="create"/> gets the scope and the service in place (null when none
    /// is) and returns the scope's service, or null to leave the one in place.
    /// </summary>
    public static ScopeService<TScope> Of<T>(Func<TScope, T?, T?> create) where T : class =>
        new(typeof(T), (scope, services) => services.Wrap<T>(below => create(scope, below)));

    /// <summary>
    /// Puts the entry's service over the one in place.
    /// </summary>
    public void Apply(TScope scope, ServiceContainer services) => apply(scope, services);

    /// <summary>
    /// Puts every entry of a registry over the services a scope's parts offered, in the registry's order.
    /// </summary>
    public static void ApplyAll(Registry<ScopeService<TScope>> registry, TScope scope, ServiceContainer services)
    {
        foreach (var e in registry.Entries) e.Value.Apply(scope, services);
    }
}
