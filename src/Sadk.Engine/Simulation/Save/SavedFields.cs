using System.Collections;
using System.Runtime.CompilerServices;
using System.Reflection;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Marks a field or property of a mod's state the engine saves, loads and checksums (<see cref="SavedFields"/>): of a system
/// (<see cref="SimSystem"/>; it then has a section in the save's extension part without implementing
/// <see cref="ISaveSection"/>), of a component's state (<see cref="SavedComponentState"/>), or of a class a saved member
/// holds. <see cref="Name"/> keeps a save readable when the member is renamed.
/// <code><![CDATA[
/// [SimSystem("mymod.bakery")]
/// public sealed class Bakery : SimSystem
/// {
///     [Saved] public int Loaves;                                    // saved, loaded and in the lockstep checksum
///     [Saved] public Dictionary<EntityId, int> OvenHeat = new();    // written in key order
/// }
/// ]]></code>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, Inherited = true)]
public sealed class SavedAttribute : Attribute
{
    /// <summary>
    /// The member's name in the save (its own name by default).
    /// </summary>
    public string? Name { get; init; }
}

/// <summary>
/// The engine's saving of <see cref="SavedAttribute"/> members (docs/remake/mods.md §14.4, round 2): the members of an object
/// in the ordinal order of their names, each as its name and a length-prefixed block, so a save of an older version of the
/// mod still loads (a member the save lacks keeps the value the object was made with, one the object lacks is skipped with
/// a warning). The checksum takes the same bytes, so what is saved is what lockstep compares.
/// <para>
/// The values a member may hold: <c>bool</c>, the integer types, <c>float</c>, <c>double</c>, <c>string</c>, enums,
/// <see cref="EntityId"/>, <see cref="MapPos"/>, a <see cref="RegistryEntry"/> (by kind and key), a class with saved members
/// of its own and a constructor without parameters, and lists, arrays, sets and dictionaries of them (sets and dictionaries
/// in the order of their keys, so two machines write the same bytes). Anything else is refused when the type is first used.
/// </para>
/// </summary>
[ModApi]
public static class SavedFields
{
    sealed record Member(string Name, Type Type, Func<object, object?> Get, Action<object, object?> Set);

    // weak by type, so a mod's types (and its assembly) unload with it
    static readonly ConditionalWeakTable<Type, Member[]> members = new();

    /// <summary>
    /// Whether instances of the type have saved members.
    /// </summary>
    public static bool Has(Type type) => MembersOf(type).Length > 0;

    static Member[] MembersOf(Type type) => members.GetValue(type, t =>
    {
        var list = new List<Member>();
        for (var c = t; c is not null && c != typeof(object); c = c.BaseType)
            foreach (var m in c.GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (m.GetCustomAttribute<SavedAttribute>(true) is not { } a) continue;
                switch (m)
                {
                    case FieldInfo f when !f.IsInitOnly:
                        Check(f.FieldType, $"{t.FullName}.{f.Name}");
                        list.Add(new Member(a.Name ?? f.Name, f.FieldType, f.GetValue, f.SetValue));
                        break;
                    case PropertyInfo p when p.CanRead && p.CanWrite:
                        Check(p.PropertyType, $"{t.FullName}.{p.Name}");
                        list.Add(new Member(a.Name ?? p.Name, p.PropertyType, p.GetValue, p.SetValue));
                        break;
                    default:
                        throw new InvalidOperationException($"{t.FullName}.{m.Name}: a [Saved] member must be a writable field or property");
                }
            }
        var sorted = list.OrderBy(m => m.Name, StringComparer.Ordinal).ToArray();
        for (int i = 1; i < sorted.Length; i++)
            if (sorted[i].Name == sorted[i - 1].Name) throw new InvalidOperationException($"{t.FullName}: two [Saved] members named {sorted[i].Name}");
        return sorted;
    });

    /// <summary>
    /// Writes the object's saved members.
    /// </summary>
    public static void Save(object o, SaveWriter w)
    {
        var all = MembersOf(o.GetType());
        w.Count(all.Length);
        foreach (var m in all)
        {
            w.String(m.Name);
            w.Block(b => Write(b, m.Type, m.Get(o)));
        }
    }

    /// <summary>
    /// Reads what <see cref="Save"/> wrote into the object; problems go to <paramref name="load"/>'s warnings.
    /// </summary>
    public static void Load(object o, SaveReader r, SaveLoad? load)
    {
        var all = MembersOf(o.GetType()).ToDictionary(m => m.Name, StringComparer.Ordinal);
        int n = r.Count();
        for (int i = 0; i < n; i++)
        {
            string name = r.String();
            var block = r.Block();
            if (!all.TryGetValue(name, out var m))
            {
                load?.Warn($"{o.GetType().FullName}: the save's member {name} is not saved by this version: skipped");
                continue;
            }
            try
            {
                m.Set(o, Read(block, m.Type));
                block.ExpectEnd($"the saved member {o.GetType().FullName}.{name}");
            }
            catch (Exception e) when (e is SaveFormatException or InvalidCastException or FormatException)
            {
                load?.Warn($"{o.GetType().FullName}: the save's member {name} does not read as {m.Type.Name}: {e.Message}");
            }
        }
    }

    /// <summary>
    /// The object's saved members in the checksum: the bytes <see cref="Save"/> writes.
    /// </summary>
    public static void WriteChecksum(object o, ChecksumWriter c)
    {
        var w = new SaveWriter(0x100);
        Save(o, w);
        c.Bytes(w.ToArray());
    }

    // ── the values ────────────────────────────────────────────────────────────────────────────────────────────────────

    static void Check(Type t, string where)
    {
        if (Scalar(t) || t == typeof(RegistryEntry)) return;
        if (t.IsArray) { Check(t.GetElementType()!, where); return; }
        if (Generic(t, typeof(List<>), out var a) || Generic(t, typeof(HashSet<>), out a)) { Check(a[0], where); return; }
        if (Generic(t, typeof(Dictionary<,>), out a)) { Check(a[0], where); Check(a[1], where); return; }
        if (t.IsClass && t.GetConstructor(Type.EmptyTypes) is not null && MembersOf(t).Length > 0) return;
        throw new InvalidOperationException($"{where}: [Saved] cannot hold a {t.Name}");
    }

    static bool Scalar(Type t) =>
        t.IsEnum || t == typeof(bool) || t == typeof(byte) || t == typeof(sbyte) || t == typeof(short) || t == typeof(ushort)
        || t == typeof(int) || t == typeof(uint) || t == typeof(long) || t == typeof(ulong) || t == typeof(float) || t == typeof(double)
        || t == typeof(string) || t == typeof(EntityId) || t == typeof(MapPos);

    static bool Generic(Type t, Type definition, out Type[] arguments)
    {
        arguments = t.IsGenericType && t.GetGenericTypeDefinition() == definition ? t.GetGenericArguments() : Type.EmptyTypes;
        return arguments.Length > 0;
    }

    static void Write(SaveWriter w, Type t, object? v)
    {
        if (t.IsEnum) { w.Int64(Convert.ToInt64(v)); return; }
        switch (v)
        {
            case bool b: w.Bool(b); return;
            case byte b: w.Byte(b); return;
            case sbyte b: w.SByte(b); return;
            case short s: w.Int16(s); return;
            case ushort s: w.UInt16(s); return;
            case int i: w.Int32(i); return;
            case uint i: w.UInt32(i); return;
            case long l: w.Int64(l); return;
            case ulong l: w.UInt64(l); return;
            case float f: w.Single(f); return;
            case double d: w.Double(d); return;
            case EntityId id: w.Int64(id.Value); return;
            case MapPos p: w.Int32(p.X); w.Int32(p.Y); return;
        }
        if (t == typeof(string)) { w.Bool(v is not null); if (v is string s) w.String(s); return; }
        if (t == typeof(RegistryEntry))
        {
            w.Bool(v is not null);
            if (v is RegistryEntry e) { w.String(e.Kind.Name); w.String(e.Key); }
            return;
        }
        w.Bool(v is not null);
        if (v is null) return;
        if (t.IsArray || Generic(t, typeof(List<>), out _))
        {
            var element = t.IsArray ? t.GetElementType()! : t.GetGenericArguments()[0];
            var list = (IList)v;
            w.Count(list.Count);
            foreach (var x in list) Write(w, element, x);
            return;
        }
        if (Generic(t, typeof(HashSet<>), out var set))
        {
            var items = ((IEnumerable)v).Cast<object>().OrderBy(x => x, KeyOrder.Instance).ToList();
            w.Count(items.Count);
            foreach (var x in items) Write(w, set[0], x);
            return;
        }
        if (Generic(t, typeof(Dictionary<,>), out var kv))
        {
            var d = (IDictionary)v;
            var keys = d.Keys.Cast<object>().OrderBy(x => x, KeyOrder.Instance).ToList();
            w.Count(keys.Count);
            foreach (var k in keys)
            {
                Write(w, kv[0], k);
                Write(w, kv[1], d[k]);
            }
            return;
        }
        Save(v, w);
    }

    static object? Read(SaveReader r, Type t)
    {
        if (t.IsEnum) return Enum.ToObject(t, r.Int64());
        if (t == typeof(bool)) return r.Bool();
        if (t == typeof(byte)) return r.Byte();
        if (t == typeof(sbyte)) return r.SByte();
        if (t == typeof(short)) return r.Int16();
        if (t == typeof(ushort)) return r.UInt16();
        if (t == typeof(int)) return r.Int32();
        if (t == typeof(uint)) return r.UInt32();
        if (t == typeof(long)) return r.Int64();
        if (t == typeof(ulong)) return r.UInt64();
        if (t == typeof(float)) return r.Single();
        if (t == typeof(double)) return r.Double();
        if (t == typeof(EntityId)) return new EntityId(r.Int64());
        if (t == typeof(MapPos)) return new MapPos(r.Int32(), r.Int32());
        if (!r.Bool()) return null;
        if (t == typeof(string)) return r.String();
        if (t == typeof(RegistryEntry))
        {
            string kind = r.String(), key = r.String();
            var registry = r.Registry ?? throw r.Fail("a registry entry, but the reader has no registry");
            return registry.TryGet(kind, key, out var e) ? e : throw r.Fail($"the {kind} '{key}' is not in the registry");
        }
        if (t.IsArray)
        {
            var element = t.GetElementType()!;
            int n = r.Count();
            var a = Array.CreateInstance(element, n);
            for (int i = 0; i < n; i++) a.SetValue(Read(r, element), i);
            return a;
        }
        if (Generic(t, typeof(List<>), out var la) || Generic(t, typeof(HashSet<>), out la))
        {
            var collection = Activator.CreateInstance(t)!;
            var add = t.GetMethod("Add")!;
            int n = r.Count();
            for (int i = 0; i < n; i++) add.Invoke(collection, new[] { Read(r, la[0]) });
            return collection;
        }
        if (Generic(t, typeof(Dictionary<,>), out var kv))
        {
            var d = (IDictionary)Activator.CreateInstance(t)!;
            int n = r.Count();
            for (int i = 0; i < n; i++)
            {
                var k = Read(r, kv[0])!;
                d[k] = Read(r, kv[1]);
            }
            return d;
        }
        var o = Activator.CreateInstance(t)!;
        Load(o, r, null);
        return o;
    }

    // the order of keys: numbers by value, strings ordinally, entity ids and cells by their values, entries by kind and key
    sealed class KeyOrder : IComparer<object>
    {
        public static readonly KeyOrder Instance = new();

        public int Compare(object? a, object? b) => (a, b) switch
        {
            (string x, string y) => string.CompareOrdinal(x, y),
            (EntityId x, EntityId y) => x.Value.CompareTo(y.Value),
            (MapPos x, MapPos y) => x.Y != y.Y ? x.Y.CompareTo(y.Y) : x.X.CompareTo(y.X),
            (RegistryEntry x, RegistryEntry y) => string.CompareOrdinal(x.Kind.Name + "\0" + x.Key, y.Kind.Name + "\0" + y.Key),
            (IComparable x, _) => x.CompareTo(b),
            _ => throw new InvalidOperationException($"[Saved] cannot order the keys {a?.GetType().Name}"),
        };
    }
}

/// <summary>
/// A component's state saved by its <see cref="SavedAttribute"/> members (<see cref="SavedFields"/>): derive from it in place
/// of <see cref="ComponentState"/> and mark what the state keeps; the save, the load and the checksum follow.
/// </summary>
[ModApi]
public abstract class SavedComponentState : ComponentState
{
    public override void Save(SaveWriter w) => SavedFields.Save(this, w);

    public override void Load(SaveReader r, SaveLoad load) => SavedFields.Load(this, r, load);

    public override void WriteChecksum(ChecksumWriter w) => SavedFields.WriteChecksum(this, w);
}
