using System.Globalization;
using System.Xml.Linq;

namespace Sadk.Engine.Modes;

public enum TargetKind { Mode, Handler, Event }

public sealed record ParamDeclaration(string Name, string Type, bool Required, object? Default);

/// A declared intent: a mode or handler (which answers its own id) or an event (which another mod routes).
public sealed record IntentDeclaration(string Key, TargetKind Kind, string Owner, IReadOnlyList<ParamDeclaration> Params);

public sealed record Target(TargetKind Kind, string Id);

/// The declarations and routes of a mod set (docs/remake/mods.md §11a): read from every mod's `modes.xml` (who
/// declared what, for the namespace rule) and from the merged and patched document (routes: a later mod's route of the
/// same key replaces an earlier one).
public sealed class ModeTable
{
    public const string FileName = "modes.xml";
    static readonly string[] Types = { "string", "int", "float", "bool" };

    readonly Dictionary<string, IntentDeclaration> declarations = new(StringComparer.Ordinal);
    readonly Dictionary<string, (Target Target, string Mod)> routes = new(StringComparer.Ordinal);
    readonly List<string> problems = new();

    public IReadOnlyDictionary<string, IntentDeclaration> Declarations => declarations;
    public IReadOnlyList<string> Problems => problems;

    /// `perMod`: each mod's own `modes.xml` (load order); `merged`: the merged and patched document.
    public static ModeTable Build(IEnumerable<(string ModId, XDocument Doc)> perMod, XDocument? merged)
    {
        var t = new ModeTable();
        foreach (var (mod, doc) in perMod)
            foreach (var e in doc.Root?.Elements() ?? Enumerable.Empty<XElement>())
            {
                var kind = e.Name.LocalName switch { "Mode" => TargetKind.Mode, "Handler" => TargetKind.Handler, "Intent" => TargetKind.Event, _ => (TargetKind?)null };
                if (kind is null) continue;
                var key = (string?)(kind == TargetKind.Event ? e.Attribute("key") : e.Attribute("id"));
                if (string.IsNullOrEmpty(key)) { t.problems.Add($"[{mod}] modes.xml: <{e.Name.LocalName}> without {(kind == TargetKind.Event ? "key" : "id")}"); continue; }
                if (!key.StartsWith(mod + ".", StringComparison.Ordinal))
                {
                    t.problems.Add($"[{mod}] declares {key}, which is outside its own namespace \"{mod}.\" (mods.md §11a.3)");
                    continue;
                }
                if (t.declarations.ContainsKey(key)) { t.problems.Add($"[{mod}] declares {key} twice"); continue; }
                t.declarations[key] = new IntentDeclaration(key, kind.Value, mod, t.Params(mod, key, e));
            }
        foreach (var engine in EngineIntents) t.declarations[engine.Key] = engine;
        // routes from the merged document: the merge rule already let a later mod's route of the same key win
        foreach (var r in merged?.Root?.Elements("Route") ?? Enumerable.Empty<XElement>())
        {
            var key = (string?)r.Attribute("key");
            var mode = (string?)r.Attribute("mode");
            var handler = (string?)r.Attribute("handler");
            if (key is null || (mode is null) == (handler is null)) { t.problems.Add($"modes.xml: <Route key=\"{key}\"> needs a key and exactly one of mode or handler"); continue; }
            t.routes[key] = (mode is not null ? new Target(TargetKind.Mode, mode) : new Target(TargetKind.Handler, handler!), (string?)r.Attribute("mod") ?? "");
        }
        return t;
    }

    /// The engine's own intents (mods.md §11a.3).
    public static readonly IntentDeclaration[] EngineIntents =
    {
        new("engine.start", TargetKind.Event, "engine", Array.Empty<ParamDeclaration>()),
        new("engine.quit", TargetKind.Event, "engine", Array.Empty<ParamDeclaration>()),
        new("engine.loadmods", TargetKind.Event, "engine", new[]
        {
            new ParamDeclaration("set", "string", true, null),      // mod ids, comma separated (with versions later)
            new ParamDeclaration("then", "string", false, null),    // the intent to emit afterwards, as text
        }),
    };

    List<ParamDeclaration> Params(string mod, string key, XElement e)
    {
        var list = new List<ParamDeclaration>();
        foreach (var p in e.Elements("Param"))
        {
            var name = (string?)p.Attribute("name");
            var type = (string?)p.Attribute("type") ?? "string";
            if (name is null || !Types.Contains(type)) { problems.Add($"[{mod}] {key}: <Param> needs a name and a type of {string.Join(", ", Types)}"); continue; }
            object? def = null;
            if ((string?)p.Attribute("default") is { } d && !TryConvert(type, d, out def))
                problems.Add($"[{mod}] {key}: default \"{d}\" of {name} is no {type}");
            list.Add(new ParamDeclaration(name, type, (bool?)p.Attribute("required") ?? false, def));
        }
        return list;
    }

    /// Where an intent goes: a route if one exists, else a mode or handler's own id, else nowhere (an event nobody
    /// routes).
    public Target? Resolve(string key)
    {
        if (routes.TryGetValue(key, out var r)) return r.Target;
        if (declarations.TryGetValue(key, out var d) && d.Kind != TargetKind.Event) return new Target(d.Kind, key);
        return null;
    }

    /// Checks a request against its declaration: undeclared intents and missing required parameters are errors,
    /// unknown parameters warnings; values are converted to the declared types and defaults filled in.
    public Intent Validate(string key, IReadOnlyDictionary<string, object?>? args, string emitter, List<string> warnings)
    {
        if (!declarations.TryGetValue(key, out var decl)) throw new InvalidOperationException($"[{emitter}] emits {key}, which no mod declares");
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var p in decl.Params)
        {
            if (args is not null && args.TryGetValue(p.Name, out var given) && given is not null)
            {
                if (!TryConvert(p.Type, given, out var v)) throw new InvalidOperationException($"[{emitter}] {key}: {p.Name} = {given} is no {p.Type}");
                values[p.Name] = v!;
            }
            else if (p.Default is not null) values[p.Name] = p.Default;
            else if (p.Required) throw new InvalidOperationException($"[{emitter}] {key}: the required parameter {p.Name} is missing");
        }
        if (args is not null)
            foreach (var name in args.Keys.Where(n => decl.Params.All(p => p.Name != n)))
                warnings.Add($"[{emitter}] {key}: unknown parameter {name}");
        return new Intent(key, values, emitter);
    }

    /// Checks the table against the code the mods registered: every route names a declared intent and a declared target;
    /// every declared mode and handler has code; events nobody routes and modes nothing reaches are listed as notes.
    public List<string> Check(ISet<string> modeCode, ISet<string> handlerCode, out List<string> notes)
    {
        var errors = new List<string>(problems);
        notes = new List<string>();
        foreach (var (key, (target, _)) in routes)
        {
            if (!declarations.ContainsKey(key)) errors.Add($"a route sends {key}, which no mod declares");
            if (!declarations.TryGetValue(target.Id, out var td) || td.Kind != target.Kind)
                errors.Add($"a route sends {key} to the {target.Kind.ToString().ToLowerInvariant()} {target.Id}, which no mod declares");
        }
        foreach (var d in declarations.Values.Where(d => d.Owner != "engine"))
        {
            if (d.Kind == TargetKind.Mode && !modeCode.Contains(d.Key)) errors.Add($"[{d.Owner}] declares the mode {d.Key} but registers no code for it");
            if (d.Kind == TargetKind.Handler && !handlerCode.Contains(d.Key)) errors.Add($"[{d.Owner}] declares the handler {d.Key} but registers no code for it");
            if (d.Kind == TargetKind.Event && Resolve(d.Key) is null) notes.Add($"the event {d.Key} of {d.Owner} has no route (falls back to engine.start)");
        }
        foreach (var id in modeCode.Where(id => !declarations.ContainsKey(id))) errors.Add($"code registers the mode {id}, which no modes.xml declares");
        foreach (var id in handlerCode.Where(id => !declarations.ContainsKey(id))) errors.Add($"code registers the handler {id}, which no modes.xml declares");
        if (Resolve("engine.start") is null) notes.Add("no route for engine.start: the fallback shell opens");
        return errors;
    }

    /// The table as lines, for `validate-mods`.
    public IEnumerable<string> Describe() =>
        declarations.Values.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d =>
            $"{d.Kind.ToString().ToLowerInvariant(),-7} {d.Key}{(d.Params.Count > 0 ? "(" + string.Join(", ", d.Params.Select(p => $"{p.Name}: {p.Type}{(p.Required ? "" : "?")}")) + ")" : "")}"
            + (Resolve(d.Key) is { } t && (t.Id != d.Key) ? $" → {t.Kind.ToString().ToLowerInvariant()} {t.Id}" : "")
            + $"   [{d.Owner}]");

    static bool TryConvert(string type, object value, out object? result)
    {
        result = null;
        var text = value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        switch (type)
        {
            case "string": result = text; return true;
            case "int":
                if (value is int i) { result = i; return true; }
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pi)) { result = pi; return true; }
                return false;
            case "float":
                if (value is float f) { result = f; return true; }
                if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var pf)) { result = pf; return true; }
                return false;
            case "bool":
                if (value is bool b) { result = b; return true; }
                if (bool.TryParse(text, out var pb)) { result = pb; return true; }
                return false;
        }
        return false;
    }
}
