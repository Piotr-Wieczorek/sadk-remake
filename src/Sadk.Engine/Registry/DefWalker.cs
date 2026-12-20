using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Sadk.Engine.Registry;

/// <summary>
/// Walks a definition by reflection: its public instance properties in ordinal name order, into sections, lists,
/// maps and records; references and scalars are leaves. One walker serves the freeze's three passes (resolve the
/// references, mark everything read-only, write the canonical form for the checksum), so a field a mod adds in a
/// subclass or component takes part in all three without any registration.
/// <para>
/// The member cache belongs to one registry and goes with it: a static cache would keep a mod's types alive after its
/// set is unloaded (mods.md §9.3).
/// </para>
/// </summary>
internal sealed class DefWalker
{
    internal sealed record Member(string Name, PropertyInfo Property, bool Presentation, bool OmitWhenEmpty, bool OmitWhenDefault,
        string Canonical)
    {
        /// <summary>
        /// Whether a definition's own code (or a mod's) may set the member: a public setter, <c>init</c> included.
        /// </summary>
        public bool Settable => Property.SetMethod is { IsPublic: true };
    }

    const int MaxDepth = 64;
    readonly Dictionary<Type, Member[]> members = new();
    // the canonical hash of an [OmitWhenDefault] member on a new instance of its holder's type, by holder type and member
    readonly Dictionary<(Type, string), byte[]> defaults = new();

    public Member[] MembersOf(Type type)
    {
        if (members.TryGetValue(type, out var m)) return m;
        m = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<RegistryIgnoreAttribute>() is null)
            .Select(p => new Member(p.Name, p, p.GetCustomAttribute<PresentationAttribute>() is not null,
                p.GetCustomAttribute<OmitWhenEmptyAttribute>() is not null, p.GetCustomAttribute<OmitWhenDefaultAttribute>() is not null,
                p.GetCustomAttribute<CanonicalNameAttribute>()?.Name ?? p.Name))
            .OrderBy(p => p.Canonical, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToArray();
        members[type] = m;
        return m;
    }

    static bool IsLeaf(object value) =>
        value is string or bool or char or Ref || value.GetType().IsPrimitive || value.GetType().IsEnum || value is decimal;

    /// <summary>
    /// Every reference reachable from <c>root</c>, with its field path (<c>Production.Worker</c>, <c>Costs[2].Good</c>).
    /// </summary>
    public void ForEachRef(object? root, Action<Ref, string> onRef) => VisitRefs(root, "", onRef, 0);

    void VisitRefs(object? value, string path, Action<Ref, string> onRef, int depth)
    {
        if (value is null) return;
        if (value is Ref r)
        {
            onRef(r, path);
            return;
        }
        if (IsLeaf(value)) return;
        if (depth > MaxDepth) throw new InvalidOperationException($"definition nested deeper than {MaxDepth} at {path}");
        if (value is IEnumerable list)
        {
            int i = 0;
            foreach (var item in list) VisitRefs(item, $"{path}[{i++}]", onRef, depth + 1);
            return;
        }
        foreach (var m in MembersOf(value.GetType()))
            VisitRefs(m.Property.GetValue(value), path.Length == 0 ? m.Name : $"{path}.{m.Name}", onRef, depth + 1);
    }

    /// <summary>
    /// Marks every definition, section and collection reachable from <c>root</c> read-only.
    /// </summary>
    public void Freeze(object? root) => VisitFreeze(root, 0);

    void VisitFreeze(object? value, int depth)
    {
        if (value is null || IsLeaf(value)) return;
        if (depth > MaxDepth) throw new InvalidOperationException($"definition nested deeper than {MaxDepth}");
        if (value is Freezable f) f.MarkFrozen();
        if (value is IEnumerable list)
        {
            foreach (var item in list) VisitFreeze(item, depth + 1);
            return;
        }
        foreach (var m in MembersOf(value.GetType())) VisitFreeze(m.Property.GetValue(value), depth + 1);
    }

    /// <summary>
    /// The canonical serialisation of <c>root</c> without its <c>[Presentation]</c> fields and its empty <c>[OmitWhenEmpty]</c>
    /// fields, fed into <c>hash</c>: tagged values, little-endian integers, floats as their bits, strings as UTF-8 with their
    /// length, members by name in ordinal order with their names (a <see cref="CanonicalNameAttribute"/>'s name for its member), references as kind and key. The same definition gives the
    /// same bytes on every machine.
    /// </summary>
    public void WriteCanonical(object? root, IncrementalHash hash) => Write(root, new Sink(hash), 0);

    void Write(object? value, Sink s, int depth)
    {
        switch (value)
        {
            case null:
                s.Tag(0);
                return;
            case bool b:
                s.Tag(1);
                s.Byte(b ? (byte)1 : (byte)0);
                return;
            case float f:
                s.Tag(3);
                s.Int32(BitConverter.SingleToInt32Bits(f));
                return;
            case double d:
                s.Tag(4);
                s.Int64(BitConverter.DoubleToInt64Bits(d));
                return;
            case string str:
                s.Tag(5);
                s.String(str);
                return;
            case Ref r:
                if (r.Entry is { } e)
                {
                    s.Tag(6);
                    s.String(e.Kind.Name);
                    s.String(e.Key);
                }
                else
                {
                    s.Tag(7);
                    s.String(string.Join("|", r.Kinds));
                    s.String(r.Key ?? "");
                    s.Int64(r.OriginalId ?? 0);
                }
                return;
        }
        var type = value.GetType();
        if (type.IsEnum || type.IsPrimitive || value is decimal)
        {
            s.Tag(2);
            s.Int64(value switch
            {
                ulong u => unchecked((long)u),
                char c => c,
                _ => Convert.ToInt64(type.IsEnum ? Convert.ChangeType(value, Enum.GetUnderlyingType(type)) : value),
            });
            return;
        }
        if (depth > MaxDepth) throw new InvalidOperationException($"definition nested deeper than {MaxDepth}");
        if (value is IEnumerable list)
        {
            var items = list.Cast<object?>().ToList();
            s.Tag(8);
            s.Int32(items.Count);
            foreach (var item in items) Write(item, s, depth + 1);
            return;
        }
        var written = new List<(string Name, object? Value)>();
        foreach (var m in MembersOf(type))
        {
            if (m.Presentation) continue;
            var v = m.Property.GetValue(value);
            if (m.OmitWhenEmpty && IsEmpty(v, depth + 1)) continue;
            if (m.OmitWhenDefault && IsDefault(type, m, v, depth + 1)) continue;
            written.Add((m.Canonical, v));
        }
        s.Tag(9);
        // the type's own name, without namespace and generic arguments: the checksum covers data, so moving a type to
        // another namespace or assembly must not change it (code is covered by the match set's content hashes,
        // mods.md §9.1); generic arguments would carry assembly versions
        s.String(type.Name);
        s.Int32(written.Count);
        foreach (var (name, v) in written)
        {
            s.String(name);
            Write(v, s, depth + 1);
        }
    }

    /// <summary>
    /// Whether a member's value is its default for <see cref="OmitWhenDefaultAttribute"/>: its canonical form equals the
    /// canonical form of the same member on a new instance of the holder's type (made once per type and member).
    /// </summary>
    bool IsDefault(Type holder, Member m, object? value, int depth)
    {
        if (!defaults.TryGetValue((holder, m.Name), out var fresh))
        {
            var instance = Activator.CreateInstance(holder)
                ?? throw new InvalidOperationException($"{holder.Name} needs a public constructor without parameters for [OmitWhenDefault]");
            fresh = CanonicalHash(m.Property.GetValue(instance), depth);
            defaults[(holder, m.Name)] = fresh;
        }
        return fresh.AsSpan().SequenceEqual(CanonicalHash(value, depth));
    }

    byte[] CanonicalHash(object? value, int depth)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Write(value, new Sink(hash), depth);
        return hash.GetHashAndReset();
    }

    /// <summary>
    /// Whether a value is empty for <see cref="OmitWhenEmptyAttribute"/>: null, an empty string or collection, a zero, false or
    /// default value, or an object whose fields (without the presentation ones) are all empty. A reference is never empty.
    /// </summary>
    bool IsEmpty(object? value, int depth)
    {
        switch (value)
        {
            case null: return true;
            case string str: return str.Length == 0;
            case bool b: return !b;
            case Ref: return false;
            case float f: return BitConverter.SingleToInt32Bits(f) == 0;
            case double d: return BitConverter.DoubleToInt64Bits(d) == 0;
        }
        var type = value.GetType();
        if (type.IsEnum || type.IsPrimitive || value is decimal) return Convert.ToDecimal(type.IsEnum ? Convert.ChangeType(value, Enum.GetUnderlyingType(type)) : value) == 0;
        if (depth > MaxDepth) throw new InvalidOperationException($"definition nested deeper than {MaxDepth}");
        if (value is IEnumerable list) return !list.GetEnumerator().MoveNext();
        foreach (var m in MembersOf(type))
            if (!m.Presentation && !IsEmpty(m.Property.GetValue(value), depth + 1)) return false;
        return true;
    }

    /// <summary>
    /// A deep copy of a definition, section or collection, of the same runtime type (the parent of an XML definition,
    /// mods.md §14.1): every walked member copied, a settable one set, a get-only section or collection filled in the copy's
    /// own instance. Scalars, value types and references are taken over as they are (a reference names its target, it is not
    /// part of the definition); so is an immutable record without a constructor without parameters (<c>GoodAmount</c>).
    /// A <see cref="Freezable"/> without such a constructor cannot be copied.
    /// </summary>
    public object? Copy(object? value) => Copy(value, 0);

    object? Copy(object? value, int depth)
    {
        if (value is null || IsLeaf(value) || value.GetType().IsValueType) return value;
        var type = value.GetType();
        if (type.GetConstructor(Type.EmptyTypes) is null)
            return value is Freezable
                ? throw new InvalidOperationException($"{type.Name} needs a public constructor without parameters to be copied")
                : value;
        var copy = Activator.CreateInstance(type)!;
        CopyInto(value, copy, depth);
        return copy;
    }

    /// <summary>
    /// Copies <c>from</c>'s walked members into <c>to</c>, an instance of <c>from</c>'s type or of a subclass: a collection's
    /// items replace the target's, a member with a public setter gets a copy of the value, a get-only section or collection
    /// is filled in place.
    /// </summary>
    public void CopyInto(object from, object to) => CopyInto(from, to, 0);

    void CopyInto(object from, object to, int depth)
    {
        if (depth > MaxDepth) throw new InvalidOperationException($"definition nested deeper than {MaxDepth}");
        if (from is IDefCollection sourceList && to is IDefCollection targetList)
        {
            var items = sourceList.Cast<object?>().Select(i => Copy(i, depth + 1)).ToList();
            targetList.Clear();
            foreach (var item in items) targetList.AddItem(item);
            return;
        }
        if (from is IDefMap sourceMap && to is IDefMap targetMap)
        {
            var items = sourceMap.Items.Select(p => (p.Key, Value: Copy(p.Value, depth + 1))).ToList();
            targetMap.Clear();
            foreach (var (key, v) in items) targetMap.SetItem(key, v);
            return;
        }
        foreach (var m in MembersOf(from.GetType()))
        {
            var v = m.Property.GetValue(from);
            if (m.Settable) m.Property.SetValue(to, Copy(v, depth + 1));
            else if (v is not null && !IsLeaf(v) && !v.GetType().IsValueType && m.Property.GetValue(to) is { } target && !ReferenceEquals(target, v))
                CopyInto(v, target, depth + 1);
        }
    }

    readonly struct Sink
    {
        readonly IncrementalHash hash;

        public Sink(IncrementalHash hash) => this.hash = hash;

        public void Tag(byte t) => Byte(t);

        public void Byte(byte b) => hash.AppendData(stackalloc byte[] { b });

        public void Int32(int v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(b, v);
            hash.AppendData(b);
        }

        public void Int64(long v)
        {
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(b, v);
            hash.AppendData(b);
        }

        public void String(string v)
        {
            var bytes = Encoding.UTF8.GetBytes(v);
            Int32(bytes.Length);
            hash.AppendData(bytes);
        }
    }
}
