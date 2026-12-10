using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sadk.Audit;

/// <summary>
/// What a project is to the audit.
/// </summary>
public enum ProjectRole
{
    /// <summary>
    /// The engine and its libraries (Sadk.Engine, Sadk.Session, Sadk.Formats, Sadk.Lua): read for their <c>[ModApi]</c>
    /// marks and as callees, not audited.
    /// </summary>
    Engine,

    /// <summary>
    /// The audited code: the built-in mods (Sadk.Simulation, Sadk.Client, Sadk.MainMenu) and the engine's Godot side
    /// (Sadk.Presentation).
    /// </summary>
    BaseGame,

    /// <summary>
    /// The repository's mods (src/Mods, tests/TestMods, tests/SimTestTypes, the Salzfeld test's source mod): what they call
    /// is the surface mods use.
    /// </summary>
    Mod,
}

/// <summary>
/// One C# project of the repository, compiled from its sources.
/// </summary>
/// <param name="Name">the project's file name without <c>.csproj</c> (the source mod: its folder's name)</param>
/// <param name="RelativeDirectory">its folder, relative to the repository and with <c>/</c></param>
/// <param name="Role">what it is to the audit</param>
/// <param name="Compilation">its sources and references</param>
public sealed record AuditProject(string Name, string RelativeDirectory, ProjectRole Role, CSharpCompilation Compilation);

/// <summary>
/// The repository's projects as Roslyn compilations, built from each project's sources and its restore output
/// (<c>obj/&lt;OS&gt;/project.assets.json</c>: the project references after MSBuild's evaluation, the packages' compile
/// assemblies, the targeting pack). A project must have been restored (built) once; source generators do not run, so
/// members they would add stay unbound (the error count per project says how many such places there are).
/// </summary>
public sealed class AuditWorkspace
{
    /// <summary>
    /// The audited projects.
    /// </summary>
    static readonly string[] BaseGameProjects =
        ["src/Sadk.Simulation", "src/Sadk.Client", "src/Sadk.MainMenu", "src/Sadk.MapEditor", "src/Sadk.Presentation"];

    /// <summary>
    /// The engine's projects (read for marks; dependencies of the rest).
    /// </summary>
    static readonly string[] EngineProjects = ["src/Sadk.Formats", "src/Sadk.Lua", "src/Sadk.Net", "src/Sadk.Engine", "src/Sadk.Session"];

    /// <summary>
    /// The folders whose projects are mods (each subfolder with a <c>.csproj</c>).
    /// </summary>
    static readonly string[] ModFolders = ["src/Mods", "tests/TestMods"];

    /// <summary>
    /// Single mod-like projects outside <see cref="ModFolders"/>.
    /// </summary>
    static readonly string[] ModProjects = ["tests/SimTestTypes", "tests/Sadk.TestTargets", "src/Sdk/example"];

    /// <summary>
    /// The Salzfeld test's source mod: plain <c>.cs</c> files the tests compile against core.game's simulation.
    /// </summary>
    const string SourceModFolder = "tests/Sadk.Tests/Simulation/SalzfeldSource";

    /// <summary>
    /// The implicit usings of <c>Microsoft.NET.Sdk</c>, for a project without a generated usings file.
    /// </summary>
    static readonly string[] ImplicitUsings =
        ["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

    /// <summary>
    /// Folders below a project that are never its sources.
    /// </summary>
    static readonly HashSet<string> SkippedFolders = new(StringComparer.Ordinal) { "obj", "bin", ".godot", "release" };

    /// <summary>
    /// The repository's root folder.
    /// </summary>
    public string Root { get; }

    /// <summary>
    /// Every loaded project, dependencies first.
    /// </summary>
    public IReadOnlyList<AuditProject> Projects => projects;

    readonly List<AuditProject> projects = [];
    readonly Dictionary<string, AuditProject> byName = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> csprojByName = new(StringComparer.Ordinal);
    readonly Dictionary<string, ProjectRole> roleByName = new(StringComparer.Ordinal);

    AuditWorkspace(string root) => Root = root;

    /// <summary>
    /// Loads the repository at <paramref name="root"/> (the folder that holds <c>Sadk.sln</c>).
    /// </summary>
    /// <exception cref="InvalidOperationException">a project was never restored</exception>
    public static AuditWorkspace Load(string root)
    {
        var ws = new AuditWorkspace(Path.GetFullPath(root));
        foreach (var dir in EngineProjects) ws.Register(dir, ProjectRole.Engine);
        foreach (var dir in BaseGameProjects) ws.Register(dir, ProjectRole.BaseGame);
        foreach (var folder in ModFolders)
        {
            var abs = Path.Combine(ws.Root, folder);
            if (!Directory.Exists(abs)) continue;
            foreach (var dir in Directory.GetDirectories(abs).Order(StringComparer.Ordinal))
            {
                if (Directory.GetFiles(dir, "*.csproj").Length > 0) ws.Register(Path.GetRelativePath(ws.Root, dir), ProjectRole.Mod);
            }
        }
        foreach (var dir in ModProjects)
        {
            if (Directory.Exists(Path.Combine(ws.Root, dir))) ws.Register(dir, ProjectRole.Mod);
        }
        foreach (var name in ws.csprojByName.Keys.ToList()) ws.Get(name);
        ws.LoadSourceMod();
        return ws;
    }

    void Register(string relativeDir, ProjectRole role)
    {
        var dir = Path.Combine(Root, relativeDir);
        var csproj = Directory.GetFiles(dir, "*.csproj").Single();
        var name = Path.GetFileNameWithoutExtension(csproj);
        csprojByName[name] = csproj;
        roleByName[name] = role;
    }

    /// <summary>
    /// The project <paramref name="name"/>, compiled on first use (its references first).
    /// </summary>
    AuditProject Get(string name)
    {
        if (byName.TryGetValue(name, out var done)) return done;
        var csproj = csprojByName.TryGetValue(name, out var path)
            ? path
            : throw new InvalidOperationException($"the audit does not know the project {name}");
        var dir = Path.GetDirectoryName(csproj)!;
        var project = XDocument.Load(csproj);
        var assets = Assets(dir, name);
        var references = new List<MetadataReference>();
        var projectRefs = new List<AuditProject>();
        foreach (var dependency in assets.Projects)
        {
            if (!csprojByName.ContainsKey(dependency)) throw new InvalidOperationException($"{name} references {dependency}, which the audit does not load");
            projectRefs.Add(Get(dependency));
        }
        references.AddRange(assets.Assemblies.Select(Reference));
        references.AddRange(projectRefs.Select(p => p.Compilation.ToMetadataReference()));

        var defines = new List<string> { "DEBUG", "TRACE", "NET", "NETCOREAPP" };
        defines.AddRange(TargetDefines(assets.Framework));
        foreach (var d in project.Descendants().Where(e => e.Name.LocalName == "DefineConstants"))
        {
            defines.AddRange(d.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(s => !s.StartsWith('$')));
        }
        var parse = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: defines);
        var removed = project.Descendants().Where(e => e.Name.LocalName == "Compile" && e.Attribute("Remove") is not null)
                             .Select(e => e.Attribute("Remove")!.Value.Replace('\\', '/').TrimEnd('*').TrimEnd('/'))
                             .ToList();
        var trees = new List<SyntaxTree>();
        foreach (var file in SourceFiles(dir, removed)) trees.Add(Parse(file, parse));
        if (GlobalUsingsFile(dir, name) is { } usings)
        {
            trees.Add(Parse(usings, parse));
        }
        else if (Property(project, "ImplicitUsings") is "enable" or "true")
        {
            trees.Add(CSharpSyntaxTree.ParseText(string.Join("\n", ImplicitUsings.Select(u => $"global using {u};")), parse, Path.Combine(dir, "ImplicitUsings.g.cs")));
        }
        var nullable = Property(project, "Nullable") is "enable" ? NullableContextOptions.Enable : NullableContextOptions.Disable;
        var compilation = CSharpCompilation.Create(Property(project, "AssemblyName") ?? name, trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: nullable, allowUnsafe: true));
        var result = new AuditProject(name, Relative(dir), roleByName[name], compilation);
        byName[name] = result;
        projects.Add(result);
        return result;
    }

    /// <summary>
    /// The Salzfeld test's source mod, compiled against core.game's simulation and everything it references.
    /// </summary>
    void LoadSourceMod()
    {
        var dir = Path.Combine(Root, SourceModFolder);
        if (!Directory.Exists(dir)) return;
        var sim = byName["Sadk.Simulation"];
        var parse = (CSharpParseOptions)sim.Compilation.SyntaxTrees.First().Options;
        var trees = SourceFiles(dir, []).Select(f => Parse(f, parse)).ToList();
        trees.Add(CSharpSyntaxTree.ParseText(string.Join("\n", ImplicitUsings.Select(u => $"global using {u};")), parse, Path.Combine(dir, "ImplicitUsings.g.cs")));
        var references = sim.Compilation.References.Append(sim.Compilation.ToMetadataReference());
        var compilation = CSharpCompilation.Create(Path.GetFileName(dir), trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var project = new AuditProject(Path.GetFileName(dir), SourceModFolder, ProjectRole.Mod, compilation);
        byName[project.Name] = project;
        projects.Add(project);
    }

    /// <summary>
    /// One reference per assembly file for all projects, so the projects see the same framework and package symbols.
    /// </summary>
    readonly Dictionary<string, MetadataReference> referencesByPath = new(StringComparer.Ordinal);

    MetadataReference Reference(string path)
    {
        if (!referencesByPath.TryGetValue(path, out var r)) referencesByPath[path] = r = MetadataReference.CreateFromFile(path);
        return r;
    }

    static SyntaxTree Parse(string file, CSharpParseOptions options) =>
        CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, file);

    /// <summary>
    /// A project's <c>.cs</c> files as MSBuild's default glob finds them, without the build folders and the
    /// <c>Compile Remove</c> folders.
    /// </summary>
    static IEnumerable<string> SourceFiles(string dir, IReadOnlyList<string> removed)
    {
        var stack = new Stack<string>([dir]);
        var files = new List<string>();
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            files.AddRange(Directory.GetFiles(d, "*.cs"));
            foreach (var sub in Directory.GetDirectories(d))
            {
                var rel = Path.GetRelativePath(dir, sub).Replace('\\', '/');
                if (SkippedFolders.Contains(Path.GetFileName(sub)) || removed.Any(r => r.Length > 0 && rel == r)) continue;
                stack.Push(sub);
            }
        }
        return files.Order(StringComparer.Ordinal);
    }

    /// <summary>
    /// The usings file the build generated (ImplicitUsings and the project's <c>Using</c> items), if there is one.
    /// </summary>
    static string? GlobalUsingsFile(string dir, string name)
    {
        var obj = Path.Combine(dir, "obj");
        if (!Directory.Exists(obj)) return null;
        return Directory.GetFiles(obj, "*.GlobalUsings.g.cs", SearchOption.AllDirectories)
                        .OrderBy(f => f.Contains(Path.DirectorySeparatorChar + OsFolder + Path.DirectorySeparatorChar) ? 0 : 1)
                        .ThenBy(f => f.Contains("Debug") ? 0 : 1)
                        .ThenBy(f => f, StringComparer.Ordinal)
                        .FirstOrDefault();
    }

    /// <summary>
    /// The OS folder of the build's <c>obj/</c> (Directory.Build.props: <c>obj/$(OS)/</c>).
    /// </summary>
    static string OsFolder => OperatingSystem.IsWindows() ? "Windows_NT" : "Unix";

    static string? Property(XDocument project, string name) =>
        project.Descendants().FirstOrDefault(e => e.Name.LocalName == name && !e.HasElements)?.Value.Trim();

    static IEnumerable<string> TargetDefines(string framework)
    {
        var m = Regex.Match(framework, @"^net(\d+)\.(\d+)$");
        if (!m.Success) yield break;
        int major = int.Parse(m.Groups[1].Value), minor = int.Parse(m.Groups[2].Value);
        yield return $"NET{major}_{minor}";
        for (int v = 5; v <= major; v++) yield return $"NET{v}_0_OR_GREATER";
        foreach (var v in new[] { "1_0", "1_1", "2_0", "2_1", "2_2", "3_0", "3_1" }) yield return $"NETCOREAPP{v}_OR_GREATER";
    }

    /// <summary>
    /// What the restore resolved for one project.
    /// </summary>
    /// <param name="Framework">the target framework</param>
    /// <param name="Projects">the referenced projects, transitive ones included</param>
    /// <param name="Assemblies">the compile assemblies of the packages and the targeting pack</param>
    sealed record RestoreAssets(string Framework, List<string> Projects, List<string> Assemblies);

    static RestoreAssets Assets(string dir, string name)
    {
        var file = Path.Combine(dir, "obj", OsFolder, "project.assets.json");
        if (!File.Exists(file))
        {
            file = Directory.Exists(Path.Combine(dir, "obj"))
                ? Directory.GetFiles(Path.Combine(dir, "obj"), "project.assets.json", SearchOption.AllDirectories).FirstOrDefault() ?? file
                : file;
        }
        if (!File.Exists(file)) throw new InvalidOperationException($"{name} was not restored: build the solution first ({Path.GetDirectoryName(file)})");
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var root = doc.RootElement;
        var folders = root.GetProperty("packageFolders").EnumerateObject().Select(p => p.Name).ToList();
        var target = root.GetProperty("targets").EnumerateObject().First();
        var framework = target.Name.Split('/')[0];
        var projectRefs = new List<string>();
        var assemblies = new List<string>();
        foreach (var lib in target.Value.EnumerateObject())
        {
            var (id, version) = (lib.Name.Split('/')[0], lib.Name.Split('/')[1]);
            var type = lib.Value.GetProperty("type").GetString();
            if (type == "project")
            {
                projectRefs.Add(id);
                continue;
            }
            if (!lib.Value.TryGetProperty("compile", out var compile)) continue;
            foreach (var asset in compile.EnumerateObject().Select(a => a.Name).Where(a => a.EndsWith(".dll", StringComparison.Ordinal)))
            {
                var path = folders.Select(f => Path.Combine(f, id.ToLowerInvariant(), version.ToLowerInvariant(), asset)).FirstOrDefault(File.Exists);
                if (path is not null) assemblies.Add(path);
            }
        }
        assemblies.AddRange(TargetingPack(root, folders, framework));
        return new RestoreAssets(framework, projectRefs, assemblies);
    }

    /// <summary>
    /// The reference assemblies of <c>Microsoft.NETCore.App.Ref</c>: the ones the restore downloaded (a framework older than
    /// the SDK's), else the SDK's own in its <c>packs/</c> folder (the SDK's framework, which the restore does not download),
    /// else the running runtime's assemblies.
    /// </summary>
    static IEnumerable<string> TargetingPack(JsonElement root, List<string> folders, string framework)
    {
        if (root.GetProperty("project").GetProperty("frameworks").TryGetProperty(framework, out var fw))
        {
            if (fw.TryGetProperty("downloadDependencies", out var downloads))
            {
                foreach (var d in downloads.EnumerateArray().Where(d => d.GetProperty("name").GetString() == "Microsoft.NETCore.App.Ref"))
                {
                    var version = d.GetProperty("version").GetString()!.Trim('[', ']').Split(',')[0].Trim();
                    foreach (var folder in folders)
                    {
                        var refDir = Path.Combine(folder, "microsoft.netcore.app.ref", version, "ref", framework);
                        if (Directory.Exists(refDir)) return Directory.GetFiles(refDir, "*.dll");
                    }
                }
            }
            // <dotnet>/sdk/<version>/PortableRuntimeIdentifierGraph.json names the SDK that restored the project
            if (fw.TryGetProperty("runtimeIdentifierGraphPath", out var graph) && graph.GetString() is { Length: > 0 } graphPath
                && Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(graphPath))) is { } dotnet
                && Path.Combine(dotnet, "packs", "Microsoft.NETCore.App.Ref") is var packs && Directory.Exists(packs))
            {
                foreach (var version in Directory.GetDirectories(packs).Select(Path.GetFileName)
                             .OrderByDescending(v => Version.TryParse(v, out var parsed) ? parsed : new Version()))
                {
                    var refDir = Path.Combine(packs, version!, "ref", framework);
                    if (Directory.Exists(refDir)) return Directory.GetFiles(refDir, "*.dll");
                }
            }
        }
        return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
               .Where(p => Path.GetFileName(p) is var f && (f.StartsWith("System.", StringComparison.Ordinal) || f.StartsWith("Microsoft.Win32.", StringComparison.Ordinal)
                                                             || f is "mscorlib.dll" or "netstandard.dll" or "Microsoft.CSharp.dll" or "Microsoft.VisualBasic.dll"));
    }

    /// <summary>
    /// <paramref name="path"/> relative to the repository, with <c>/</c>.
    /// </summary>
    public string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    /// <summary>
    /// The project <paramref name="name"/>, or null.
    /// </summary>
    public AuditProject? Find(string name) => byName.GetValueOrDefault(name);
}
