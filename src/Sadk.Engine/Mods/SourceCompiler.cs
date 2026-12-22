using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;
using Sadk.Engine.Assets;
using RoslynDiagnostic = Microsoft.CodeAnalysis.Diagnostic;
using RoslynSeverity = Microsoft.CodeAnalysis.DiagnosticSeverity;

namespace Sadk.Engine.Mods;

/// <summary>
/// An assembly a source part compiles against: a file (the engine's, the runtime's) or an image (another mod's code, a
/// library in the mod's <c>bin/</c>). <see cref="Identity"/> names its exact build (name and module version id, or name and
/// content hash) for the cache key.
/// </summary>
public sealed record SourceReference(string Name, string Identity, string? File = null, byte[]? Image = null)
{
    /// <summary>
    /// A loaded assembly with a file (the engine's, Harmony, Godot).
    /// </summary>
    public static SourceReference OfAssembly(Assembly asm) =>
        new(asm.GetName().Name!, $"{asm.GetName().Name} {asm.ManifestModule.ModuleVersionId}",
            File: AssemblyFiles.Of(asm) ?? throw new InvalidOperationException($"{asm.GetName().Name} has no file to compile against"));

    /// <summary>
    /// An assembly's image (a mod's assembly read into memory, or compiled from its sources).
    /// </summary>
    public static SourceReference OfImage(string name, byte[] image) =>
        new(name, $"{name} {Convert.ToHexString(SHA256.HashData(image))[..32]}", Image: image);

    internal MetadataReference Open() => Image is { } image ? MetadataReference.CreateFromImage(image) : MetadataReference.CreateFromFile(File!);
}

/// <summary>
/// A source part's build: its image and portable symbols (with the sources embedded, so stack traces name file and line),
/// or the diagnostics (errors and warnings, owned by the mod); whether it came from the cache.
/// </summary>
public sealed record SourceBuild(byte[]? Image, byte[]? Pdb, IReadOnlyList<Diagnostic> Diagnostics, bool FromCache)
{
    [MemberNotNullWhen(true, nameof(Image))]
    public bool Succeeded => Image is not null;
}

/// <summary>
/// What a kind of sources adds to the way a source part is compiled (a map's script, <see cref="MapScriptRules"/>).
/// </summary>
/// <param name="Name">names the rules in the cache key; it changes with them</param>
/// <param name="Cache">the folder of the cache for the builds, in place of the mod's id</param>
/// <param name="Usings">the namespaces every file sees besides the SDK's implicit usings</param>
/// <param name="Check">looks at the compiled sources: an error refuses the build, a warning is reported with the compiler's</param>
sealed record SourceRules(string Name, string Cache, IReadOnlyList<string> Usings, Func<Compilation, IEnumerable<Diagnostic>> Check);

/// <summary>
/// Compiles the source parts of source mods (docs/remake/mods.md §7.5): a mod ships <c>.cs</c> files instead of a built
/// assembly, and the game compiles them with Roslyn when the mod loads, as the SDK's <c>Mod.props</c> would build them
/// (net10.0, C# 14, warning level 10, nullable on, the SDK's implicit usings), against the same assemblies a built mod resolves: the
/// running .NET runtime's, the engine's (<c>Sadk.Engine</c>, <c>Sadk.Formats</c>, <c>Sadk.Lua</c>, <c>Sadk.Session</c>),
/// HarmonyX and the base game's simulation <c>Sadk.Simulation</c>; for a client part also <c>Sadk.Presentation</c>,
/// <c>Sadk.Client</c>, <c>Sadk.MainMenu</c> and GodotSharp. The caller adds the assemblies of the mods the mod depends on,
/// the mod's own earlier parts and the libraries in its <c>bin/</c>.
/// <para>
/// The build is deterministic: the same sources against the same references give the same bytes, so peers with the same
/// sources run the same code. It is cached in <see cref="CacheFolder"/> (<c>&lt;user data&gt;/cache/mods/&lt;mod id&gt;/</c>) by a
/// hash of the sources, the references' identities (so a new engine build compiles again), the generators, the engine
/// version and the compiler version; a cache hit reads two files and never starts the compiler. A client part that
/// defines Godot types runs Godot's source generators and analyzers (<see cref="Analyzers"/>, the SDK's
/// <c>analyzers/Godot.SourceGenerators.dll</c>) as the SDK's "tools project" does; without them such a part is refused.
/// </para>
/// </summary>
public sealed class SourceCompiler
{
    /// <summary>
    /// Changes when the way a part is compiled changes, so older cached builds are not used.
    /// </summary>
    const string BuildRules = "sadk source part 2";

    static readonly string[] SimulationAssemblies = { "Sadk.Engine", "Sadk.Formats", "Sadk.Lua", "Sadk.Session", "Sadk.Simulation", "0Harmony" };
    static readonly string[] ClientAssemblies = { "Sadk.Presentation", "Sadk.Client", "Sadk.MainMenu", "Sadk.MapEditor", "GodotSharp" };

    /// <summary>
    /// Microsoft.NET.Sdk's implicit usings, which the SDK's projects switch on.
    /// </summary>
    static readonly string ImplicitUsings = string.Concat(new[]
    {
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks",
    }.Select(n => $"global using global::{n};\n"));

    static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.CSharp14, DocumentationMode.Parse, SourceCodeKind.Regular,
        new[] { "TRACE", "RELEASE", "NET", "NETCOREAPP", "NET10_0", "NET5_0_OR_GREATER", "NET6_0_OR_GREATER", "NET7_0_OR_GREATER", "NET8_0_OR_GREATER",
                "NET9_0_OR_GREATER", "NET10_0_OR_GREATER" });

    static readonly ConcurrentDictionary<string, AnalyzerAssembly> LoadedAnalyzers = new();

    static readonly ConcurrentDictionary<string, string> AnalyzerIdentities = new();

    sealed record AnalyzerAssembly(ImmutableArray<ISourceGenerator> Generators, ImmutableArray<DiagnosticAnalyzer> Analyzers);

    /// <summary>
    /// Where the builds are kept, one folder per mod.
    /// </summary>
    public string CacheFolder { get; }

    /// <summary>
    /// Assemblies whose source generators and analyzers run over client parts (Godot's); none: a client part with Godot
    /// types is refused. A path that does not exist is left out.
    /// </summary>
    public IReadOnlyList<string> Analyzers { get; }

    /// <summary>
    /// Assemblies whose source generators and analyzers run over every part, simulation and client (the read model's generator,
    /// <c>sdk/analyzers/Sadk.ReadModel.Generator.dll</c>: a source mod's <c>[Stream]</c> values get their stream members and
    /// change event as a built mod's do, docs/remake/mod-api.md §5.3). A path that does not exist is left out.
    /// </summary>
    public IReadOnlyList<string> Generators { get; }

    /// <summary>
    /// Further assemblies of the host, by name, that every part compiles against (a test host's shared targets); the game
    /// names none.
    /// </summary>
    public IReadOnlyList<string> HostAssemblies { get; }

    public SourceCompiler(string cacheFolder, IReadOnlyList<string>? analyzers = null, IReadOnlyList<string>? hostAssemblies = null,
                          IReadOnlyList<string>? generators = null)
    {
        CacheFolder = cacheFolder;
        Analyzers = analyzers?.Where(System.IO.File.Exists).ToList() ?? new List<string>();
        Generators = generators?.Where(System.IO.File.Exists).ToList() ?? new List<string>();
        HostAssemblies = hostAssemblies ?? Array.Empty<string>();
    }

    /// <summary>
    /// The compiler's version, part of the cache key.
    /// </summary>
    public static string CompilerVersion => typeof(CSharpCompilation).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                                           ?? typeof(CSharpCompilation).Assembly.GetName().Version!.ToString();

    /// <summary>
    /// The <c>.cs</c> files of a part, in ordinal order of their paths: those under its folder, except the ones under a
    /// <c>bin/</c> or <c>obj/</c> folder (an editor's build output) and those under a deeper folder another part of the mod
    /// declares. The content hash (<see cref="ModSource.ContentHashOf"/>) reads the same files.
    /// </summary>
    public static IReadOnlyList<VfsEntry> FilesOf(ModManifest manifest, VfsLayer files, SourcePart part)
    {
        static string Key(SourcePart p) => LogicalPath.Key(p.Folder).TrimEnd('/') + "/";
        var folders = manifest.SimulationSources.Concat(manifest.ClientSources).Select(Key).Distinct().ToList();
        var own = Key(part);
        return files.Entries
            .Where(e => e.Key.EndsWith(".cs", StringComparison.Ordinal) && e.Key.StartsWith(own, StringComparison.Ordinal))
            .Where(e => !e.Key[own.Length..].Split('/').SkipLast(1).Any(s => s is "bin" or "obj"))
            .Where(e => folders.Where(f => e.Key.StartsWith(f, StringComparison.Ordinal)).MaxBy(f => f.Length) == own)
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The runtime's and the engine's assemblies a part compiles against (see the class); <paramref name="client"/>: also
    /// the presentation's and Godot's. An assembly the host does not have (the headless runner has no Godot) is left out.
    /// </summary>
    public IReadOnlyList<SourceReference> EngineReferences(bool client)
    {
        var context = AssemblyLoadContext.GetLoadContext(typeof(SourceCompiler).Assembly) ?? AssemblyLoadContext.Default;
        var references = new List<SourceReference>(RuntimeReferences());
        foreach (var name in (client ? SimulationAssemblies.Concat(ClientAssemblies) : SimulationAssemblies).Concat(HostAssemblies))
        {
            Assembly asm;
            try { asm = context.LoadFromAssemblyName(new AssemblyName(name)); }
            catch (Exception e) when (e is FileNotFoundException or FileLoadException) { continue; }
            references.Add(SourceReference.OfAssembly(asm));
        }
        return references;
    }

    /// <summary>
    /// The running .NET runtime's own assemblies (the folder of <c>System.Private.CoreLib</c>), as the host lists them, with
    /// one identity for them all: the runtime's version and build.
    /// </summary>
    static IEnumerable<SourceReference> RuntimeReferences()
    {
        var core = typeof(object).Assembly;
        var folder = Path.GetDirectoryName(core.Location)!;
        var identity = $"runtime {RuntimeInformation.FrameworkDescription} {RuntimeInformation.RuntimeIdentifier} {core.ManifestModule.ModuleVersionId}";
        IEnumerable<string> files = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string list
            ? list.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            : Directory.EnumerateFiles(folder, "*.dll").Where(IsManaged);
        foreach (var file in files.Order(StringComparer.Ordinal))
        {
            if (!string.Equals(Path.GetDirectoryName(file), folder, StringComparison.Ordinal)) continue;
            var name = Path.GetFileNameWithoutExtension(file);
            if (!IsRuntimeAssembly(name)) continue;
            yield return new SourceReference(name, identity, File: file);
        }
    }

    /// <summary>
    /// The runtime's names; in a self-contained export the game's own assemblies and Roslyn share its folder.
    /// </summary>
    static bool IsRuntimeAssembly(string name) =>
        name is "mscorlib" or "netstandard" or "System" or "Microsoft.CSharp" or "Microsoft.VisualBasic" or "Microsoft.VisualBasic.Core"
        || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal);

    static bool IsManaged(string file)
    {
        try
        {
            using var pe = new System.Reflection.PortableExecutable.PEReader(System.IO.File.OpenRead(file));
            return pe.HasMetadata;
        }
        catch (BadImageFormatException) { return false; }
    }

    /// <summary>
    /// Builds a part of a mod from its sources (paths relative to the mod's folder, as they appear in the diagnostics:
    /// <c>src/SaltWork.cs(12,9): error CS0103: …</c>), or takes it from the cache.
    /// </summary>
    public SourceBuild Build(string modId, SourcePart part, IReadOnlyList<(string Path, byte[] Text)> sources,
                             IReadOnlyList<SourceReference> references, bool client) => Build(modId, part, sources, references, client, null);

    /// <summary>
    /// <see cref="Build(string, SourcePart, IReadOnlyList{ValueTuple{string, byte[]}}, IReadOnlyList{SourceReference}, bool)"/> with
    /// the rules of a kind of sources. <paramref name="fresh"/> compiles even what the cache has, so the warnings come again.
    /// </summary>
    internal SourceBuild Build(string modId, SourcePart part, IReadOnlyList<(string Path, byte[] Text)> sources,
                               IReadOnlyList<SourceReference> references, bool client, SourceRules? rules, bool fresh = false)
    {
        var analyzers = client ? Analyzers : Array.Empty<string>();
        var key = Key(part, sources, references, analyzers.Concat(Generators).Select(AnalyzerIdentity), client, rules);
        var folder = Path.Combine(CacheFolder, rules?.Cache ?? modId);
        var dll = Path.Combine(folder, $"{part.Name}-{key[..32]}.dll");
        var pdb = Path.ChangeExtension(dll, ".pdb");
        if (!fresh && System.IO.File.Exists(dll) && System.IO.File.Exists(pdb))
        {
            try { return new SourceBuild(System.IO.File.ReadAllBytes(dll), System.IO.File.ReadAllBytes(pdb), Array.Empty<Diagnostic>(), true); }
            catch (IOException) { }   // being written by another process: compiled here as well
        }
        var build = Compile(modId, part, sources, references, analyzers.Select(LoadAnalyzers).ToList(), Generators.Select(LoadAnalyzers).ToList(), client, rules);
        if (build.Succeeded) Keep(folder, part, dll, pdb, build);
        return build;
    }

    static string Key(SourcePart part, IReadOnlyList<(string Path, byte[] Text)> sources, IReadOnlyList<SourceReference> references,
                      IEnumerable<string> analyzers, bool client, SourceRules? rules)
    {
        var text = new StringBuilder();
        text.Append(BuildRules).Append('\n').Append("engine ").Append(EngineInfo.Version).Append('\n')
            .Append("compiler ").Append(CompilerVersion).Append('\n')
            .Append(client ? "client " : "simulation ").Append(part.Name).Append('\n');
        if (rules is not null) text.Append("rules ").Append(rules.Name).Append('\n');
        foreach (var r in references.Select(r => r.Identity).Distinct().Order(StringComparer.Ordinal)) text.Append("reference ").Append(r).Append('\n');
        foreach (var a in analyzers) text.Append("analyzer ").Append(a).Append('\n');
        foreach (var (path, bytes) in sources.OrderBy(s => s.Path, StringComparer.Ordinal))
            text.Append("source ").Append(path).Append(' ').Append(Convert.ToHexString(SHA256.HashData(bytes))).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }

    /// <summary>
    /// The build into the cache (through a temporary file, so a reader never sees half of it); the part's older builds go.
    /// </summary>
    static void Keep(string folder, SourcePart part, string dll, string pdb, SourceBuild build)
    {
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.EnumerateFiles(folder, part.Name + "-*"))
                if (old != dll && old != pdb && Path.GetFileNameWithoutExtension(old)[(part.Name.Length + 1)..] is { Length: 32 } rest && rest.All(char.IsAsciiHexDigit))
                    System.IO.File.Delete(old);
            foreach (var (path, bytes) in new[] { (pdb, build.Pdb!), (dll, build.Image!) })
            {
                var temp = $"{path}.{Environment.ProcessId}.tmp";
                System.IO.File.WriteAllBytes(temp, bytes);
                System.IO.File.Move(temp, path, overwrite: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // no cache: the next start compiles again
    }

    static SourceBuild Compile(string modId, SourcePart part, IReadOnlyList<(string Path, byte[] Text)> sources, IReadOnlyList<SourceReference> references,
                               IReadOnlyList<AnalyzerAssembly> analyzers, IReadOnlyList<AnalyzerAssembly> generators, bool client, SourceRules? rules)
    {
        var usings = rules is null ? ImplicitUsings : ImplicitUsings + string.Concat(rules.Usings.Select(n => $"global using global::{n};\n"));
        var trees = sources.OrderBy(s => s.Path, StringComparer.Ordinal)
            .Select(s => CSharpSyntaxTree.ParseText(SourceText.From(s.Text, s.Text.Length, Encoding.UTF8, SourceHashAlgorithm.Sha256, throwIfBinaryDetected: false, canBeEmbedded: true),
                                                    ParseOptions, s.Path))
            .Append(CSharpSyntaxTree.ParseText(SourceText.From(usings, Encoding.UTF8, SourceHashAlgorithm.Sha256), ParseOptions, part.Folder + "GlobalUsings.g.cs"))
            .ToList();
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Release, deterministic: true, nullableContextOptions: NullableContextOptions.Enable,
            // the SDK's warning level for a project of the framework: its major version (Microsoft.NET.Sdk.Analyzers.targets)
            warningLevel: 10,
            // the SDK's default: version differences between the references' own references are no news
            specificDiagnosticOptions: new Dictionary<string, ReportDiagnostic> { ["CS1701"] = ReportDiagnostic.Suppress, ["CS1702"] = ReportDiagnostic.Suppress });
        Compilation compilation = CSharpCompilation.Create(part.Name, trees,
            references.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First().Open()), options);
        var diagnostics = new List<RoslynDiagnostic>();
        var reported = new Diagnostics();
        var running = analyzers.Concat(generators).ToList();
        if (running.Count > 0)
        {
            var tools = new ToolsProjectOptions();
            var driver = CSharpGeneratorDriver.Create(running.SelectMany(a => a.Generators), parseOptions: ParseOptions, optionsProvider: tools);
            driver.RunGeneratorsAndUpdateCompilation(compilation, out compilation, out var generated);
            diagnostics.AddRange(generated);
            var checks = running.SelectMany(a => a.Analyzers).ToImmutableArray();
            if (checks.Length > 0)
                diagnostics.AddRange(compilation.WithAnalyzers(checks, new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty, tools))
                    .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult());
        }
        if (analyzers.Count == 0 && client) reported.AddRange(GodotTypes(modId, compilation));
        if (rules is not null) reported.AddRange(rules.Check(compilation));
        using var image = new MemoryStream();
        using var symbols = new MemoryStream();
        var emitted = compilation.Emit(image, symbols,
            embeddedTexts: compilation.SyntaxTrees.Select(t => t.GetText()).Zip(compilation.SyntaxTrees)
                .Where(p => p.First.CanBeEmbedded).Select(p => EmbeddedText.FromSource(p.Second.FilePath, p.First)),
            options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb, pdbFilePath: part.Name + ".pdb"));
        diagnostics.AddRange(emitted.Diagnostics);
        foreach (var d in diagnostics.Where(d => d.Severity is RoslynSeverity.Error or RoslynSeverity.Warning)) reported.Add(Report(modId, d));
        if (!client && diagnostics.Any(d => d.Id is "CS0246" or "CS0234" && d.GetMessage(CultureInfo.InvariantCulture).Contains("'Godot'", StringComparison.Ordinal)))
            reported.Error(modId, "a simulation part is compiled without Godot, as simulation assemblies must not reference it (mods.md §7.1); "
                                  + "Godot's types belong in a client part (<ClientSources>)", part.Folder);
        return reported.HasErrors || !emitted.Success
            ? new SourceBuild(null, null, reported.ToList(), false)
            : new SourceBuild(image.ToArray(), symbols.ToArray(), reported.ToList(), false);
    }

    /// <summary>
    /// A compiler diagnostic as ours: the source is <c>path(line,column)</c>, the message <c>error CSxxxx: …</c>, so the line
    /// reads as the compiler's own.
    /// </summary>
    static Diagnostic Report(string modId, RoslynDiagnostic d)
    {
        var at = d.Location.GetMappedLineSpan();
        var severity = d.Severity == RoslynSeverity.Error ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
        return new Diagnostic(modId, severity, d.Location == Location.None ? null : $"{at.Path}({at.StartLinePosition.Line + 1},{at.StartLinePosition.Character + 1})",
                              $"{(severity == DiagnosticSeverity.Error ? "error" : "warning")} {d.Id}: {d.GetMessage(CultureInfo.InvariantCulture)}");
    }

    /// <summary>
    /// The part's own types that are Godot objects: without Godot's generators their bridges (the calls of <c>_Ready</c>,
    /// <c>_Process</c>, the properties and signals Godot sees) would be missing and the type would quietly not work.
    /// </summary>
    static IEnumerable<Diagnostic> GodotTypes(string modId, Compilation compilation)
    {
        if (compilation.GetTypeByMetadataName("Godot.GodotObject") is not { } godotObject) yield break;
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration) is not { } type) continue;
                for (var b = type.BaseType; b is not null; b = b.BaseType)
                    if (SymbolEqualityComparer.Default.Equals(b, godotObject))
                    {
                        var at = declaration.Identifier.GetLocation().GetLineSpan();
                        yield return new Diagnostic(modId, DiagnosticSeverity.Error, $"{at.Path}({at.StartLinePosition.Line + 1},{at.StartLinePosition.Character + 1})",
                                                    $"error: {type.Name} derives from Godot.GodotObject, which needs Godot's source generators "
                                                    + "(the game's sdk/analyzers/Godot.SourceGenerators.dll), and this game has none: ship the mod built with the SDK instead");
                        break;
                    }
            }
        }
    }

    /// <summary>
    /// An analyzer assembly's name and content hash, for the cache key; a cache hit loads nothing of it.
    /// </summary>
    static string AnalyzerIdentity(string path) =>
        AnalyzerIdentities.GetOrAdd(Path.GetFullPath(path), full =>
            $"{Path.GetFileName(full)} {Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(full)))[..32]}");

    static AnalyzerAssembly LoadAnalyzers(string path) =>
        LoadedAnalyzers.GetOrAdd(Path.GetFullPath(path), full =>
        {
            var reference = new AnalyzerFileReference(full, new AnalyzerLoader());
            return new AnalyzerAssembly(reference.GetGenerators(LanguageNames.CSharp), reference.GetAnalyzers(LanguageNames.CSharp));
        });

    /// <summary>
    /// Analyzer assemblies go into the engine's load context, once per process (they are the game's, not a mod's), and
    /// use its Roslyn.
    /// </summary>
    sealed class AnalyzerLoader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath) { }

        public Assembly LoadFromPath(string fullPath) =>
            (AssemblyLoadContext.GetLoadContext(typeof(SourceCompiler).Assembly) ?? AssemblyLoadContext.Default).LoadFromAssemblyPath(fullPath);
    }

    /// <summary>
    /// The build properties the SDK's <c>Mod.props</c> makes visible to Godot's generators and analyzers, as a "tools project" sets them
    /// (mods.md §7.1): no <c>res://</c> script paths, no game entry point.
    /// </summary>
    sealed class ToolsProjectOptions : AnalyzerConfigOptionsProvider
    {
        static readonly Options Global = new(new Dictionary<string, string>
        {
            ["build_property.IsGodotToolsProject"] = "true",
            ["build_property.GodotSourceGenerators"] = "",
            ["build_property.GodotDisabledSourceGenerators"] = "",
            ["build_property.GodotProjectDir"] = "",
            ["build_property.GodotProjectDirBase64"] = "",
            // the game's analyzers check the open-by-default rule only where it is set (core.game's own projects)
            ["build_property.SadkOpenByDefault"] = "",
        });
        static readonly Options None = new(new Dictionary<string, string>());

        public override AnalyzerConfigOptions GlobalOptions => Global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => None;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => None;

        sealed class Options : AnalyzerConfigOptions
        {
            readonly Dictionary<string, string> values;
            public Options(Dictionary<string, string> values) => this.values = values;
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => values.TryGetValue(key, out value);
        }
    }
}
