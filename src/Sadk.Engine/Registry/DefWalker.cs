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
    internal sealed record Member(string Name, PropertyInfo Property, bool Presentation);

    const int MaxDepth = 64;
    readonly Dictionary<Type, Member[]> members = new();

    public Member[] MembersOf(Type type)
    {
        if (members.TryGetValue(type, out var m)) return m;
        m = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<RegistryIgnoreAttribute>() is null)
            .Select(p => new Member(p.Name, p, p.GetCustomAttribute<PresentationAttribute>() is not null))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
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
    /// The canonical serialisation of <c>root</c> without its <c>[Presentation]</c> fields, fed into <c>hash</c>: tagged values,
    /// little-endian integers, floats as their bits, strings as UTF-8 with their length, members by name in ordinal
    /// order with their names, references as kind and key. The same definition gives the same bytes on every machine.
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
        var ms = MembersOf(type);
        s.Tag(9);
        // the type's own name, without namespace and generic arguments: the checksum covers data, so moving a type to
        // another namespace or assembly must not change it (code is covered by the match set's content hashes,
        // mods.md §9.1); generic arguments would carry assembly versions
        s.String(type.Name);
        s.Int32(ms.Count(m => !m.Presentation));
        foreach (var m in ms)
        {
            if (m.Presentation) continue;
            s.String(m.Name);
            Write(m.Property.GetValue(value), s, depth + 1);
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
