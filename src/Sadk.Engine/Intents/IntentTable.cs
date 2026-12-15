using System.Reflection;
using System.Xml.Linq;

namespace Sadk.Engine.Intents;

public enum IntentKind { Mode, Overlay, Handler, Event }

/// <summary>
/// A declared intent: a mode, overlay or handler (each answers its own id) or an event (which listeners react to).
/// </summary>
public sealed class IntentDeclaration
{
    public required string Id { get; init; }
    public required IntentKind Kind { get; init; }
    public required string Owner { get; init; }
    public IReadOnlyList<ParamDeclaration> Params { get; init; } = Array.Empty<ParamDeclaration>();

    /// <summary>
    /// Takes parameters it does not declare without a warning (a handler method taking a plain <c>Intent</c>).
    /// </summary>
    public bool Open { get; init; }
    public bool Modal { get; init; }
    public bool Keep { get; init; }

    /// <summary>
    /// Where it was declared: <c>intents.xml</c> or the attribute's class or method.
    /// </summary>
    public string Source { get; init; } = "";

    /// <summary>
    /// The code: a mode's or overlay's class, a handler's method.
    /// </summary>
    public Type? Class { get; init; }
    public MethodInfo? Method { get; init; }

    public string? Param(string name) => Params.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Name;
}

/// <summary>
/// A condition of a listener: <c>name=value</c> or <c>name!=value</c>; a missing parameter counts as empty text.
/// </summary>
public sealed record IntentCondition(string Name, bool Equal, string Value)
{
    public bool Holds(Intent i) => (Intent.Text(i.Params.GetValueOrDefault(Name)) == Value) == Equal;
    public override string ToString() => $"{Name}{(Equal ? "=" : "!=")}{Value}";
}

/// <summary>
/// A listener: reacts to an event by emitting an intent or running a method.
/// </summary>
public sealed class IntentListener
{
    public string? Id { get; init; }
    public required string Event { get; init; }
    public IReadOnlyList<IntentCondition> When { get; init; } = Array.Empty<IntentCondition>();
    public string? Emit { get; init; }
    public IReadOnlyList<(string Name, string Value)> Set { get; init; } = Array.Empty<(string, string)>();
    public MethodInfo? Method { get; init; }
    public required string Owner { get; init; }

    /// <summary>
    /// Position over all mods: load order, then document order; a later listener wins a mode switch over an earlier one.
    /// </summary>
    public int Order { get; init; }
    public string Source { get; init; } = "";
    public bool Conditional => When.Count > 0;
    public string Name => Id ?? $"{Owner}: On {Event} #{Order % 100_000}";
}

/// <summary>
/// A route: an intent goes to another target than its own.
/// </summary>
public sealed record IntentRoute(string Key, string To, string Owner, string Source);

/// <summary>
/// What the table reads of a mod: its code (for attributes and bindings), its <c>intents.xml</c>, what it may emit.
/// </summary>
public sealed record IntentSource(string ModId, IReadOnlyList<Assembly> Code, XDocument? File, IReadOnlyCollection<string> Dependencies, bool ClientCodeMissing = false);

/// <summary>
/// The intents of a mod set (docs/remake/mods.md §11a). Each mod's attributes and <c>intents.xml</c> become one document
/// of that mod (the same id twice within a mod is an error); the mods' documents are merged in load order (a later
/// mod's listener of the same id or route of the same key replaces the earlier one, <c>remove="true"</c> takes it away),
/// the merged document is patched like any presentation document (<c>&lt;Patch file="intents.xml"&gt;</c>), and the result is
/// checked and bound to the code.
/// <code><![CDATA[
/// <Intents>
///   <Modes><Mode id="mod.screen" class="Mod.ScreenMode"><Param name="map" type="string" required="true"/></Mode></Modes>
///   <Overlays><Overlay id="mod.panel" class="Mod.Panel" modal="false" keep="false"/></Overlays>
///   <Handlers><Handler id="mod.do" method="Mod.Entry::Do"/></Handlers>
///   <Events><Event id="mod.done"><Param name="ok" type="bool"/></Event></Events>
///   <Listeners>
///     <On id="mod.afterMatch" event="core.game.matchended" when="type=network" emit="mod.screen"><Set name="map" value="x"/></On>
///   </Listeners>
///   <Routes><Route key="other.screen" to="mod.screen"/></Routes>
/// </Intents>
/// ]]></code>
/// <para>
/// Problems in a mod's own declarations are errors (the mod set does not load); a listener or route that names
/// something nobody declares is a warning and is left out.
/// </para>
/// </summary>
public sealed class IntentTable
{
    public const string FileName = "intents.xml";
    public const string Engine = EngineIds.Owner;

    static readonly (string Group, string Element, IntentKind? Kind)[] Groups =
    {
        ("Modes", "Mode", IntentKind.Mode), ("Overlays", "Overlay", IntentKind.Overlay), ("Handlers", "Handler", IntentKind.Handler),
        ("Events", "Event", IntentKind.Event), ("Listeners", "On", null), ("Routes", "Route", null),
    };

    readonly Dictionary<string, IntentDeclaration> declarations = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<IntentListener>> listeners = new(StringComparer.Ordinal);
    readonly Dictionary<string, IntentRoute> routes = new(StringComparer.Ordinal);
    readonly HashSet<string> headlessMods = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, IntentDeclaration> Declarations => declarations;
    public IReadOnlyDictionary<string, IntentRoute> Routes => routes;
    public IEnumerable<IntentListener> Listeners => listeners.Values.SelectMany(l => l).OrderBy(l => l.Order);

    /// <summary>
    /// What the build found: the errors (the mod set does not load) and the warnings, each with its mod.
    /// </summary>
    public Diagnostics Diagnostics { get; } = new();

    /// <summary>
    /// The merged and patched document, for reports.
    /// </summary>
    public XDocument Document { get; private set; } = new(new XElement("Intents"));

    /// <summary>
    /// The engine's own intents (mods.md §11a): the game implements them.
    /// </summary>
    public static IReadOnlyList<IntentDeclaration> EngineIntents { get; } = new[]
    {
        new IntentDeclaration { Id = EngineIds.Start, Kind = IntentKind.Event, Owner = Engine, Source = Engine },
        new IntentDeclaration { Id = EngineIds.Quit, Kind = IntentKind.Handler, Owner = Engine, Source = Engine,
                                Params = new[] { new ParamDeclaration("code", "int", false, 0) } },
        new IntentDeclaration { Id = EngineIds.Close, Kind = IntentKind.Handler, Owner = Engine, Source = Engine,
                                Params = new[] { new ParamDeclaration("overlay", "string", true, null) } },
        new IntentDeclaration { Id = EngineIds.Mods, Kind = IntentKind.Mode, Owner = Engine, Source = Engine },
        new IntentDeclaration { Id = EngineIds.Language, Kind = IntentKind.Handler, Owner = Engine, Source = Engine,
                                Params = new[] { new ParamDeclaration("code", "string", true, null) } },
        new IntentDeclaration { Id = EngineIds.Shell, Kind = IntentKind.Mode, Owner = Engine, Source = Engine,
                                Params = new[] { new ParamDeclaration("reason", "string", false, null) } },
        // the options over any mode: the game's own screen (language, graphics, window, mods' settings; tab picks the tab:
        // language, graphics, shadows, quality, window, mods), which a mod may route to its own (core.game: the original's
        // options panel, its tab a group)
        new IntentDeclaration { Id = EngineIds.Options, Kind = IntentKind.Overlay, Owner = Engine, Source = Engine, Modal = true,
                                Params = new[] { new ParamDeclaration("tab", "string", false, null) } },
        new IntentDeclaration { Id = EngineIds.MapCode, Kind = IntentKind.Overlay, Owner = Engine, Source = Engine, Modal = true },
        new IntentDeclaration { Id = EngineIds.Message, Kind = IntentKind.Overlay, Owner = Engine, Source = Engine, Modal = true,
                                Params = new[] { new ParamDeclaration("title", "string", false, null), new ParamDeclaration("text", "string", true, null) } },
        new IntentDeclaration { Id = EngineIds.Update, Kind = IntentKind.Overlay, Owner = Engine, Source = Engine, Modal = true,
                                Params = new[] { new ParamDeclaration("tag", "string", false, null) } },
    };

    public static IntentTable Build(IReadOnlyList<IntentSource> mods, Action<XDocument>? patch = null)
    {
        var t = new IntentTable();
        foreach (var e in EngineIntents) t.declarations[e.Id] = e;
        var merged = new XElement("Intents", Groups.Select(g => new XElement(g.Group)));
        foreach (var m in mods)
        {
            if (m.ClientCodeMissing) t.headlessMods.Add(m.ModId);
            var own = t.ModDocument(m);
            t.MergeInto(merged, own, m.ModId);
        }
        t.Document = new XDocument(merged);
        patch?.Invoke(t.Document);
        var byId = mods.ToDictionary(m => m.ModId, StringComparer.Ordinal);
        t.Read(t.Document.Root!, byId);
        return t;
    }

    // ---- a mod's own document: attributes and intents.xml -------------------------------------------------------

    XElement ModDocument(IntentSource m)
    {
        var doc = new XElement("Intents", Groups.Select(g => new XElement(g.Group)));
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string group, XElement e)
        {
            e.SetAttributeValue("mod", m.ModId);
            var key = KeyOf(e);
            if (key is not null)
            {
                var full = $"{e.Name.LocalName} {key}";
                if (seen.TryGetValue(full, out var first))
                {
                    Diagnostics.Error(m.ModId, $"{e.Name.LocalName} {key} is declared twice: in {first} and in {(string?)e.Attribute("source")}");
                    return;
                }
                seen[full] = (string?)e.Attribute("source") ?? "";
            }
            doc.Element(group)!.Add(e);
        }
        foreach (var asm in m.Code) FromCode(m.ModId, asm, Add);
        if (m.File?.Root is { } root)
        {
            if (root.Name.LocalName != "Intents") Diagnostics.Error(m.ModId, "the root element must be <Intents>", FileName);
            else
                foreach (var group in root.Elements())
                {
                    var g = Groups.FirstOrDefault(x => x.Group == group.Name.LocalName);
                    if (g.Group is null) { Diagnostics.Error(m.ModId, $"unknown group <{group.Name.LocalName}>", FileName); continue; }
                    foreach (var e in group.Elements())
                    {
                        if (e.Name.LocalName != g.Element) { Diagnostics.Error(m.ModId, $"<{e.Name.LocalName}> does not belong in <{g.Group}>", FileName); continue; }
                        var copy = new XElement(e);
                        copy.SetAttributeValue("source", FileName);
                        Add(g.Group, copy);
                    }
                }
        }
        return doc;
    }

    /// <summary>
    /// The key that makes an element replaceable: a declaration's or listener's id, a route's key.
    /// </summary>
    static string? KeyOf(XElement e) => e.Name.LocalName == "Route" ? (string?)e.Attribute("key") : (string?)e.Attribute("id");

    void FromCode(string mod, Assembly asm, Action<string, XElement> add)
    {
        foreach (var on in asm.GetCustomAttributes<OnAttribute>())
            add("Listeners", OnElement(on, null, $"assembly {asm.GetName().Name}"));
        foreach (var r in asm.GetCustomAttributes<RouteAttribute>())
            add("Routes", new XElement("Route", new XAttribute("key", r.Key), new XAttribute("to", r.To), new XAttribute("source", $"assembly {asm.GetName().Name}")));
        foreach (var type in AssemblyTypes.LoadableTypes(asm, p => Diagnostics.Error(mod, p)))
        {
            var name = type.FullName ?? type.Name;
            try
            {
                if (type.GetCustomAttribute<ModeAttribute>() is { } mode)
                {
                    var e = new XElement("Mode", new XAttribute("id", mode.Id), new XAttribute("class", name), new XAttribute("source", name));
                    e.Add(ParamElements(RecordOf(type, typeof(Mode<>))));
                    add("Modes", e);
                    if (mode.Replaces is { } r) add("Routes", new XElement("Route", new XAttribute("key", r), new XAttribute("to", mode.Id), new XAttribute("source", name)));
                }
                if (type.GetCustomAttribute<OverlayAttribute>() is { } overlay)
                {
                    var e = new XElement("Overlay", new XAttribute("id", overlay.Id), new XAttribute("class", name), new XAttribute("source", name));
                    if (overlay.Modal) e.SetAttributeValue("modal", "true");
                    if (overlay.Keep) e.SetAttributeValue("keep", "true");
                    e.Add(ParamElements(RecordOf(type, typeof(Overlay<>))));
                    add("Overlays", e);
                    if (overlay.Replaces is { } r) add("Routes", new XElement("Route", new XAttribute("key", r), new XAttribute("to", overlay.Id), new XAttribute("source", name)));
                }
                if (type.GetCustomAttribute<EventAttribute>() is { } ev)
                {
                    var e = new XElement("Event", new XAttribute("id", ev.Id), new XAttribute("source", name));
                    e.Add(ParamElements(type));
                    add("Events", e);
                }
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var where = $"{name}::{method.Name}";
                    if (method.GetCustomAttribute<HandlerAttribute>() is { } h)
                    {
                        var e = new XElement("Handler", new XAttribute("id", h.Id), new XAttribute("method", where), new XAttribute("source", where));
                        var ps = method.GetParameters();
                        if (ps.Length == 1 && ps[0].ParameterType == typeof(Intent)) e.SetAttributeValue("open", "true");
                        else if (ps.Length == 1) e.Add(ParamElements(ps[0].ParameterType));
                        add("Handlers", e);
                        if (h.Replaces is { } r) add("Routes", new XElement("Route", new XAttribute("key", r), new XAttribute("to", h.Id), new XAttribute("source", where)));
                    }
                    foreach (var on in method.GetCustomAttributes<OnAttribute>())
                        add("Listeners", OnElement(on, where, where));
                }
            }
            catch (InvalidDataException e) { Diagnostics.Error(mod, $"{name}: {e.Message}"); }
        }
    }

    static XElement OnElement(OnAttribute on, string? method, string source)
    {
        var e = new XElement("On", new XAttribute("event", on.Event), new XAttribute("source", source));
        if (on.Id is not null) e.SetAttributeValue("id", on.Id);
        if (on.When is not null) e.SetAttributeValue("when", on.When);
        if (on.Emit is not null) e.SetAttributeValue("emit", on.Emit);
        if (method is not null) e.SetAttributeValue("method", method);
        foreach (var s in on.Set ?? Array.Empty<string>())
        {
            var kv = s.Split('=', 2);
            e.Add(new XElement("Set", new XAttribute("name", kv[0].Trim()), new XAttribute("value", kv.Length > 1 ? kv[1] : "")));
        }
        return e;
    }

    /// <summary>
    /// <c>TParams</c> of a class deriving from <c>Mode&lt;TParams&gt;</c> or <c>Overlay&lt;TParams&gt;</c>; null when it takes no record.
    /// </summary>
    static Type? RecordOf(Type type, Type generic)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (t.IsGenericType && t.GetGenericTypeDefinition() == generic) return t.GetGenericArguments()[0];
        return null;
    }

    static IEnumerable<XElement> ParamElements(Type? record)
    {
        if (record is null) yield break;
        foreach (var p in IntentParams.Declare(record))
        {
            var e = new XElement("Param", new XAttribute("name", p.Name), new XAttribute("type", p.Type));
            if (p.Required) e.SetAttributeValue("required", "true");
            if (p.Default is not null) e.SetAttributeValue("default", Intent.Text(p.Default));
            yield return e;
        }
    }

    // ---- merging the mods' documents --------------------------------------------------------------------------

    void MergeInto(XElement merged, XElement own, string mod)
    {
        foreach (var (group, element, kind) in Groups)
        {
            var into = merged.Element(group)!;
            foreach (var e in own.Element(group)!.Elements().ToList())
            {
                var key = KeyOf(e);
                var existing = key is null ? null : into.Elements(element).FirstOrDefault(x => KeyOf(x) == key);
                bool remove = (bool?)e.Attribute("remove") ?? false;
                if (kind is not null)
                {
                    // a declaration: only under the mod's own name, once
                    if (key is null) { Diagnostics.Error(mod, $"<{element}> without id ({e.Attribute("source")?.Value})"); continue; }
                    if (!key.StartsWith(mod + ".", StringComparison.Ordinal))
                    {
                        Diagnostics.Error(mod, $"declares {key}, which is outside its own namespace \"{mod}.\" ({e.Attribute("source")?.Value})");
                        continue;
                    }
                    if (existing is not null || declarations.ContainsKey(key)) { Diagnostics.Error(mod, $"declares {key} a second time"); continue; }
                    into.Add(e);
                    continue;
                }
                // a listener or route: a later mod's element of the same id (key) replaces the earlier one
                if (existing is not null)
                {
                    if (remove) existing.Remove();
                    else existing.ReplaceWith(e);
                }
                else if (remove) Diagnostics.Warning(mod, $"removes the {element.ToLowerInvariant()} {key}, which no earlier mod has");
                else
                {
                    if (element == "On" && key is not null && !key.StartsWith(mod + ".", StringComparison.Ordinal))
                        Diagnostics.Error(mod, $"names a listener {key}, which is outside its own namespace and replaces nothing");
                    else into.Add(e);
                }
            }
        }
    }

    // ---- the table from the merged document --------------------------------------------------------------------

    void Read(XElement root, IReadOnlyDictionary<string, IntentSource> mods)
    {
        // declarations first: listeners and routes are checked against them
        foreach (var (group, element, kind) in Groups.Where(g => g.Kind is not null))
            foreach (var e in root.Elements(group).Elements(element))
                Declare(e, kind!.Value, mods);
        int position = 0;
        var order = mods.Keys.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, StringComparer.Ordinal);
        foreach (var e in root.Elements("Routes").Elements("Route")) Route(e);
        foreach (var e in root.Elements("Listeners").Elements("On")) Listen(e, order, mods, position++);
        foreach (var r in routes.Values) CheckDependency(r.Owner, r.To, $"the route of {r.Key}", mods);
        foreach (var l in Listeners) if (l.Emit is not null) CheckDependency(l.Owner, l.Emit, $"the listener {l.Name}", mods);
        foreach (var key in routes.Keys)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { key };
            for (var k = key; routes.TryGetValue(k, out var r); k = r.To)
                if (!seen.Add(r.To)) { Diagnostics.Warning("", $"the routes of {key} go round in a circle; they are followed once"); break; }
        }
    }

    void Declare(XElement e, IntentKind kind, IReadOnlyDictionary<string, IntentSource> mods)
    {
        var id = (string?)e.Attribute("id");
        var mod = (string?)e.Attribute("mod") ?? "?";
        var source = (string?)e.Attribute("source") ?? FileName;
        if (string.IsNullOrEmpty(id)) { Diagnostics.Error(mod, $"<{e.Name.LocalName}> without id ({source})"); return; }
        var ps = new List<ParamDeclaration>();
        foreach (var p in e.Elements("Param"))
        {
            var name = (string?)p.Attribute("name");
            var type = (string?)p.Attribute("type") ?? "string";
            if (name is null || !IntentParams.Types.Contains(type)) { Diagnostics.Error(mod, $"{id}: <Param> needs a name and a type of {string.Join(", ", IntentParams.Types)}"); continue; }
            object? def = null;
            if ((string?)p.Attribute("default") is { } d && !IntentParams.Convert(type, d, out def)) Diagnostics.Error(mod, $"{id}: the default \"{d}\" of {name} is no {type}");
            ps.Add(new ParamDeclaration(name.ToLowerInvariant(), type, (bool?)p.Attribute("required") ?? false, def));
        }
        Type? cls = null;
        MethodInfo? method = null;
        mods.TryGetValue(mod, out var src);
        if (kind is IntentKind.Mode or IntentKind.Overlay)
        {
            var className = (string?)e.Attribute("class");
            if ((string?)e.Attribute("layout") is not null) Diagnostics.Error(mod, $"{id}: layout= needs the UI format, which does not exist yet; give the class");
            else if (className is null) Diagnostics.Error(mod, $"{id}: a {kind.ToString().ToLowerInvariant()} needs its class");
            else if (src is not null && !src.ClientCodeMissing)
            {
                cls = FindType(src, className);
                var expected = kind == IntentKind.Mode ? typeof(Mode) : typeof(Overlay);
                if (cls is null) Diagnostics.Error(mod, $"{id}: class {className} not found in the mod's code");
                else if (!expected.IsAssignableFrom(cls) || cls.IsAbstract) Diagnostics.Error(mod, $"{id}: {className} is no concrete {expected.Name}");
                else CheckRecord(mod, id, ps, RecordOf(cls, kind == IntentKind.Mode ? typeof(Mode<>) : typeof(Overlay<>)));
            }
        }
        else if (kind == IntentKind.Handler)
        {
            var where = (string?)e.Attribute("method");
            if ((string?)e.Attribute("lua") is not null) Diagnostics.Error(mod, $"{id}: Lua handlers are not implemented yet; give the C# method");
            else if (where is null) Diagnostics.Error(mod, $"{id}: a handler needs its method (Namespace.Type::Method)");
            else if (src is not null && !src.ClientCodeMissing)
            {
                method = FindMethod(src, where);
                if (method is null) Diagnostics.Error(mod, $"{id}: method {where} not found in the mod's code");
                else if (!TakesIntentOrRecord(method, out var record)) Diagnostics.Error(mod, $"{id}: {where} must take nothing, an Intent or a parameter record");
                else CheckRecord(mod, id, ps, record);
            }
        }
        declarations[id] = new IntentDeclaration
        {
            Id = id, Kind = kind, Owner = mod, Params = ps, Source = source, Class = cls, Method = method,
            Open = (bool?)e.Attribute("open") ?? false, Modal = (bool?)e.Attribute("modal") ?? false, Keep = (bool?)e.Attribute("keep") ?? false,
        };
    }

    /// <summary>
    /// The declared parameters must be the record's (the drift check of mods.md §11a): same names and types.
    /// </summary>
    void CheckRecord(string mod, string id, List<ParamDeclaration> declared, Type? record)
    {
        if (record is null) return;
        List<ParamDeclaration> code;
        try { code = IntentParams.Declare(record); }
        catch (InvalidDataException x) { Diagnostics.Error(mod, $"{id}: {x.Message}"); return; }
        foreach (var c in code)
            if (declared.FirstOrDefault(d => d.Name == c.Name) is not { } d) Diagnostics.Error(mod, $"{id}: {record.Name} has {c.Name}, which the declaration lacks");
            else if (d.Type != c.Type) Diagnostics.Error(mod, $"{id}: {c.Name} is declared {d.Type} but {record.Name} takes {c.Type}");
        foreach (var d in declared.Where(d => code.All(c => c.Name != d.Name)))
            Diagnostics.Error(mod, $"{id}: the declaration has {d.Name}, which {record.Name} lacks");
    }

    static bool TakesIntentOrRecord(MethodInfo m, out Type? record)
    {
        record = null;
        var ps = m.GetParameters();
        if (ps.Length == 0) return true;
        if (ps.Length > 1) return false;
        if (ps[0].ParameterType == typeof(Intent)) return true;
        record = ps[0].ParameterType;
        return record.IsClass;
    }

    void Route(XElement e)
    {
        var key = (string?)e.Attribute("key");
        var to = (string?)e.Attribute("to");
        var mod = (string?)e.Attribute("mod") ?? "?";
        if (key is null || to is null) { Diagnostics.Error(mod, $"<Route> needs key and to ({e.Attribute("source")?.Value})"); return; }
        if (Missing(key, out var from) || Missing(to, out var target))
        {
            if (!Unchecked(key) && !Unchecked(to)) Diagnostics.Warning(mod, $"the route {key} → {to} names an intent nobody declares; left out");
            return;
        }
        if (from!.Kind == IntentKind.Event || target!.Kind == IntentKind.Event)
        {
            Diagnostics.Warning(mod, $"the route {key} → {to}: events are reacted to by listeners, not routed; left out");
            return;
        }
        routes[key] = new IntentRoute(key, to, mod, (string?)e.Attribute("source") ?? FileName);
    }

    void Listen(XElement e, IReadOnlyDictionary<string, int> order, IReadOnlyDictionary<string, IntentSource> mods, int position)
    {
        var mod = (string?)e.Attribute("mod") ?? "?";
        var ev = (string?)e.Attribute("event");
        var emit = (string?)e.Attribute("emit");
        var where = (string?)e.Attribute("method");
        var id = (string?)e.Attribute("id");
        var name = id ?? $"{mod}: On {ev}";
        if (ev is null) { Diagnostics.Error(mod, $"<On> without event ({e.Attribute("source")?.Value})"); return; }
        if ((emit is null) == (where is null)) { Diagnostics.Error(mod, $"the listener {name} needs exactly one of emit and method"); return; }
        if (Missing(ev, out var evDecl))
        {
            if (!Unchecked(ev)) Diagnostics.Warning(mod, $"the listener {name} reacts to {ev}, which nobody declares; left out");
            return;
        }
        if (evDecl!.Kind != IntentKind.Event) { Diagnostics.Warning(mod, $"the listener {name} reacts to {ev}, which is a {evDecl.Kind.ToString().ToLowerInvariant()}, not an event; left out"); return; }
        if (emit is not null && Missing(emit, out _))
        {
            if (!Unchecked(emit)) Diagnostics.Warning(mod, $"the listener {name} emits {emit}, which nobody declares; left out");
            return;
        }
        MethodInfo? method = null;
        if (where is not null)
        {
            if (!mods.TryGetValue(mod, out var src) || src.ClientCodeMissing) return;
            method = FindMethod(src, where);
            if (method is null) { Diagnostics.Error(mod, $"the listener {name}: method {where} not found in the mod's code"); return; }
            if (!TakesIntentOrRecord(method, out _) || (method.ReturnType != typeof(void) && method.ReturnType != typeof(Intent)))
            {
                Diagnostics.Error(mod, $"the listener {name}: {where} must take nothing, an Intent or the event's record and return nothing or an Intent");
                return;
            }
        }
        var when = new List<IntentCondition>();
        foreach (var part in ((string?)e.Attribute("when") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int ne = part.IndexOf("!=", StringComparison.Ordinal), eq = part.IndexOf('=');
            if (ne > 0) when.Add(new IntentCondition(part[..ne].Trim(), false, part[(ne + 2)..].Trim()));
            else if (eq > 0) when.Add(new IntentCondition(part[..eq].Trim(), true, part[(eq + 1)..].Trim()));
            else Diagnostics.Error(mod, $"the listener {name}: condition \"{part}\" is not name=value or name!=value");
        }
        var listener = new IntentListener
        {
            Id = id, Event = ev, When = when, Emit = emit, Method = method, Owner = mod, Source = (string?)e.Attribute("source") ?? FileName,
            Order = order.GetValueOrDefault(mod, -1) * 100_000 + position + 100_000,
            Set = e.Elements("Set").Select(s => ((string?)s.Attribute("name") ?? "", (string?)s.Attribute("value") ?? "")).ToList(),
        };
        if (!listeners.TryGetValue(ev, out var list)) listeners[ev] = list = new List<IntentListener>();
        list.Add(listener);
    }

    /// <summary>
    /// A mod that emits another mod's intent must name that mod among its dependencies (mods.md §11a).
    /// </summary>
    void CheckDependency(string emitter, string target, string what, IReadOnlyDictionary<string, IntentSource> mods)
    {
        if (!declarations.TryGetValue(target, out var d) || d.Owner == Engine || d.Owner == emitter) return;
        if (mods.TryGetValue(emitter, out var src) && !src.Dependencies.Contains(d.Owner))
            Diagnostics.Warning(emitter, $"{what} emits {target} of {d.Owner}, which {emitter} does not list as a dependency");
    }

    bool Missing(string id, out IntentDeclaration? d) => !declarations.TryGetValue(id, out d);

    /// <summary>
    /// An id under a mod whose client code was not loaded (a headless run): nothing can be said about it.
    /// </summary>
    bool Unchecked(string id) => headlessMods.Any(m => id.StartsWith(m + ".", StringComparison.Ordinal));

    static Type? FindType(IntentSource src, string name) =>
        src.Code.Select(a => a.GetType(name, throwOnError: false)).FirstOrDefault(t => t is not null);

    static MethodInfo? FindMethod(IntentSource src, string where)
    {
        var at = where.LastIndexOf("::", StringComparison.Ordinal);
        if (at <= 0) return null;
        var type = FindType(src, where[..at]);
        return type?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m => m.Name == where[(at + 2)..]);
    }

    // ---- lookups ------------------------------------------------------------------------------------------------

    public IntentDeclaration? Find(string id) => declarations.GetValueOrDefault(id);

    /// <summary>
    /// Where an intent goes: its routes followed (at most once round a circle), else its own declaration.
    /// </summary>
    public IntentDeclaration? Resolve(string key)
    {
        if (!declarations.TryGetValue(key, out var d)) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal) { key };
        while (routes.TryGetValue(d.Id, out var r) && seen.Add(r.To) && declarations.TryGetValue(r.To, out var next)) d = next;
        return d;
    }

    public IReadOnlyList<IntentListener> ListenersOf(string eventKey) =>
        listeners.TryGetValue(eventKey, out var l) ? l : Array.Empty<IntentListener>();

    /// <summary>
    /// The table as lines, for <c>validate-mods</c> and the log.
    /// </summary>
    public IEnumerable<string> Describe()
    {
        foreach (var d in declarations.Values.OrderBy(d => d.Id, StringComparer.Ordinal))
            yield return $"{d.Kind.ToString().ToLowerInvariant(),-8} {d.Id}"
                         + (d.Params.Count > 0 ? "(" + string.Join(", ", d.Params.Select(p => $"{p.Name}: {p.Type}{(p.Required ? "" : "?")}")) + ")" : "")
                         + (d.Modal ? " modal" : "") + (d.Keep ? " keep" : "")
                         + (Resolve(d.Id) is { } t && t.Id != d.Id ? $" → {t.Id}" : "")
                         + $"   [{d.Owner}, {d.Source}]";
        foreach (var l in Listeners)
            yield return $"listener {l.Name}: on {l.Event}{(l.Conditional ? " when " + string.Join(";", l.When) : "")} "
                         + (l.Emit is not null ? $"emit {l.Emit}" + (l.Set.Count > 0 ? " {" + string.Join(", ", l.Set.Select(s => $"{s.Name}={s.Value}")) + "}" : "") : $"run {l.Source}")
                         + $"   [{l.Owner}, {l.Source}]";
        foreach (var r in routes.Values.OrderBy(r => r.Key, StringComparer.Ordinal))
            yield return $"route    {r.Key} → {r.To}   [{r.Owner}, {r.Source}]";
    }
}
