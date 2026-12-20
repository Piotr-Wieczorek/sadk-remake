using System.Globalization;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Data;

/// <summary>
/// A mod's XML definitions (docs/remake/mods.md §14.1, §13 decision 2): the <c>defs/*.xml</c> of its package, read in its
/// data stage after its C# part and before its Lua file of the sub-stage, files in ordinal name order. The root is
/// <c>&lt;Defs&gt;</c>.
/// <list type="bullet">
/// <item><description>In the definitions sub-stage, every element named after a registry kind (<c>&lt;Building&gt;</c> for
/// <c>building</c>, names compared without case) defines an entry of the mod: <c>key</c> (required), <c>parent</c> (an
/// entry of the kind defined before, by any mod: the new definition starts as a deep copy of it) and <c>type</c> (the
/// definition's class, a subclass of the kind's or the parent's type, by full or simple name, from the mods loaded so far).
/// Without a parent the definition starts from its class's defaults.</description></item>
/// <item><description>In the updates sub-stage, every <c>&lt;Update kind="…" key="…"&gt;</c> changes an existing entry in the
/// same form.</description></item>
/// <item><description>In the final fixes, after every mod's updates, the <c>&lt;Update&gt;</c> elements inside a
/// <c>&lt;FinalFixes&gt;</c> element of the root change entries as the updates do: what must see every mod's definitions and
/// updates (a building every tribe has, a value scaled over all goods).</description></item>
/// </list>
/// Inside an entry, attributes and child elements are the definition's members by name (compared without case), mapped
/// by the registry's own walker, so a subclass's members work like the base type's:
/// <list type="bullet">
/// <item><description>a scalar (string, number, bool, enum by name or number) or a reference is an attribute or a child's
/// text; a typed reference (<c>Ref&lt;GoodDef&gt;</c>) is the target's key, an untyped one <c>kind:key</c>; empty text is
/// no reference;</description></item>
/// <item><description>a section is a child element whose attributes and children are its members, changing only what it
/// states; an immutable record (<c>GoodAmount</c>) is a child whose attributes or children name its constructor's
/// parameters, the ones it leaves out taken from the value it replaces;</description></item>
/// <item><description>a list is a child element whose children (of any name, <c>&lt;Item&gt;</c> by convention) replace
/// its items, or whose <c>&lt;Add&gt;</c> children append and <c>&lt;Remove&gt;</c> children remove the items that match what
/// they state (for a list of references or scalars the text); a map is the same with a <c>key</c> attribute on each child
/// naming the key's entry, the rest of the child being the value;</description></item>
/// <item><description>a <see cref="SlotUse"/> (a placement rule, a work behaviour) is an element whose <c>use</c> attribute names the code,
/// whose other attributes are its parameters and whose child elements are its children (<see cref="SlotUse.Children"/>: the
/// element's name, its attributes and its own children; <c>&lt;Behaviour use="work.steps"&gt;&lt;Find shore="8"/&gt;…</c>); in a
/// <see cref="UseList"/> an item without a <c>use</c> attribute is named by its element
/// (<c>&lt;Rows&gt;&lt;Bar value="{Yeast}"/&gt;</c>).</description></item>
/// </list>
/// Every reference must name an entry defined by the end of the mod's XML of the sub-stage. Errors (an unknown kind,
/// member, entry or key, a bad value, a parent not defined yet) name the file, the line, the entry and the member path;
/// the loader collects them all.
/// <code><![CDATA[
/// <Defs>
///   <Building key="salzfeld.saltworks" parent="oxenBreeding">
///     <Production ProducedSettler="">
///       <Product Good="saltBav" Amount="1"/>
///     </Production>
///     <Placement><Rules><Rule use="placement.nearWater" distance="6"/></Rules></Placement>
///   </Building>
///   <Update kind="tribe" key="bavarian">
///     <Buildings><Add>salzfeld.saltworks</Add></Buildings>
///   </Update>
///   <FinalFixes>
///     <Update kind="building" key="salzfeld.saltworks"><Production ProducedSettler=""/></Update>
///   </FinalFixes>
/// </Defs>
/// ]]></code>
/// </summary>
[ModApi]
public sealed class XmlDefinitions
{
    /// <summary>
    /// The folder of a mod's XML definitions.
    /// </summary>
    public const string Folder = "defs/";

    readonly Registry.Registry registry;
    readonly DefWalker walker;
    readonly string owner;
    readonly Func<string, Type?> resolveType;
    readonly Diagnostics errors = new();
    readonly List<(Ref Ref, string Source, string Where)> references = new();
    string file = "";

    XmlDefinitions(Registry.Registry registry, string owner, Func<string, Type?>? resolveType)
    {
        this.registry = registry;
        walker = registry.Walker;
        this.owner = owner;
        this.resolveType = resolveType ?? (_ => null);
    }

    /// <summary>
    /// Applies one sub-stage of a mod's XML definitions to the registry: the entries in <see cref="DataSubStage.Definitions"/>,
    /// the <c>&lt;Update&gt;</c> elements in <see cref="DataSubStage.Updates"/>, the <c>&lt;Update&gt;</c> elements of the
    /// <c>&lt;FinalFixes&gt;</c> elements in <see cref="DataSubStage.FinalFixes"/>. <c>files</c> are
    /// the files' names (as errors show them) and contents in the order they apply; <c>resolveType</c> finds a definition
    /// class by name for a <c>type</c> attribute. The result is every error (owned by <c>owner</c>, its source <c>file:line</c>), empty when all went through.
    /// </summary>
    public static IReadOnlyList<Diagnostic> Apply(Registry.Registry registry, string owner, DataSubStage stage,
        IEnumerable<(string Name, byte[] Content)> files, Func<string, Type?>? resolveType = null)
    {
        var loader = new XmlDefinitions(registry, owner, resolveType);
        foreach (var (name, content) in files) loader.ApplyFile(name, content, stage);
        loader.CheckReferences();
        return loader.errors;
    }

    void ApplyFile(string name, byte[] content, DataSubStage stage)
    {
        file = name;
        XDocument doc;
        try
        {
            using var s = new MemoryStream(content);
            doc = XDocument.Load(s, LoadOptions.SetLineInfo);
        }
        catch (XmlException e)
        {
            errors.Error(owner, $"not well-formed XML: {e.Message}", $"{file}:{e.LineNumber}");
            return;
        }
        if (doc.Root is not { } root || root.Name.LocalName != "Defs")
        {
            Error(doc.Root, "", "the root element must be <Defs>");
            return;
        }
        foreach (var el in root.Elements())
        {
            if (el.Name.LocalName == "FinalFixes")
            {
                if (stage != DataSubStage.FinalFixes) continue;
                foreach (var fix in el.Elements())
                    if (fix.Name.LocalName == "Update") ApplyUpdate(fix);
                    else Error(fix, fix.Name.LocalName, "<FinalFixes> holds <Update> elements only: an entry is defined in the definitions");
                continue;
            }
            bool update = el.Name.LocalName == "Update";
            if (update && stage == DataSubStage.Updates) ApplyUpdate(el);
            else if (!update && stage == DataSubStage.Definitions) Define(el);
        }
    }

    // ---- entries ----

    void Define(XElement el)
    {
        if (KindOf(el, el.Name.LocalName) is not { } kind) return;
        var key = (string?)el.Attribute("key");
        var what = $"{kind.Name} '{key}'";
        if (string.IsNullOrEmpty(key))
        {
            Error(el, kind.Name, "an entry needs a key attribute");
            return;
        }
        Def? definition = null;
        var typeName = (string?)el.Attribute("type");
        Type? type = typeName is null ? null : DefinitionType(el, what, typeName, kind.DefinitionType);
        if (typeName is not null && type is null) return;
        if ((string?)el.Attribute("parent") is { } parentKey)
        {
            if (!registry.TryGet(kind.Name, parentKey, out var parent))
            {
                Error(el, what, $"unknown parent {kind.Name} '{parentKey}' (a parent must be defined before the entries that name it)");
                return;
            }
            var from = parent.Definition;
            if (type is not null && !from.GetType().IsAssignableFrom(type))
            {
                Error(el, what, $"type {type.Name} is not a {from.GetType().Name}, the parent's type");
                return;
            }
            try
            {
                if (type is null) definition = (Def)walker.Copy(from)!;
                else
                {
                    definition = New(el, what, type);
                    if (definition is not null) walker.CopyInto(from, definition);
                }
            }
            catch (InvalidOperationException e)
            {
                Error(el, what, $"cannot copy the parent: {e.Message}");
                return;
            }
        }
        else definition = New(el, what, type ?? kind.DefinitionType);
        if (definition is null) return;
        ApplyMembers(el, definition, what, "", "key", "parent", "type");
        try { registry.Define(kind.Name, key, definition, owner); }
        catch (RegistryException e) { Error(el, what, e.Message); }
    }

    void ApplyUpdate(XElement el)
    {
        var kindName = (string?)el.Attribute("kind");
        var key = (string?)el.Attribute("key");
        if (string.IsNullOrEmpty(kindName) || string.IsNullOrEmpty(key))
        {
            Error(el, "Update", "an <Update> needs kind and key attributes");
            return;
        }
        if (KindOf(el, kindName) is not { } kind) return;
        if (!registry.TryGet(kind.Name, key, out var entry))
        {
            Error(el, "Update", $"unknown {kind.Name} '{key}'");
            return;
        }
        ApplyMembers(el, entry.Definition, $"{kind.Name} '{key}'", "", "kind", "key");
    }

    RegistryKind? KindOf(XElement el, string name)
    {
        var hits = registry.Kinds.Where(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (hits.Count == 1) return hits[0];
        if (hits.Count > 1 && hits.Find(k => k.Name == name) is { } exact) return exact;
        Error(el, name, hits.Count == 0 ? $"unknown registry kind '{name}'" : $"the kind name '{name}' is ambiguous");
        return null;
    }

    Type? DefinitionType(XElement el, string what, string name, Type required)
    {
        var t = resolveType(name);
        if (t is null) Error(el, what, $"unknown type '{name}'");
        else if (!required.IsAssignableFrom(t)) Error(el, what, $"type {t.Name} is not a {required.Name}");
        else return t;
        return null;
    }

    Def? New(XElement el, string what, Type type)
    {
        if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null)
        {
            Error(el, what, $"{type.Name} cannot be created (abstract, or no public constructor without parameters): name a parent or a type");
            return null;
        }
        return (Def)Activator.CreateInstance(type)!;
    }

    // ---- members ----

    /// <summary>
    /// Sets the members an element states on an object: its attributes (but the <c>reserved</c> ones) and child elements.
    /// </summary>
    void ApplyMembers(XElement el, object target, string what, string path, params string[] reserved)
    {
        var members = walker.MembersOf(target.GetType());
        foreach (var a in el.Attributes())
        {
            if (a.IsNamespaceDeclaration || a.Name.Namespace != XNamespace.None || reserved.Contains(a.Name.LocalName)) continue;
            if (Member(a, members, target, what, path, a.Name.LocalName) is { } m)
                SetText(a, target, m, a.Value, what, Join(path, m.Name));
        }
        foreach (var child in el.Elements())
            if (Member(child, members, target, what, path, child.Name.LocalName) is { } m)
                SetElement(child, target, m, what, Join(path, m.Name));
        if (el.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
            Error(el, what, path.Length == 0 ? "text in an element of members" : $"{path}: text in an element of members");
    }

    DefWalker.Member? Member(XObject at, DefWalker.Member[] members, object target, string what, string path, string name)
    {
        var hits = members.Where(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (hits.Count > 1 && hits.Find(m => m.Name == name) is { } exact) return exact;
        if (hits.Count == 1) return hits[0];
        Error(at, what, $"{Join(path, name)}: {(hits.Count == 0 ? "no such member of" : "ambiguous member of")} {target.GetType().Name}");
        return null;
    }

    void SetText(XObject at, object target, DefWalker.Member m, string text, string what, string path)
    {
        var type = m.Property.PropertyType;
        if (!IsLeafType(type))
        {
            Error(at, what, $"{path}: a {Describe(type)} is written as a child element, not as an attribute");
            return;
        }
        if (!m.Settable)
        {
            Error(at, what, $"{path}: the member is read-only");
            return;
        }
        if (ParseLeaf(at, text, type, what, path, out var value)) Set(at, target, m, value, what, path);
    }

    void SetElement(XElement el, object target, DefWalker.Member m, string what, string path)
    {
        var type = m.Property.PropertyType;
        if (IsLeafType(type))
        {
            if (el.HasElements || el.HasAttributes)
                Error(el, what, $"{path}: a {Describe(type)} is written as text");
            else SetText(el, target, m, el.Value, what, path);
            return;
        }
        var current = m.Property.GetValue(target);
        if (!m.Settable)
        {
            if (current is null) Error(el, what, $"{path}: the member is read-only and empty");
            else ReadInto(el, current, what, path);
            return;
        }
        if (ReadValue(el, type, current, what, path, out var value)) Set(el, target, m, value, what, path);
    }

    void Set(XObject at, object target, DefWalker.Member m, object? value, string what, string path)
    {
        try { m.Property.SetValue(target, value); }
        catch (TargetInvocationException e) { Error(at, what, $"{path}: {e.InnerException?.Message ?? e.Message}"); }
    }

    /// <summary>
    /// A value of <c>type</c> read from an element: a slot use, a collection or a section filled (the existing one when it has
    /// the type, else a new one), or an immutable record built from its constructor.
    /// </summary>
    bool ReadValue(XElement el, Type type, object? existing, string what, string path, out object? value, params string[] reserved)
    {
        value = null;
        if (IsLeafType(type))
        {
            if (el.HasElements || el.Attributes().Any(a => !reserved.Contains(a.Name.LocalName)))
            {
                Error(el, what, $"{path}: a {Describe(type)} is written as text");
                return false;
            }
            return ParseLeaf(el, el.Value, type, what, path, out value);
        }
        var concrete = type;
        if ((string?)el.Attribute("type") is { } typeName && !reserved.Contains("type"))
        {
            if (DefinitionType(el, what, typeName, type) is not { } t) return false;
            concrete = t;
            reserved = reserved.Append("type").ToArray();
        }
        if (concrete == typeof(SlotUse))
        {
            value = ReadSlotUse(el, what, path, reserved);
            return value is not null;
        }
        bool fillable = typeof(Freezable).IsAssignableFrom(concrete) || typeof(IDefCollection).IsAssignableFrom(concrete) || typeof(IDefMap).IsAssignableFrom(concrete);
        if (fillable)
        {
            if (existing is null || existing.GetType() != concrete)
            {
                if (concrete.IsAbstract || concrete.GetConstructor(Type.EmptyTypes) is null)
                {
                    Error(el, what, $"{path}: {concrete.Name} cannot be created (abstract, or no public constructor without parameters){(concrete == type ? ": name a type" : "")}");
                    return false;
                }
                existing = Activator.CreateInstance(concrete)!;
            }
            ReadInto(el, existing, what, path, reserved);
            value = existing;
            return true;
        }
        return ConstructRecord(el, concrete, existing, what, path, reserved, out value);
    }

    void ReadInto(XElement el, object target, string what, string path, params string[] reserved)
    {
        switch (target)
        {
            case SlotUse:
                Error(el, what, $"{path}: a slot use is replaced as a whole; its member must be settable");
                return;
            case IDefCollection list:
                ReadList(el, list, what, path, reserved);
                return;
            case IDefMap map:
                ReadMap(el, map, what, path, reserved);
                return;
            default:
                ApplyMembers(el, target, what, path, reserved.Append("type").ToArray());
                return;
        }
    }

    SlotUse? ReadSlotUse(XElement el, string what, string path, string[] reserved)
    {
        if ((string?)el.Attribute("use") is not { Length: > 0 } name)
        {
            Error(el, what, $"{path}: a slot use needs a use attribute naming the code");
            return null;
        }
        return ReadSlotUseBody(el, name, what, path, reserved.Append("use").ToArray());
    }

    /// <summary>
    /// A slot use named <paramref name="name"/>: the element's attributes (but <paramref name="reserved"/>) its parameters, its
    /// child elements its children (each named by its element, recursively), where it stands its <see cref="SlotUse.Source"/>.
    /// </summary>
    SlotUse ReadSlotUseBody(XElement el, string name, string what, string path, string[] reserved)
    {
        if (el.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
            Error(el, what, $"{path}: a slot use takes its parameters as attributes and its children as elements, no text");
        var use = new SlotUse { Use = name, Source = $"{file}:{Line(el)}" };
        foreach (var a in el.Attributes())
            if (!a.IsNamespaceDeclaration && !reserved.Contains(a.Name.LocalName))
                use.SetParameter(a.Name.LocalName, a.Value);
        int i = 0;
        foreach (var child in el.Elements())
            use.Children.Add(ReadSlotUseBody(child, child.Name.LocalName, what, $"{path}[{i++}]", Array.Empty<string>()));
        return use;
    }

    // ---- collections ----

    enum ListForm { Items, Edits }

    bool ListFormOf(XElement el, string what, string path, string[] reserved, out ListForm form)
    {
        form = ListForm.Items;
        foreach (var a in el.Attributes())
            if (!a.IsNamespaceDeclaration && !reserved.Contains(a.Name.LocalName))
            {
                Error(a, what, $"{path}: a list or map takes no attribute {a.Name.LocalName}");
                return false;
            }
        if (el.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
        {
            Error(el, what, $"{path}: a list or map holds child elements, not text");
            return false;
        }
        var children = el.Elements().ToList();
        int edits = children.Count(c => c.Name.LocalName is "Add" or "Remove");
        if (edits > 0 && edits < children.Count)
        {
            Error(el, what, $"{path}: items and <Add>/<Remove> in one list");
            return false;
        }
        form = edits > 0 ? ListForm.Edits : ListForm.Items;
        return true;
    }

    void ReadList(XElement el, IDefCollection list, string what, string path, string[] reserved)
    {
        if (!ListFormOf(el, what, path, reserved, out var form)) return;
        if (form == ListForm.Items) Clear(el, list.Clear, what, path);
        int i = form == ListForm.Items ? 0 : list.Cast<object?>().Count();
        foreach (var child in el.Elements())
        {
            if (child.Name.LocalName == "Remove")
            {
                if (Matcher(child, list.ItemType, what, path) is not { } match) continue;
                int removed;
                try { removed = list.RemoveItems(match); }
                catch (RegistryFrozenException e)
                {
                    Error(child, what, $"{path}: {e.Message}");
                    continue;
                }
                if (removed == 0) Error(child, what, $"{path}: <Remove> matches no item");
                continue;
            }
            var itemPath = $"{path}[{i++}]";
            object? item;
            // an item of a UseList without a use attribute is named by its element (<Rows><Bar value="{Yeast}"/></Rows>)
            if (list is UseList && child.Name.LocalName != "Add" && child.Attribute("use") is null)
                item = ReadSlotUseBody(child, child.Name.LocalName, what, itemPath, Array.Empty<string>());
            else if (!ReadValue(child, list.ItemType, null, what, itemPath, out item)) continue;
            if (item is null && list.ItemType.IsValueType && Nullable.GetUnderlyingType(list.ItemType) is null)
            {
                Error(child, what, $"{itemPath}: an empty item");
                continue;
            }
            try { list.AddItem(item); }
            catch (Exception e) when (e is RegistryFrozenException or InvalidCastException) { Error(child, what, $"{itemPath}: {e.Message}"); }
        }
    }

    void ReadMap(XElement el, IDefMap map, string what, string path, string[] reserved)
    {
        if (!ListFormOf(el, what, path, reserved, out var form)) return;
        if (form == ListForm.Items) Clear(el, map.Clear, what, path);
        foreach (var child in el.Elements())
        {
            if ((string?)child.Attribute("key") is not { Length: > 0 } key)
            {
                Error(child, what, $"{path}: a map entry needs a key attribute");
                continue;
            }
            var keyPath = $"{path}[{key}]";
            var keyRef = TypedRef(map.KeyType, key);
            Note(keyRef, child, what, keyPath);
            if (child.Name.LocalName == "Remove")
            {
                if (child.HasElements || child.Attributes().Count() > 1) Error(child, what, $"{keyPath}: <Remove> states only the key");
                else if (!map.RemoveItem(ResolvedNow(keyRef))) Error(child, what, $"{keyPath}: <Remove> matches no entry");
                continue;
            }
            if (!ReadValue(child, map.ValueType, null, what, keyPath, out var value, "key")) continue;
            try { map.SetItem(keyRef, value); }
            catch (Exception e) when (e is RegistryFrozenException or InvalidCastException) { Error(child, what, $"{keyPath}: {e.Message}"); }
        }
    }

    void Clear(XElement el, Action clear, string what, string path)
    {
        try { clear(); }
        catch (RegistryFrozenException e) { Error(el, what, $"{path}: {e.Message}"); }
    }

    /// <summary>
    /// What a <c>&lt;Remove&gt;</c> matches: for scalar or reference items the item its text names; otherwise the items whose
    /// members equal every attribute it states.
    /// </summary>
    Predicate<object?>? Matcher(XElement el, Type itemType, string what, string path)
    {
        if (IsLeafType(itemType))
        {
            if (el.HasElements || el.HasAttributes)
            {
                Error(el, what, $"{path}: <Remove> of a {Describe(itemType)} is its text");
                return null;
            }
            if (!ParseLeaf(el, el.Value, itemType, what, path, out var wanted, note: false)) return null;
            var w = wanted is Ref r ? ResolvedNow(r) : wanted;
            return item => Same(item, w);
        }
        if (el.HasElements || !el.HasAttributes)
        {
            Error(el, what, $"{path}: <Remove> of a {Describe(itemType)} states the members to match as attributes");
            return null;
        }
        var tests = new List<(PropertyInfo Property, object? Value)>();
        var properties = itemType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var a in el.Attributes())
        {
            var p = properties.FirstOrDefault(x => string.Equals(x.Name, a.Name.LocalName, StringComparison.OrdinalIgnoreCase));
            if (p is null || !IsLeafType(p.PropertyType))
            {
                Error(a, what, $"{path}.{a.Name.LocalName}: {(p is null ? "no such member of" : "not a scalar member of")} {itemType.Name}");
                return null;
            }
            if (!ParseLeaf(a, a.Value, p.PropertyType, what, $"{path}.{p.Name}", out var v, note: false)) return null;
            tests.Add((p, v is Ref r ? ResolvedNow(r) : v));
        }
        return item => item is not null && tests.All(t => Same(t.Property.GetValue(item), t.Value));
    }

    static bool Same(object? a, object? b) =>
        a is Ref ra ? ra.SameTarget(b as Ref) : Equals(a, b);

    /// <summary>
    /// The reference as a reference to its entry when the entry exists already (so it matches a reference made by original
    /// id), else as it is.
    /// </summary>
    Ref ResolvedNow(Ref r)
    {
        if (r.IsResolved || r.Key is null) return r;
        foreach (var k in Candidates(r))
            if (registry.TryGet(k.Name, r.Key, out var e) && (r.TargetType is null || r.TargetType.IsInstanceOfType(e.Definition)))
                return r.TargetType is { } t
                    ? (Ref)typeof(Ref<>).MakeGenericType(t).GetMethod(nameof(Ref.To), BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
                        new[] { typeof(RegistryEntry) })!.Invoke(null, new object[] { e })!
                    : Ref.To(e);
        return r;
    }

    // ---- records ----

    /// <summary>
    /// What an element states of an immutable record: the parameters of its widest public constructor, then the properties with a
    /// public setter (<c>init</c>) it has besides (<c>SacrificeEffect.Good</c>). Empty for a type without such a constructor.
    /// </summary>
    internal static List<RecordMember> RecordMembers(Type type)
    {
        var members = new List<RecordMember>();
        var ctor = RecordConstructor(type);
        if (ctor is null) return members;
        const BindingFlags Any = BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase;
        foreach (var p in ctor.GetParameters()) members.Add(new RecordMember(p.Name!, p.ParameterType, p, type.GetProperty(p.Name!, Any)));
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.MetadataToken))
            if (p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0
                && !members.Exists(m => string.Equals(m.Name, p.Name, StringComparison.OrdinalIgnoreCase)))
                members.Add(new RecordMember(p.Name, p.PropertyType, null, p));
        return members;
    }

    /// <summary>
    /// A member of an immutable record: a constructor's parameter, or (<paramref name="Parameter"/> null) a property set after it.
    /// </summary>
    internal sealed record RecordMember(string Name, Type Type, ParameterInfo? Parameter, PropertyInfo? Property);

    static ConstructorInfo? RecordConstructor(Type type) =>
        type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault() is { } c && c.GetParameters().Length > 0 ? c : null;

    /// <summary>
    /// An immutable record (<c>GoodAmount</c>, <c>Position</c>) built with its widest public constructor: each member
    /// (<see cref="RecordMembers"/>) from the attribute or child of its name, else from the replaced value's member of that name,
    /// else its default.
    /// </summary>
    bool ConstructRecord(XElement el, Type type, object? existing, string what, string path, string[] reserved, out object? value)
    {
        value = null;
        if (RecordConstructor(type) is not { } ctor)
        {
            Error(el, what, $"{path}: a {Describe(type)} cannot be read from XML");
            return false;
        }
        var ps = RecordMembers(type);
        var args = new object?[ps.Count];
        var stated = new bool[ps.Count];
        bool ok = true;
        int Index(XObject at, string name)
        {
            int i = ps.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (i < 0) Error(at, what, $"{path}.{name}: no such member of {type.Name}");
            else if (stated[i]) Error(at, what, $"{path}.{name}: stated twice");
            else return i;
            ok = false;
            return -1;
        }
        foreach (var a in el.Attributes())
        {
            if (a.IsNamespaceDeclaration || reserved.Contains(a.Name.LocalName)) continue;
            int i = Index(a, a.Name.LocalName);
            if (i < 0) continue;
            stated[i] = true;
            var p = ps[i];
            if (!IsLeafType(p.Type))
            {
                Error(a, what, $"{path}.{p.Name}: a {Describe(p.Type)} is written as a child element");
                ok = false;
            }
            else if (ParseLeaf(a, a.Value, p.Type, what, $"{path}.{p.Name}", out var v)) args[i] = v;
            else ok = false;
        }
        foreach (var child in el.Elements())
        {
            int i = Index(child, child.Name.LocalName);
            if (i < 0) continue;
            stated[i] = true;
            var p = ps[i];
            if (ReadValue(child, p.Type, ExistingMember(existing, p.Name), what, $"{path}.{p.Name}", out var v)) args[i] = v;
            else ok = false;
        }
        if (!ok) return false;
        bool replaces = existing is not null && existing.GetType() == type;
        for (int i = 0; i < ps.Count; i++)
        {
            if (stated[i]) continue;
            if (replaces && ps[i].Property is { } prop)
            {
                args[i] = prop.GetValue(existing);
                stated[i] = true;
            }
            else if (ps[i].Parameter is { } parameter)
                args[i] = parameter.HasDefaultValue ? parameter.DefaultValue : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null;
        }
        int parameters = ctor.GetParameters().Length;
        value = ctor.Invoke(args[..parameters]);
        // the properties beside the constructor; one that nothing states keeps what the constructor left
        for (int i = parameters; i < ps.Count; i++)
            if (stated[i]) ps[i].Property!.SetValue(value, args[i]);
        return true;
    }

    static object? ExistingMember(object? existing, string name) =>
        existing?.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)?.GetValue(existing);

    // ---- scalars and references ----

    internal static bool IsLeafType(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        return t == typeof(string) || t.IsPrimitive || t.IsEnum || t == typeof(decimal) || typeof(Ref).IsAssignableFrom(t);
    }

    bool ParseLeaf(XObject at, string text, Type type, string what, string path, out object? value, bool note = true)
    {
        value = null;
        var nullable = Nullable.GetUnderlyingType(type);
        var t = nullable ?? type;
        if (t == typeof(string))
        {
            value = text;
            return true;
        }
        var s = text.Trim();
        if (typeof(Ref).IsAssignableFrom(t))
        {
            if (s.Length == 0) return true;
            Ref r;
            if (t == typeof(Ref))
            {
                int colon = s.IndexOf(':');
                if (colon <= 0 || colon == s.Length - 1)
                    return Fail(at, what, path, $"\"{s}\" is not a reference: an untyped reference is kind:key");
                var kind = s[..colon];
                if (!registry.TryGetKind(kind, out _)) return Fail(at, what, path, $"unknown registry kind '{kind}'");
                r = Ref.ByKey(kind, s[(colon + 1)..]);
            }
            else r = TypedRef(t.GetGenericArguments()[0], s);
            if (note) Note(r, at, what, path);
            value = r;
            return true;
        }
        if (s.Length == 0 && nullable is not null) return true;
        var inv = CultureInfo.InvariantCulture;
        bool ok;
        object? v = null;
        if (t == typeof(bool))
        {
            ok = s is "1" or "0" || bool.TryParse(s, out _);
            if (ok) v = s == "1" || (s != "0" && bool.Parse(s));
        }
        else if (t.IsEnum)
        {
            ok = Enum.TryParse(t, s, ignoreCase: true, out v) && (char.IsDigit(s[0]) || s[0] == '-' || Enum.IsDefined(t, v!) || s.Contains(','));
        }
        else if (t == typeof(float))
        {
            ok = float.TryParse(s, NumberStyles.Float, inv, out var f);
            v = f;
        }
        else if (t == typeof(double))
        {
            ok = double.TryParse(s, NumberStyles.Float, inv, out var d);
            v = d;
        }
        else if (t == typeof(decimal))
        {
            ok = decimal.TryParse(s, NumberStyles.Float, inv, out var m);
            v = m;
        }
        else if (t == typeof(char))
        {
            ok = text.Length == 1;
            v = ok ? text[0] : null;
        }
        else
        {
            // integers: decimal, or hexadecimal with 0x (the original's ids)
            bool hex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            ok = hex
                ? ulong.TryParse(s[2..], NumberStyles.HexNumber, inv, out var u) && TryInteger(unchecked((long)u), t, hexBits: true, out v)
                : long.TryParse(s, NumberStyles.Integer, inv, out var l) && TryInteger(l, t, hexBits: false, out v);
        }
        if (!ok) return Fail(at, what, path, $"\"{text}\" is not a valid {Describe(type)}");
        value = v;
        return true;
    }

    /// <summary>
    /// An integer of type <c>t</c>; a hexadecimal value takes the type's bits (<c>0xffffffff</c> is −1 for an int).
    /// </summary>
    static bool TryInteger(long l, Type t, bool hexBits, out object? v)
    {
        v = null;
        try
        {
            v = hexBits
                ? Type.GetTypeCode(t) switch
                {
                    TypeCode.Int32 => unchecked((int)checked((uint)l)),
                    TypeCode.Int16 => unchecked((short)checked((ushort)l)),
                    TypeCode.SByte => unchecked((sbyte)checked((byte)l)),
                    _ => Convert.ChangeType(l, t, CultureInfo.InvariantCulture),
                }
                : Convert.ChangeType(l, t, CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception e) when (e is OverflowException or InvalidCastException) { return false; }
    }

    bool Fail(XObject at, string what, string path, string message)
    {
        Error(at, what, $"{path}: {message}");
        return false;
    }

    static Ref TypedRef(Type target, string key) =>
        (Ref)typeof(Ref<>).MakeGenericType(target).GetMethod(nameof(Ref<Def>.ByKey), new[] { typeof(string) })!.Invoke(null, new object[] { key })!;

    void Note(Ref r, XObject at, string what, string path) => references.Add((r, $"{file}:{Line(at)}", $"{what}: {path}"));

    IEnumerable<RegistryKind> Candidates(Ref r) =>
        r.Kinds.Count > 0
            ? r.Kinds.Where(k => registry.TryGetKind(k, out _)).Select(registry.Kind)
            : r.TargetType is { } t ? registry.KindsOf(t) : Enumerable.Empty<RegistryKind>();

    /// <summary>
    /// Every reference the files made names an entry by now.
    /// </summary>
    void CheckReferences()
    {
        foreach (var (r, source, where) in references)
        {
            if (r.IsResolved || r.Key is null) continue;
            bool found = Candidates(r).Any(k => registry.TryGet(k.Name, r.Key, out var e) && (r.TargetType is null || r.TargetType.IsInstanceOfType(e.Definition)));
            if (!found)
                errors.Error(owner, $"{where}: unknown {(r.Kinds.Count > 0 ? string.Join(" or ", r.Kinds) : r.TargetType?.Name ?? "entry")} '{r.Key}'", source);
        }
    }

    // ---- errors ----

    static int Line(XObject? at) => at is IXmlLineInfo li && li.HasLineInfo() ? li.LineNumber : 0;

    void Error(XObject? at, string what, string message) =>
        errors.Error(owner, what.Length == 0 ? message : $"{what}: {message}", $"{file}:{Line(at)}");

    static string Join(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";

    static string Describe(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Ref<>)) return $"reference to a {t.GetGenericArguments()[0].Name}";
        if (t == typeof(Ref)) return "reference";
        return t.Name switch
        {
            "Int32" => "int",
            "Single" => "float",
            "Boolean" => "bool",
            "String" => "string",
            _ => t.Name,
        };
    }
}
