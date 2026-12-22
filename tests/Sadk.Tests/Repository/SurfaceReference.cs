using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Repository;

/// <summary>
/// The generated reference of the marked surface by mechanism, <c>src/Sdk/surface.md</c> (docs/remake/mod-api.md M14,
/// api-43), made from the code as the tests load it: the rules and presentation rules with their contracts, generated layer
/// classes and base implementations (<see cref="SimulationCatalog.Rules"/>, <see cref="PresentationRules"/>), the piece
/// registries with the base game's pieces by name (<see cref="SimulationCatalog.Named"/>, the source of <c>SlotGolden.txt</c>),
/// the services and capabilities with the systems that offer them, the base systems in tick order, the events (and which the
/// base game makes only while something wants them), the commands, the operations of the base systems and the friendly forms,
/// the definition classes (their fields are <c>definitions.md</c>), the base game's settings by attribute, the open registries
/// with the base game's entries (the source of <c>Mods/registries.txt</c>), and every marked type and member by namespace
/// (the source of <c>api/modapi.txt</c>'s marks). Each entry carries its version (<see cref="ModApiAttribute.Since"/>) and the
/// original's functions its doc comments cite (<c>S 00xxxxxx</c>).
/// <para>
/// <c>SADK_API_WRITE=1</c> writes the file anew (as it writes <c>api/modapi.txt</c>); otherwise the tests compare.
/// </para>
/// </summary>
static class SurfaceReference
{
    /// <summary>
    /// The marker before the list of every marked type and member (<see cref="ModApiSurfaceTests"/>).
    /// </summary>
    internal const string MarkedListMarker = "<!-- ModApi list: kept by ModApiSurfaceTests -->";

    /// <summary>
    /// The marker before the base systems in tick order (<see cref="BaseSystemListTests"/>).
    /// </summary>
    internal const string SystemsMarker = "<!-- base systems: kept by BaseSystemListTests -->";

    const int Width = 120;

    internal static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    internal static string FilePath => Path.Combine(Repo(), "src", "Sdk", "surface.md");

    static readonly Lazy<string> text = new(Make);

    /// <summary>
    /// The file's text as the code gives it.
    /// </summary>
    internal static string Text => text.Value;

    static readonly Lazy<string[]> kept = new(() =>
    {
        if (Environment.GetEnvironmentVariable("SADK_API_WRITE") == "1") File.WriteAllText(FilePath, Text, new UTF8Encoding(false));
        return File.Exists(FilePath) ? File.ReadAllLines(FilePath) : Array.Empty<string>();
    });

    /// <summary>
    /// The file's lines as kept; with <c>SADK_API_WRITE=1</c> the file is written first (once, whichever test asks first).
    /// </summary>
    internal static string[] Kept() => kept.Value;

    /// <summary>
    /// The lines after <paramref name="marker"/> that start with <c>- `</c> or continue one (two spaces and a backtick).
    /// </summary>
    internal static List<string> ListAfter(string[] lines, string marker)
    {
        int start = Array.IndexOf(lines, marker);
        if (start < 0) return new List<string>();
        return lines.Skip(start + 1).SkipWhile(l => l.Length == 0)
            .TakeWhile(l => l.StartsWith("- `", StringComparison.Ordinal) || l.StartsWith("  `", StringComparison.Ordinal)).ToList();
    }

    const BindingFlags Declared = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    static IEnumerable<Type> PublicTypes() =>
        ModApiSurfaceTests.Assemblies().SelectMany(a => a.GetTypes()).Where(t => t.IsPublic || t.IsNestedPublic);

    static string Make()
    {
        var sb = new StringBuilder();
        var catalog = SimKit.Catalog(SimKit.CoreGame);
        var docs = new Docs();
        var types = PublicTypes().ToList();
        Header(sb);
        Rules(sb, docs, types, catalog);
        PresentationRuleSection(sb, docs, types);
        Pieces(sb, docs, types, catalog);
        Services(sb, types, catalog);
        Systems(sb, catalog);
        Events(sb, types);
        Commands(sb, types);
        Operations(sb, types, catalog);
        Definitions(sb, types);
        Settings(sb, types);
        Registries(sb, types);
        sb.Append("## Everything marked, by namespace\n\n");
        sb.Append("Every type and member that carries `[ModApi]`, one line per namespace (a member listed alone where its type is\n");
        sb.Append("not marked); the signatures are `api/modapi.txt`.\n\n");
        sb.Append(MarkedListMarker).Append('\n');
        foreach (var line in ModApiSurfaceTests.Expected()) sb.Append(line).Append('\n');
        return sb.ToString();
    }

    static void Header(StringBuilder sb)
    {
        sb.Append("""
            # The marked surface, by mechanism

            <!-- generated from the code by SurfaceReferenceTests: do not edit; SADK_API_WRITE=1 writes it anew -->

            What a mod can name, in the order of the guide ([README.md](README.md)), generated from the game's assemblies as they
            load: the mechanism's names (a rule's, a registry's, a service's, a system's id), the types behind them, and the base
            game's entries. **Since** is the version that marked an entry (`[ModApi(Since = …)]`; a mark without one dates from
            0.2, `-` is not marked: reachable, but it may change without a note). **Original** names the original's functions an
            entry's doc comments cite (`S 00xxxxxx` in `sadk_noav.exe`), for whoever compares the two. How to use each mechanism is
            the guide's; every definition field is [definitions.md](definitions.md); every marked signature `api/modapi.txt`, and
            what changed between versions `api/breaking.md`.

            - [Rules](#rules) and [presentation rules](#presentation-rules)
            - [Pieces and kinds](#pieces-and-kinds)
            - [Services and capabilities](#services-and-capabilities)
            - [Systems](#systems)
            - [Events](#events)
            - [Commands](#commands)
            - [Operations](#operations)
            - [Definitions](#definitions)
            - [Settings](#settings)
            - [Open registries](#open-registries)
            - [Everything marked, by namespace](#everything-marked-by-namespace)


            """.Replace("\r", ""));
    }

    // -------------------------------------------------------------------------------------------------- rules

    static void Rules(StringBuilder sb, Docs docs, List<Type> types, SimulationCatalog catalog)
    {
        sb.Append("## Rules\n\n");
        sb.Append("The simulation's decisions by name (`[Slot(\"name\")]` on the contract): a mod replaces one, or wraps it by\n");
        sb.Append("deriving from its **layer** (generated from the contract), with a class marked `[SlotImplementation]`. **Base** is the\n");
        sb.Append("base game's implementation, the bottom of every stack.\n\n");
        var contracts = types.Where(t => t.IsInterface && RuleSet.NameOf(t) is not null)
            .Select(t => (Name: RuleSet.NameOf(t)!, Contract: t)).OrderBy(r => r.Name, StringComparer.Ordinal).ToList();
        RuleTable(sb, docs, types, contracts, name => catalog.Rules.Find(name));
    }

    static void PresentationRuleSection(StringBuilder sb, Docs docs, List<Type> types)
    {
        sb.Append("## Presentation rules\n\n");
        sb.Append("The interface's decisions by name (`[Slot(\"name\", Presentation = true)]`), resolved once per mod set from the mods'\n");
        sb.Append("client code, with the same layers and switches as the simulation's rules.\n\n");
        var diagnostics = new Diagnostics();
        var client = AssemblyTypes.LoadableTypes(typeof(Core.Game.Rendering.MapLayers).Assembly).OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        var resolved = PresentationRules.Resolve(new[] { ("core.game", (IReadOnlyList<Type>)client) }, null, diagnostics);
        var contracts = types.Where(t => t.IsInterface && PresentationRules.NameOf(t) is not null)
            .Select(t => (Name: PresentationRules.NameOf(t)!, Contract: t)).OrderBy(r => r.Name, StringComparer.Ordinal).ToList();
        RuleTable(sb, docs, types, contracts, resolved.Find);
    }

    static void RuleTable(StringBuilder sb, Docs docs, List<Type> types, List<(string Name, Type Contract)> contracts, Func<string, ResolvedRule?> find)
    {
        sb.Append("| Rule | Namespace | Contract | Layer | Base | Since | Original |\n");
        sb.Append("|---|---|---|---|---|---|---|\n");
        foreach (var (name, contract) in contracts)
        {
            var layer = types.Where(t => t.IsClass && t.IsAbstract && IsLayerOf(t, contract))
                .OrderBy(t => t.Name.EndsWith("Layer", StringComparison.Ordinal) ? 0 : 1).ThenBy(t => t.FullName, StringComparer.Ordinal).FirstOrDefault();
            var implementation = find(name)?.Implementation.GetType();
            var cited = docs.Addresses(implementation is null ? new[] { contract } : new[] { implementation, contract });
            sb.Append($"| `{name}` | `{contract.Namespace}` | `{TypeName(contract)}` | {Code(layer, contract.Namespace)} | "
                + $"{Code(implementation, contract.Namespace)} | {Since(contract)} | {cited} |\n");
        }
        sb.Append('\n');
    }

    /// <summary>
    /// Whether <paramref name="t"/> derives from <see cref="Layer{TContract}"/> of <paramref name="contract"/> and implements it.
    /// </summary>
    static bool IsLayerOf(Type t, Type contract)
    {
        if (!contract.IsAssignableFrom(t)) return false;
        for (var b = t.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Layer<>) && b.GetGenericArguments()[0] == contract) return true;
        return false;
    }

    // -------------------------------------------------------------------------------------------------- pieces

    static void Pieces(StringBuilder sb, Docs docs, List<Type> types, SimulationCatalog catalog)
    {
        sb.Append("## Pieces and kinds\n\n");
        sb.Append("Registries of named implementations (`[Slot(\"registry\", Pieces = true)]` on the contract): a definition names\n");
        sb.Append("the piece it uses (a building's work behaviour, a good's settler class), or the registry is a kind whose every piece\n");
        sb.Append("takes part (order categories, placement classes, street kinds). A mod adds a piece under a new name, or replaces or\n");
        sb.Append("wraps one by its name, with `[SlotImplementation(\"name\")]`. Under each registry the base game's pieces.\n\n");
        var registries = types.Where(t => t.IsInterface).Select(t => (Registry: PieceRegistry(t), Contract: t))
            .Where(r => r.Registry is not null).OrderBy(r => r.Registry, StringComparer.Ordinal).ToList();
        foreach (var (registry, contract) in registries)
        {
            sb.Append($"- `{registry}`: `{contract.FullName}`{(Since(contract) is var s and not "-" ? $" (since {s})" : "")}\n");
            var entries = catalog.Named.Registry(registry!)?.Entries ?? Array.Empty<(string, NamedImplementation)>();
            foreach (var (name, entry) in entries)
            {
                var cited = docs.Addresses(new[] { entry.Type });
                sb.Append($"  - `{name}`: `{entry.Type.FullName}`{(cited.Length > 0 ? $" ({cited})" : "")}\n");
            }
        }
        sb.Append('\n');
    }

    static string? PieceRegistry(Type contract) =>
        contract.GetCustomAttribute<SlotAttribute>(false) is { Pieces: true } slot ? slot.Name : null;

    // -------------------------------------------------------------------------------------------------- services

    static void Services(StringBuilder sb, List<Type> types, SimulationCatalog catalog)
    {
        var systems = catalog.Systems.Where(s => s.Base).ToList();
        sb.Append("## Services and capabilities\n\n");
        sb.Append("A **service** is a named side one system offers the others (`[Service(\"name\")]` on the interface), asked once at the\n");
        sb.Append("match's start with `World.Service<T>()`: a mod's system that implements it replaces the base game's for every\n");
        sb.Append("system that asks, or wraps it through `World.ServiceBelow<T>(this)`.\n\n");
        sb.Append("| Service | Interface | Offered by | Since |\n|---|---|---|---|\n");
        foreach (var (name, service) in types.Where(t => t.IsInterface && t.GetCustomAttribute<ServiceAttribute>(false) is not null)
                     .Select(t => (t.GetCustomAttribute<ServiceAttribute>(false)!.Name, t)).OrderBy(s => s.Name, StringComparer.Ordinal))
            sb.Append($"| `{name}` | `{service.FullName}` | {Offered(systems, service)} | {Since(service)} |\n");
        sb.Append('\n');
        sb.Append("A **capability** (`[Capability]` on the interface) is offered by every system that implements it; the others ask\n");
        sb.Append("`World.Capabilities<T>()` for all of them in tick order.\n\n");
        sb.Append("| Capability | Offered by | Since |\n|---|---|---|\n");
        foreach (var capability in types.Where(t => t.IsInterface && t.IsDefined(typeof(CapabilityAttribute), false)).OrderBy(t => t.FullName, StringComparer.Ordinal))
            sb.Append($"| `{capability.FullName}` | {Offered(systems, capability)} | {Since(capability)} |\n");
        sb.Append('\n');
    }

    static string Offered(List<SystemType> systems, Type contract)
    {
        var by = systems.Where(s => contract.IsAssignableFrom(s.Type)).Select(s => $"`{s.Id}`").ToList();
        return by.Count == 0 ? "-" : string.Join(", ", by);
    }

    // -------------------------------------------------------------------------------------------------- systems

    static void Systems(StringBuilder sb, SimulationCatalog catalog)
    {
        sb.Append("## Systems\n\n");
        sb.Append("The engine's and core.game's systems in their tick order (`[SimSystem(\"id\", After = …, Before = …)]` places a mod's\n");
        sb.Append("between them; `Replaces` takes one's place).\n\n");
        sb.Append(SystemsMarker).Append('\n');
        foreach (var line in BaseSystemLines(catalog)) sb.Append(line).Append('\n');
        sb.Append('\n');
    }

    internal static IEnumerable<string> BaseSystemLines(SimulationCatalog catalog) =>
        catalog.Systems.Where(s => s.Base).Select(s => $"- `{s.Id}` (`{s.Type.Name}`)");

    // -------------------------------------------------------------------------------------------------- events

    static void Events(StringBuilder sb, List<Type> types)
    {
        sb.Append("## Events\n\n");
        sb.Append("The simulation's events (`SimEvent`), by namespace: a handler of a type gets the events of the types derived from it\n");
        sb.Append("too (**from** names the base). **Wanted**: the base game makes the event only while a handler wants it\n");
        sb.Append("(`World.Wants<T>()`), so it costs nothing unheard. The main thread hears them through `MatchContext.Events`.\n\n");
        var wanted = WantedEvents();
        var events = types.Where(t => t.IsClass && t != typeof(SimEvent) && typeof(SimEvent).IsAssignableFrom(t)).ToList();
        foreach (var group in events.GroupBy(t => t.Namespace!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var names = group.OrderBy(t => TypeName(t), StringComparer.Ordinal).Select(t =>
            {
                var notes = new List<string>();
                if (Since(t) is var s and not "-") notes.Add("since " + s);
                if (t.BaseType is { } b && b != typeof(SimEvent) && typeof(SimEvent).IsAssignableFrom(b)) notes.Add($"from `{TypeName(b)}`");
                if (wanted.Contains(t.Name)) notes.Add("wanted");
                return $"`{TypeName(t)}`{(notes.Count > 0 ? $" ({string.Join(", ", notes)})" : "")}";
            });
            Wrap(sb, $"- `{group.Key}`:", names);
        }
        sb.Append('\n');
    }

    /// <summary>
    /// The events the base game makes only while wanted: the names its sources ask <c>Wants&lt;T&gt;()</c> or
    /// <c>Wants(typeof(T))</c> for.
    /// </summary>
    static HashSet<string> WantedEvents()
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var pattern = new Regex(@"Wants<(\w+)>\(|Wants\(typeof\((\w+)\)\)");
        var src = Path.Combine(Repo(), "src");
        foreach (var project in Directory.GetDirectories(src, "Sadk.*"))
            foreach (var file in Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
                         .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
                foreach (Match m in pattern.Matches(File.ReadAllText(file)))
                    found.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        found.Remove("T");
        return found;
    }

    // -------------------------------------------------------------------------------------------------- commands

    static void Commands(StringBuilder sb, List<Type> types)
    {
        sb.Append("## Commands\n\n");
        sb.Append("A player's actions (`[GameCommand(\"id\")]` on an `IGameCommand`): the same form on the wire, in the command log and in\n");
        sb.Append("a replay. A mod adds its own under its id, or wraps one's handler (`commandHandler` above). **Original** is the original's\n");
        sb.Append("command number, the command's stable wire id.\n\n");
        sb.Append("| Command | Type | Original | Since |\n|---|---|---|---|\n");
        foreach (var (attribute, command) in types.Select(t => (A: t.GetCustomAttribute<GameCommandAttribute>(false), T: t)).Where(c => c.A is not null)
                     .OrderBy(c => c.A!.Id, StringComparer.Ordinal))
            sb.Append($"| `{attribute!.Id}` | `{command.FullName}` | {(attribute.Original != 0 ? $"`0x{attribute.Original:X5}`" : "-")} | {Since(command)} |\n");
        sb.Append('\n');
    }

    // -------------------------------------------------------------------------------------------------- operations

    static void Operations(StringBuilder sb, List<Type> types, SimulationCatalog catalog)
    {
        sb.Append("## Operations\n\n");
        sb.Append("What a mod does to the world: the public methods of the system that owns the state (a transition emits its event),\n");
        sb.Append("by system in tick order, without what the system implements for an interface (its services, capabilities and save\n");
        sb.Append("section); then the friendly forms, the extension methods that call them on the object.\n\n");
        foreach (var system in catalog.Systems.Where(s => s.Base))
        {
            var implemented = system.Type.GetInterfaces().SelectMany(i => system.Type.GetInterfaceMap(i).TargetMethods).ToHashSet();
            var methods = system.Type.GetMethods(Declared).Where(m => !m.IsSpecialName && !m.IsStatic && m.DeclaringType == system.Type
                    && m.GetBaseDefinition().DeclaringType == system.Type && !m.Name.Contains('.') && !implemented.Contains(m))
                .Select(m => m.Name).Distinct().Order(StringComparer.Ordinal).Select(n => $"`{n}`").ToList();
            if (methods.Count == 0) continue;
            Wrap(sb, $"- `{system.Id}` (`{system.Type.Name}`, {Since(system.Type)}):", methods);
        }
        sb.Append('\n');
        sb.Append("Friendly forms:\n\n");
        foreach (var holder in types.Where(t => t.IsAbstract && t.IsSealed && t.IsDefined(typeof(ExtensionAttribute), false) && Since(t) != "-")
                     .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var methods = holder.GetMethods(Declared).Where(m => m.IsDefined(typeof(ExtensionAttribute), false))
                .Select(m => m.Name).Distinct().Order(StringComparer.Ordinal).Select(n => $"`{n}`").ToList();
            if (methods.Count > 0) Wrap(sb, $"- `{holder.FullName}`:", methods);
        }
        sb.Append('\n');
    }

    // -------------------------------------------------------------------------------------------------- definitions

    static void Definitions(StringBuilder sb, List<Type> types)
    {
        sb.Append("## Definitions\n\n");
        sb.Append("The definition classes (`Def`), by namespace: a mod's `defs/*.xml`, its data stage and its C# make and change their\n");
        sb.Append("entries. Every kind and field, with its XML form: [definitions.md](definitions.md).\n\n");
        var defs = types.Where(t => t.IsClass && t != typeof(Sadk.Engine.Registry.Def) && typeof(Sadk.Engine.Registry.Def).IsAssignableFrom(t)).ToList();
        foreach (var group in defs.GroupBy(t => t.Namespace!).OrderBy(g => g.Key, StringComparer.Ordinal))
            Wrap(sb, $"- `{group.Key}`:", group.OrderBy(t => t.Name, StringComparer.Ordinal)
                .Select(t => $"`{TypeName(t)}`{(Since(t) is var s and not "-" ? $" (since {s})" : "")}"));
        sb.Append('\n');
    }

    // -------------------------------------------------------------------------------------------------- settings

    static void Settings(StringBuilder sb, List<Type> types)
    {
        sb.Append("## Settings\n\n");
        sb.Append("The settings the engine and the base game declare by attribute on the code that reads them (`[StartupSetting]`,\n");
        sb.Append("`[MatchSetting]`, `[SlotSetting]`, `[UserSetting]` with a `Default`); a mod's rule, piece or system reads one through\n");
        sb.Append("a property with the same attribute without a default. **Owner** is the built-in mod (or the engine) whose setting it is.\n\n");
        sb.Append("| Setting | Kind | Default | Owner | Declared on |\n|---|---|---|---|---|\n");
        var rows = new List<(string Name, string Kind, string Default, string Owner, string On)>();
        foreach (var t in types)
        {
            foreach (var member in t.GetMembers(Declared).Where(m => m is not Type).Prepend(t))
                foreach (var a in member.GetCustomAttributes<ModSettingAttribute>(false).Where(a => a.Default is not null))
                    rows.Add((a.Name, a.GetType().Name.Replace("Attribute", ""), Value(a.Default!), OwnerOf(t.Assembly),
                        member is Type ? TypeName(t) : $"{TypeName(t)}.{member.Name}"));
        }
        foreach (var r in rows.OrderBy(r => r.Owner, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.Ordinal))
            sb.Append($"| `{r.Name}` | {r.Kind} | `{r.Default}` | {r.Owner} | `{r.On}` |\n");
        sb.Append('\n');
    }

    static string Value(object value) => value switch
    {
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    static string OwnerOf(Assembly a) => a.GetName().Name switch
    {
        "Sadk.Simulation" or "Sadk.Client" => "core.game",
        "Sadk.MainMenu" => "core.mainmenu",
        "Sadk.MapEditor" => "core.mapeditor",
        _ => "engine",
    };

    // -------------------------------------------------------------------------------------------------- registries

    static void Registries(StringBuilder sb, List<Type> types)
    {
        sb.Append("## Open registries\n\n");
        sb.Append("The registries of the presentation, the screens, the editor and the engine's open parts (`RegistryKey<T>` fields): a\n");
        sb.Append("mod registers with `ctx.Register(key, name, value, order)`, wraps with `ctx.Wrap(key, name, …)`, and its entries go\n");
        sb.Append("with it. Among them the UI's widget kinds, the HUD's widgets, the layout's fonts and button styles. Under each key the\n");
        sb.Append("base game's entries in their order (the engine's own entries of the registries whose engine part is fixed after\n");
        sb.Append("them).\n\n");
        var entries = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        string? current = null;
        foreach (var line in RegistryDumpTests.Dump().Concat(RegistryDumpTests.EngineOwn()))
        {
            if (line.StartsWith('['))
            {
                current = line.Trim('[', ']').Split(' ')[0];
                if (!entries.ContainsKey(current)) entries[current] = new List<string>();
                continue;
            }
            entries[current!].Add(line.Split(' ')[0]);
        }
        var keys = new List<(string Name, string Field, string Entry, string Since)>();
        foreach (var t in types.Where(t => !t.ContainsGenericParameters))
            foreach (var member in t.GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var type = member switch { FieldInfo f => f.FieldType, PropertyInfo p => p.PropertyType, _ => null };
                if (type is not { IsGenericType: true } || type.GetGenericTypeDefinition() != typeof(RegistryKey<>)) continue;
                if (member is PropertyInfo indexed && indexed.GetIndexParameters().Length > 0) continue;
                if (((member as FieldInfo)?.GetValue(null) ?? (member as PropertyInfo)?.GetValue(null)) is not { } key) continue;
                var name = (string)type.GetProperty(nameof(RegistryKey<int>.Name))!.GetValue(key)!;
                keys.Add((name, $"{TypeName(t)}.{member.Name}", TypeName(type.GetGenericArguments()[0]), Since(t)));
            }
        foreach (var group in keys.GroupBy(k => k.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var k = group.OrderBy(x => x.Field, StringComparer.Ordinal).First();
            var since = k.Since is not "-" ? $", since {k.Since}" : "";
            var head = $"- `{group.Key}` (`{k.Field}`: `{k.Entry}`{since})";
            var names = entries.GetValueOrDefault(group.Key) ?? new List<string>();
            if (names.Count == 0) sb.Append(head).Append('\n');
            else Wrap(sb, head + ":", names.Select(n => $"`{n}`"));
        }
        sb.Append('\n');
    }

    // -------------------------------------------------------------------------------------------------- helpers

    /// <summary>
    /// A type's name as C# writes it (<c>Layer&lt;TContract&gt;</c>), nested ones after their outer type.
    /// </summary>
    static string TypeName(Type t)
    {
        if (t.IsGenericType && !t.IsGenericTypeDefinition && t.IsConstructedGenericType)
            return $"{TypeName(t.GetGenericTypeDefinition()).Split('<')[0]}<{string.Join(", ", t.GetGenericArguments().Select(TypeName))}>";
        var name = t.IsGenericTypeDefinition ? $"{t.Name[..t.Name.IndexOf('`')]}<{string.Join(", ", t.GetGenericArguments().Select(a => a.Name))}>" : t.Name;
        return t.IsNested && !t.IsGenericParameter ? $"{TypeName(t.DeclaringType!)}.{name}" : name;
    }

    /// <summary>
    /// A type in backticks, by its name when it is in <paramref name="ns"/>, else by its full name; <c>-</c> for none.
    /// </summary>
    static string Code(Type? t, string? ns) => t is null ? "-" : t.Namespace == ns ? $"`{TypeName(t)}`" : $"`{t.Namespace}.{TypeName(t)}`";

    /// <summary>
    /// The version a type was marked in (0.2 for a mark without one), <c>-</c> for an unmarked type.
    /// </summary>
    static string Since(Type t) => t.GetCustomAttribute<ModApiAttribute>(false) is { } mark ? mark.Since ?? "0.2" : "-";

    /// <summary>
    /// A list line: <paramref name="head"/>, then the items with commas, wrapped at <see cref="Width"/> with lines that start
    /// with two spaces.
    /// </summary>
    static void Wrap(StringBuilder sb, string head, IEnumerable<string> items)
    {
        var list = items.ToList();
        var line = head;
        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i] + (i < list.Count - 1 ? "," : "");
            if (line.Length + 1 + item.Length > Width)
            {
                sb.Append(line).Append('\n');
                line = " ";
            }
            line += " " + item;
        }
        sb.Append(line).Append('\n');
    }

    /// <summary>
    /// The documentation files of the listed assemblies (beside them), read for the original's addresses a type's doc
    /// comments and its members' cite.
    /// </summary>
    sealed class Docs
    {
        static readonly Regex Address = new(@"\bS (?:0x)?([0-9a-fA-F]{8})\b");
        readonly Dictionary<string, string> members = new(StringComparer.Ordinal);

        public Docs()
        {
            foreach (var a in ModApiSurfaceTests.Assemblies())
            {
                var file = Path.ChangeExtension(a.Location, ".xml");
                if (!File.Exists(file)) continue;
                foreach (var m in XDocument.Load(file).Descendants("member"))
                    if (m.Attribute("name")?.Value is { } name) members[name] = m.Value;
            }
        }

        /// <summary>
        /// The distinct addresses the types' doc comments cite (the type's own first, then its members'), at most three.
        /// </summary>
        public string Addresses(IEnumerable<Type> types)
        {
            var found = new List<string>();
            foreach (var t in types)
            {
                var id = (t.FullName ?? t.Name).Replace('+', '.');
                var texts = new List<string>();
                if (members.TryGetValue("T:" + id, out var own)) texts.Add(own);
                texts.AddRange(members.Where(kv => kv.Key.Length > 2 && kv.Key[1] == ':' && kv.Key[0] != 'T'
                        && kv.Key.AsSpan(2).StartsWith(id + ".", StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value));
                foreach (var text in texts)
                    foreach (Match m in Address.Matches(text))
                    {
                        var a = "S " + m.Groups[1].Value.ToLowerInvariant();
                        if (!found.Contains(a)) found.Add(a);
                    }
            }
            return found.Count == 0 ? "" : string.Join(", ", found.Take(3)) + (found.Count > 3 ? ", …" : "");
        }
    }
}
