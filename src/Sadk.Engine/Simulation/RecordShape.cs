using System.Reflection;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The fields of a record as the simulation's binary form writes them (commands now, tick packages and saves later):
/// the parameters of its constructor, in their order, each written by its type. The form is deterministic (fixed widths,
/// little endian, floats as raw bits, UTF-8 strings, no hash-table order) and versioned by one rule: a record may gain
/// fields at its end that have default values; data written before they existed reads with the defaults, and data with
/// more fields than the record knows is refused.
/// <para>
/// Field types: <c>bool</c>, the integers (8 to 64 bits), <c>float</c>, <c>double</c>, <c>string</c>, <c>byte[]</c>, enums (as
/// their underlying integer), nullable values, arrays and <c>IReadOnlyList&lt;T&gt;</c> of these, and nested record-shaped
/// types (a class or struct whose public constructor's parameters are its properties, <c>readonly record struct Cell(int X,
/// int Y)</c>).
/// </para>
/// <para>
/// Shapes hold the record's types, so they are made per command registry and dropped with it: no static cache keeps an
/// unloaded mod's types alive.
/// </para>
/// </summary>
public sealed class RecordShape
{
    RecordShape(Type type, ConstructorInfo constructor, IReadOnlyList<RecordField> fields)
    {
        Type = type;
        Constructor = constructor;
        Fields = fields;
        Signature = string.Join(",", fields.Select(f => $"{f.Name}:{f.Codec.Token}"));
    }

    public Type Type { get; }
    public ConstructorInfo Constructor { get; }
    public IReadOnlyList<RecordField> Fields { get; }

    /// <summary>
    /// The fields' names and types, <c>Speed:i32</c> or <c>At:{X:i32,Y:i32},Tags:[str]</c>: what a command log records to
    /// notice a record that changed incompatibly.
    /// </summary>
    public string Signature { get; }

    /// <summary>
    /// The shape of a record type; an <c>InvalidDataException</c> names what does not fit.
    /// </summary>
    public static RecordShape Of(Type type) => Of(type, new Dictionary<Type, RecordShape>(), new HashSet<Type>());

    static RecordShape Of(Type type, Dictionary<Type, RecordShape> made, HashSet<Type> visiting)
    {
        if (made.TryGetValue(type, out var known)) return known;
        if (type.IsAbstract || type.IsInterface || type.IsGenericTypeDefinition)
            throw new InvalidDataException($"{type.FullName} is abstract; records must be concrete");
        if (!visiting.Add(type)) throw new InvalidDataException($"{type.FullName} contains itself");
        var candidates = type.GetConstructors()
            .Where(c => c.GetParameters().All(p => Property(type, p) is not null))
            .GroupBy(c => c.GetParameters().Length).OrderByDescending(g => g.Key).FirstOrDefault()?.ToList();
        if (candidates is null || candidates.Count == 0)
            throw new InvalidDataException($"{type.FullName} has no public constructor whose parameters are its properties");
        if (candidates.Count > 1)
            throw new InvalidDataException($"{type.FullName} has {candidates.Count} public constructors of {candidates[0].GetParameters().Length} parameters that are its properties; it needs exactly one");
        var ctor = candidates[0];
        var fields = new List<RecordField>();
        bool defaultsStarted = false;
        foreach (var p in ctor.GetParameters())
        {
            var codec = FieldCodec.For(p.ParameterType, t => Of(t, made, visiting))
                        ?? throw new InvalidDataException($"{type.FullName}: field {p.Name} is a {p.ParameterType.Name}, which the simulation's binary form does not write");
            object? def = null;
            if (p.HasDefaultValue)
            {
                def = p.DefaultValue ?? (p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) is null ? Activator.CreateInstance(p.ParameterType) : null);
                if (def is not null && p.ParameterType.IsEnum && def.GetType() != p.ParameterType) def = Enum.ToObject(p.ParameterType, def);
                defaultsStarted = true;
            }
            else if (defaultsStarted)
                throw new InvalidDataException($"{type.FullName}: field {p.Name} has no default but comes after one that has");
            fields.Add(new RecordField(p.Name!, p.ParameterType, Property(type, p)!, codec, p.HasDefaultValue, def));
        }
        visiting.Remove(type);
        var shape = new RecordShape(type, ctor, fields);
        made[type] = shape;
        return shape;
    }

    static PropertyInfo? Property(Type type, ParameterInfo p) =>
        type.GetProperty(p.Name ?? "", BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase) is { CanRead: true } prop
        && prop.PropertyType == p.ParameterType ? prop : null;

    public void Write(SimBinaryWriter w, object value)
    {
        foreach (var f in Fields) f.Codec.Write(w, f.Property.GetValue(value));
    }

    /// <summary>
    /// Reads a record written whole. <c>versioned</c>: the reader holds exactly this record (a command's payload block), so
    /// fields missing at its end take their defaults and bytes left over are refused.
    /// </summary>
    public object Read(SimBinaryReader r, bool versioned = false)
    {
        var args = new object?[Fields.Count];
        for (int i = 0; i < Fields.Count; i++)
        {
            var f = Fields[i];
            if (versioned && r.AtEnd)
            {
                if (!f.HasDefault) throw new InvalidDataException($"{Type.Name}: the data ends before field {f.Name}, which has no default");
                args[i] = f.Default;
                continue;
            }
            args[i] = f.Codec.Read(r);
        }
        if (versioned && !r.AtEnd) throw new InvalidDataException($"{Type.Name}: {r.Remaining} bytes after its last field (written by a newer version?)");
        return Constructor.Invoke(args);
    }

    /// <summary>
    /// The value slots of the original's integer event classes this record fills, in order; null when a field fits none
    /// (game-commands.md §2.2).
    /// </summary>
    public IReadOnlyList<OriginalSlot>? OriginalSlots()
    {
        var slots = new List<OriginalSlot>();
        foreach (var f in Fields)
            if (!f.Codec.OriginalSlots(slots)) return null;
        return slots;
    }

    internal void WriteOriginal(SimBinaryWriter w, object value)
    {
        foreach (var f in Fields) f.Codec.WriteOriginal(w, f.Property.GetValue(value));
    }

    internal object ReadOriginal(SimBinaryReader r)
    {
        var args = new object?[Fields.Count];
        for (int i = 0; i < Fields.Count; i++) args[i] = Fields[i].Codec.ReadOriginal(r);
        return Constructor.Invoke(args);
    }
}

/// <summary>
/// A field of a record: a constructor parameter and its property.
/// </summary>
public sealed record RecordField(string Name, Type Type, PropertyInfo Property, FieldCodec Codec, bool HasDefault, object? Default);

/// <summary>
/// The kind of a value slot of the original's command events: a 32-bit integer (floats as their bits), the 64-bit id, or
/// the byte block of <c>EventData</c> (a <c>byte[]</c>, or a list of elements made of 32-bit values).
/// </summary>
public enum OriginalSlot { Int32, Int64, Data }

/// <summary>
/// How one field type is written: in the remake's form, and in the original's event layout where it has one.
/// </summary>
public abstract class FieldCodec
{
    private protected FieldCodec() { }

    /// <summary>
    /// The type's name in a signature (<c>i32</c>, <c>f32</c>, <c>[str]</c>, <c>{X:i32,Y:i32}</c>).
    /// </summary>
    public abstract string Token { get; }

    public abstract void Write(SimBinaryWriter w, object? value);
    public abstract object? Read(SimBinaryReader r);

    internal virtual bool OriginalSlots(List<OriginalSlot> into) => false;
    internal virtual void WriteOriginal(SimBinaryWriter w, object? value) => throw new InvalidOperationException($"{Token} has no original layout");
    internal virtual object? ReadOriginal(SimBinaryReader r) => throw new InvalidOperationException($"{Token} has no original layout");

    internal static FieldCodec? For(Type t, Func<Type, RecordShape> nested)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner)
            return For(inner, nested) is { } ic ? new NullableCodec(ic) : null;
        if (t.IsEnum)
            return For(Enum.GetUnderlyingType(t), nested) is Primitive p ? new EnumCodec(t, p) : null;
        if (Primitives.TryGetValue(t, out var prim)) return prim;
        if (t.IsArray && t.GetArrayRank() == 1)
            return For(t.GetElementType()!, nested) is { } ec ? new ListCodec(t.GetElementType()!, ec) : null;
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
            return For(t.GetGenericArguments()[0], nested) is { } lc ? new ListCodec(t.GetGenericArguments()[0], lc) : null;
        if (t.IsPrimitive || t.IsPointer || t == typeof(object) || t == typeof(decimal) || typeof(Delegate).IsAssignableFrom(t)
            || t.IsInterface || t.IsAbstract || t.IsGenericTypeDefinition || t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
            return null;
        try { return new NestedCodec(nested(t)); }
        catch (InvalidDataException) { return null; }
    }

    static readonly Dictionary<Type, FieldCodec> Primitives = new()
    {
        [typeof(bool)] = new Primitive("b", (w, v) => w.Bool((bool)v!), r => r.Bool(),
                                       OriginalSlot.Int32, (w, v) => w.Int32((bool)v! ? 1 : 0), r => r.Int32() != 0),
        [typeof(sbyte)] = new Primitive("i8", (w, v) => w.SByte((sbyte)v!), r => r.SByte()),
        [typeof(byte)] = new Primitive("u8", (w, v) => w.Byte((byte)v!), r => r.Byte()),
        [typeof(short)] = new Primitive("i16", (w, v) => w.Int16((short)v!), r => r.Int16()),
        [typeof(ushort)] = new Primitive("u16", (w, v) => w.UInt16((ushort)v!), r => r.UInt16()),
        [typeof(int)] = new Primitive("i32", (w, v) => w.Int32((int)v!), r => r.Int32(), OriginalSlot.Int32, (w, v) => w.Int32((int)v!), r => r.Int32()),
        [typeof(uint)] = new Primitive("u32", (w, v) => w.UInt32((uint)v!), r => r.UInt32(), OriginalSlot.Int32, (w, v) => w.UInt32((uint)v!), r => r.UInt32()),
        [typeof(long)] = new Primitive("i64", (w, v) => w.Int64((long)v!), r => r.Int64(), OriginalSlot.Int64, (w, v) => w.Int64((long)v!), r => r.Int64()),
        [typeof(ulong)] = new Primitive("u64", (w, v) => w.UInt64((ulong)v!), r => r.UInt64(), OriginalSlot.Int64, (w, v) => w.UInt64((ulong)v!), r => r.UInt64()),
        // a float travels as its raw bits in an integer slot of the original's events (game-commands.md §2.2)
        [typeof(float)] = new Primitive("f32", (w, v) => w.Single((float)v!), r => r.Single(), OriginalSlot.Int32, (w, v) => w.Single((float)v!), r => r.Single()),
        [typeof(double)] = new Primitive("f64", (w, v) => w.Double((double)v!), r => r.Double()),
        [typeof(string)] = new Primitive("str", (w, v) => w.String((string?)v), r => r.String()),
        // EventData: link id (0), byte count, the bytes (game-commands.md §2.2)
        [typeof(byte[])] = new Primitive("bytes", (w, v) => w.Block((byte[]?)v ?? Array.Empty<byte>()), r => r.Bytes(r.Count()),
                                         OriginalSlot.Data,
                                         (w, v) => { var b = (byte[]?)v ?? Array.Empty<byte>(); w.UInt32(0); w.UInt32((uint)b.Length); w.Bytes(b); },
                                         r => { r.UInt32(); return r.Bytes(checked((int)r.UInt32())); }),
    };

    sealed class Primitive : FieldCodec
    {
        readonly Action<SimBinaryWriter, object?> write;
        readonly Func<SimBinaryReader, object?> read;
        readonly OriginalSlot? slot;
        readonly Action<SimBinaryWriter, object?>? writeOriginal;
        readonly Func<SimBinaryReader, object?>? readOriginal;

        public Primitive(string token, Action<SimBinaryWriter, object?> write, Func<SimBinaryReader, object?> read,
                         OriginalSlot? slot = null, Action<SimBinaryWriter, object?>? writeOriginal = null, Func<SimBinaryReader, object?>? readOriginal = null)
        {
            Token = token;
            this.write = write;
            this.read = read;
            this.slot = slot;
            this.writeOriginal = writeOriginal;
            this.readOriginal = readOriginal;
        }

        public override string Token { get; }
        public override void Write(SimBinaryWriter w, object? value) => write(w, value);
        public override object? Read(SimBinaryReader r) => read(r);

        internal override bool OriginalSlots(List<OriginalSlot> into)
        {
            if (slot is not { } s) return false;
            into.Add(s);
            return true;
        }

        internal override void WriteOriginal(SimBinaryWriter w, object? value) => (writeOriginal ?? base.WriteOriginal)(w, value);
        internal override object? ReadOriginal(SimBinaryReader r) => readOriginal is null ? base.ReadOriginal(r) : readOriginal(r);
    }

    sealed class EnumCodec : FieldCodec
    {
        readonly Type type;
        readonly Primitive underlying;
        public EnumCodec(Type type, Primitive underlying) { this.type = type; this.underlying = underlying; }
        public override string Token => underlying.Token;
        static object Raw(object? v) => Convert.ChangeType(v!, Enum.GetUnderlyingType(v!.GetType()));
        public override void Write(SimBinaryWriter w, object? value) => underlying.Write(w, Raw(value));
        public override object? Read(SimBinaryReader r) => Enum.ToObject(type, underlying.Read(r)!);
        internal override bool OriginalSlots(List<OriginalSlot> into) => underlying.OriginalSlots(into);
        internal override void WriteOriginal(SimBinaryWriter w, object? value) => underlying.WriteOriginal(w, Raw(value));
        internal override object? ReadOriginal(SimBinaryReader r) => Enum.ToObject(type, underlying.ReadOriginal(r)!);
    }

    sealed class NullableCodec : FieldCodec
    {
        readonly FieldCodec inner;
        public NullableCodec(FieldCodec inner) => this.inner = inner;
        public override string Token => "?" + inner.Token;

        public override void Write(SimBinaryWriter w, object? value)
        {
            w.Bool(value is not null);
            if (value is not null) inner.Write(w, value);
        }

        public override object? Read(SimBinaryReader r) => r.Bool() ? inner.Read(r) : null;
    }

    /// <summary>
    /// An array or <c>IReadOnlyList&lt;T&gt;</c>: in the remake's form the count as a varint, then the elements. In the
    /// original's layout a list whose element is made of 32-bit values only is the byte block of <c>EventData</c>: the link
    /// id (0), the byte count (count × element size), then each element's values as raw little-endian memory in field
    /// order, the way <c>SendSetGoodPrioritiesCommand</c> S 00783070 sends the <c>{good, rank}</c> list of <c>0x20021</c> and
    /// <c>HandleSetGoodPriorities</c> S 007844b0 reads it back (<c>count = bytes &gt;&gt; 3</c>) (game-commands.md §2.2, §3.4).
    /// </summary>
    sealed class ListCodec : FieldCodec
    {
        readonly Type element;
        readonly FieldCodec inner;
        readonly int entryBytes;

        public ListCodec(Type element, FieldCodec inner)
        {
            this.element = element;
            this.inner = inner;
            var slots = new List<OriginalSlot>();
            // only 32-bit values: an element with a 64-bit id would raise the question of the original's struct padding
            entryBytes = inner.OriginalSlots(slots) && slots.Count > 0 && slots.TrueForAll(s => s == OriginalSlot.Int32) ? 4 * slots.Count : 0;
        }

        public override string Token => "[" + inner.Token + "]";

        public override void Write(SimBinaryWriter w, object? value)
        {
            var list = (System.Collections.IList?)value;
            if (list is null) { w.VarUInt(0); return; }
            w.VarUInt((ulong)list.Count);
            foreach (var item in list) inner.Write(w, item);
        }

        public override object? Read(SimBinaryReader r)
        {
            var a = Array.CreateInstance(element, r.Count());
            for (int i = 0; i < a.Length; i++) a.SetValue(inner.Read(r), i);
            return a;
        }

        internal override bool OriginalSlots(List<OriginalSlot> into)
        {
            if (entryBytes == 0) return false;
            into.Add(OriginalSlot.Data);
            return true;
        }

        internal override void WriteOriginal(SimBinaryWriter w, object? value)
        {
            if (entryBytes == 0)
            {
                base.WriteOriginal(w, value);
                return;
            }
            var list = (System.Collections.IList?)value;
            int count = list?.Count ?? 0;
            w.UInt32(0);
            w.UInt32(checked((uint)((long)count * entryBytes)));
            if (list is null) return;
            foreach (var item in list) inner.WriteOriginal(w, item);
        }

        /// <summary>
        /// [deviation: crash] S 007844b0: a byte count that is not a whole number of elements is refused; the original's
        /// executor sizes its vector by the whole elements and then copies all the bytes, past the vector's end.
        /// </summary>
        internal override object? ReadOriginal(SimBinaryReader r)
        {
            if (entryBytes == 0) return base.ReadOriginal(r);
            r.UInt32();
            uint bytes = r.UInt32();
            if (bytes % (uint)entryBytes != 0)
                throw new InvalidDataException($"a block of {bytes} bytes is no whole number of {entryBytes}-byte {element.Name} entries");
            if (bytes > (uint)r.Remaining) throw new InvalidDataException($"a block of {bytes} bytes does not fit the {r.Remaining} bytes left");
            var a = Array.CreateInstance(element, (int)(bytes / (uint)entryBytes));
            for (int i = 0; i < a.Length; i++) a.SetValue(inner.ReadOriginal(r), i);
            return a;
        }
    }

    sealed class NestedCodec : FieldCodec
    {
        readonly RecordShape shape;
        public NestedCodec(RecordShape shape) => this.shape = shape;
        public override string Token => "{" + shape.Signature + "}";

        public override void Write(SimBinaryWriter w, object? value)
        {
            if (value is null) throw new InvalidDataException($"a null {shape.Type.Name} cannot be written; use a nullable field");
            shape.Write(w, value);
        }

        public override object? Read(SimBinaryReader r) => shape.Read(r);

        internal override bool OriginalSlots(List<OriginalSlot> into)
        {
            foreach (var f in shape.Fields)
                if (!f.Codec.OriginalSlots(into)) return false;
            return true;
        }

        internal override void WriteOriginal(SimBinaryWriter w, object? value) => shape.WriteOriginal(w, value!);
        internal override object? ReadOriginal(SimBinaryReader r) => shape.ReadOriginal(r);
    }
}
