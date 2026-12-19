using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Xml.Linq;
using System.Text;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;

namespace Sadk.Engine.Mods;

/// <summary>
/// A map's C# script that does not compile, or is not what a map's script may be: <see cref="Diagnostics"/> name each file and line,
/// and the message lists the errors, so the player and the map's author read why the match does not start. An
/// <see cref="IOException"/>: to everyone who enters a map it is a map that does not read.
/// </summary>
public sealed class MapScriptException : IOException
{
    /// <summary>
    /// How many errors the message lists; the rest are counted.
    /// </summary>
    const int Listed = 12;

    /// <summary>
    /// The errors and warnings, in the compiler's order.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>
    /// The map's name.
    /// </summary>
    public string Map { get; }

    /// <summary>
    /// The errors alone, a line for each, without the message's first one.
    /// </summary>
    public string Errors => ErrorLines(Diagnostics);

    public MapScriptException(string map, IReadOnlyList<Diagnostic> diagnostics) : base($"the C# script of the map {map} does not compile:\n{ErrorLines(diagnostics)}")
    {
        Map = map;
        Diagnostics = diagnostics;
    }

    static string ErrorLines(IReadOnlyList<Diagnostic> diagnostics)
    {
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        var text = new StringBuilder(string.Join('\n', errors.Take(Listed).Select(MapScriptBuild.Line)));
        if (errors.Count > Listed) text.Append($"\n… (+{errors.Count - Listed})");
        return text.ToString();
    }
}

/// <summary>
/// Compiles and loads the C# scripts of maps (docs/remake/map-editor.md §6.2): the <c>.cs</c> files under <c>script/</c> as one
/// simulation part, with the compiler, the cache and the references of a source mod (mods.md §7.5), against the simulation code of
/// every mod of the loaded set, with what the set's mods registered for map scripts (<see cref="MapScriptSurface"/>: the usings,
/// the base classes, the mods' own types). What a map's script may be is <see cref="MapScriptRules"/>.
/// <para>
/// The assembly has a collectible load context of its own beside the mods': it comes with a match and goes with it, while the mod
/// set stays loaded (the map editor keeps its session through a test play).
/// </para>
/// </summary>
public sealed class MapScriptBuild
{
    readonly SourceCompiler compiler;
    readonly MapScriptSurface surface;
    readonly Func<IReadOnlyList<SourceReference>> modCode;
    readonly Func<AssemblyName, Assembly?> resolve;
    readonly Action<string> log;

    /// <param name="compiler">the source mods' compiler</param>
    /// <param name="surface">what the loaded mods registered for map scripts</param>
    /// <param name="modCode">the simulation code of the loaded mods, to compile against</param>
    /// <param name="resolve">the loaded mods' simulation assembly of a name, the copy its mod loaded</param>
    /// <param name="log">where the builds and their warnings are noted</param>
    public MapScriptBuild(SourceCompiler compiler, MapScriptSurface surface, Func<IReadOnlyList<SourceReference>> modCode, Func<AssemblyName, Assembly?> resolve,
        Action<string> log)
    {
        this.compiler = compiler;
        this.surface = surface;
        this.modCode = modCode;
        this.resolve = resolve;
        this.log = log;
    }

    /// <summary>
    /// A compiler for the engine's assemblies alone (the base game among them), without mods' code, with what
    /// <paramref name="surface"/> registers (core.game's: <c>CoreGameMod.RegisterMapScripts</c>).
    /// </summary>
    public MapScriptBuild(SourceCompiler compiler, MapScriptSurface surface, Action<string>? log = null)
        : this(compiler, surface, () => Array.Empty<SourceReference>(), _ => null, log ?? (_ => { })) { }

    /// <summary>
    /// The errors and warnings of a map's script, for its author: always compiled, never taken from the cache, which keeps no
    /// warnings.
    /// </summary>
    /// <param name="map">the map's name, the owner of the diagnostics</param>
    /// <param name="files">the script's files by their paths in the package</param>
    public IReadOnlyList<Diagnostic> Check(string map, IReadOnlyList<MapScriptFile> files)
    {
        var build = Compile(map, files, fresh: true);
        if (!build.Succeeded) return build.Diagnostics;
        // what only the loaded class shows: a [Saved] member that no save can hold
        try { new MapScriptCode(map, "", build.Image, build.Pdb, resolve).Dispose(); }
        catch (MapScriptException e) { return build.Diagnostics.Concat(e.Diagnostics).ToList(); }
        return build.Diagnostics;
    }

    /// <summary>
    /// Compiles a map's script (or takes it from the cache) and loads it; a <see cref="MapScriptException"/> when it has errors.
    /// </summary>
    public MapScriptCode Load(string map, IReadOnlyList<MapScriptFile> files)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var build = Compile(map, files, fresh: false);
        foreach (var w in build.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning)) log($"map script of {map}: {Line(w)}");
        if (!build.Succeeded) throw new MapScriptException(map, build.Diagnostics);
        log($"map script of {map}: {files.Count} source file{(files.Count == 1 ? "" : "s")}, {(build.FromCache ? "built earlier (cache)" : "compiled")} in {watch.ElapsedMilliseconds} ms");
        return new MapScriptCode(map, MatchMaps.HashOf(files), build.Image, build.Pdb, resolve);
    }

    // the base game's simulation is one of the engine's assemblies and a mod's code
    IEnumerable<SourceReference> References() => compiler.EngineReferences(client: false).Concat(modCode()).DistinctBy(r => r.Name);

    SourceBuild Compile(string map, IReadOnlyList<MapScriptFile> files, bool fresh) =>
        compiler.Build(map, new SourcePart(AssemblyName, "script/"), files.Select(f => (f.Name, f.Code)).ToList(),
            References().ToList(), client: false, MapScriptRules.ForCompiler(map, surface), fresh);

    /// <summary>
    /// Writes a C# project beside a map's script files, so that an editor for C# completes and explains what a script can call: the
    /// references and usings the game compiles them with. What this game calls from memory (a mod's code) is written beside it, into
    /// <c>.game/</c>. The game does not read the project.
    /// </summary>
    /// <param name="folder">the folder; its <c>.cs</c> files are the script</param>
    /// <param name="name">the project's file name without its extension</param>
    /// <returns>the project's file</returns>
    public string WriteProject(string folder, string name)
    {
        var references = new List<XElement>();
        foreach (var r in References())
        {
            // the running .NET is what the project's own SDK has
            if (r.Identity.StartsWith("runtime ", StringComparison.Ordinal)) continue;
            string? file = r.File;
            if (file is null && r.Image is { } image)
            {
                file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, ".game")).FullName, r.Name + ".dll");
                File.WriteAllBytes(file, image);
            }
            if (file is not null)
                references.Add(new XElement("Reference", new XAttribute("Include", r.Name), new XAttribute("HintPath", file), new XAttribute("Private", "false")));
        }
        var project = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
            new XComment(" written by the map editor each time the scripts are opened from it: the game compiles the .cs files itself "),
            new XElement("PropertyGroup", new XElement("TargetFramework", $"net{Environment.Version.Major}.0"), new XElement("Nullable", "enable"),
                new XElement("ImplicitUsings", "enable"), new XElement("AssemblyName", AssemblyName), new XElement("EnableDefaultCompileItems", "true")),
            new XElement("ItemGroup", surface.Usings.Select(u => new XElement("Using", new XAttribute("Include", u)))),
            new XElement("ItemGroup", references));
        string path = Path.Combine(folder, name + ".csproj");
        File.WriteAllText(path, project + "\n");
        return path;
    }

    /// <summary>
    /// The name of a map script's assembly, the same for every map: each is alone in its context.
    /// </summary>
    const string AssemblyName = "MapScript";

    /// <summary>
    /// A diagnostic as its author reads it, without the owner: <c>script/Start.cs(12,9): error CS0103: …</c>.
    /// </summary>
    public static string Line(Diagnostic d) => d.Source is { } at ? $"{at}: {d.Message}" : d.Message;
}

/// <summary>
/// A map's C# script, compiled and loaded for one match: makes the script's object, and unloads the assembly when the match is over.
/// </summary>
public sealed class MapScriptCode : IDisposable
{
    static readonly List<(string Map, WeakReference Context)> Ended = new();

    Context? context;
    Type? type;

    /// <summary>
    /// The map's name.
    /// </summary>
    public string Map { get; }

    /// <summary>
    /// The hash of the script's files (<see cref="MatchMaps.HashOf(IEnumerable{MapScriptFile})"/>), by which a save and a log know it.
    /// </summary>
    public string Hash { get; }

    internal MapScriptCode(string map, string hash, byte[] image, byte[]? pdb, Func<AssemblyName, Assembly?> resolve)
    {
        Map = map;
        Hash = hash;
        context = new Context(map, resolve);
        var asm = pdb is null ? context.LoadFromStream(new MemoryStream(image)) : context.LoadFromStream(new MemoryStream(image), new MemoryStream(pdb));
        type = asm.GetTypes().Single(t => t is { IsClass: true, IsAbstract: false } && typeof(IMapScript).IsAssignableFrom(t));
        // a [Saved] member of a type no save can hold is the author's mistake and said like one
        try { SavedFields.Has(type); }
        catch (InvalidOperationException e)
        {
            string message = e.Message;
            Dispose();
            throw new MapScriptException(map, new[] { new Diagnostic(map, DiagnosticSeverity.Error, null, $"error: {message}") });
        }
    }

    /// <summary>
    /// Whether an assembly is this script's (where an error happened).
    /// </summary>
    public bool Owns(Assembly? asm) => asm is not null && type?.Assembly == asm;

    /// <summary>
    /// A new object of the script's class. What its constructor throws comes out as it was thrown.
    /// </summary>
    public IMapScript Create()
    {
        var t = type ?? throw new ObjectDisposedException(nameof(MapScriptCode));
        return (IMapScript)Activator.CreateInstance(t, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DoNotWrapExceptions,
            null, null, null)!;
    }

    /// <summary>
    /// Unloads the assembly. The runtime takes it away once nothing refers to it: <see cref="StillLoaded"/> checks that it did.
    /// </summary>
    public void Dispose()
    {
        if (context is null) return;
        lock (Ended) Ended.Add((Map, new WeakReference(context)));
        type = null;
        context.Unload();
        context = null;
    }

    /// <summary>
    /// The maps whose ended matches' scripts are still in the process although the collector ran, each named once: something holds
    /// an object or a type of theirs (the mods' check after an unload, <see cref="UnloadResult"/>). To be called from a frame that
    /// holds nothing of the match.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IReadOnlyList<string> StillLoaded()
    {
        (string Map, WeakReference Context)[] ended;
        lock (Ended)
        {
            ended = Ended.ToArray();
            Ended.Clear();
        }
        for (int i = 0; i < 20 && ended.Any(e => e.Context.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return ended.Where(e => e.Context.IsAlive).Select(e => e.Map).ToList();
    }

    /// <summary>
    /// The script's load context: the engine's and the base game's assemblies are the engine's own, another mod's the copy that mod
    /// loaded.
    /// </summary>
    sealed class Context(string map, Func<AssemblyName, Assembly?> resolve) : AssemblyLoadContext($"map:{map}", isCollectible: true)
    {
        readonly AssemblyLoadContext host = GetLoadContext(typeof(MapScriptCode).Assembly) ?? Default;

        protected override Assembly? Load(AssemblyName name) =>
            ModAssemblyContext.IsShared(name) ? host.LoadFromAssemblyName(name) : resolve(name);
    }
}
