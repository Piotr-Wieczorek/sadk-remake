using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Sadk.Audit;

/// <summary>
/// What a project is to the audit: the MSBuild property <c>SadkAuditRole</c> of its project file (or of a file it imports, or
/// of the nearest <c>Directory.Build.props</c> above it). A project without one is not read, unless an audited project
/// references it.
/// </summary>
public enum ProjectRole
{
    /// <summary>
    /// The engine and its libraries (Sadk.Formats, Sadk.Lua, Sadk.Net, Sadk.Engine, Sadk.Session, Sadk.Convert): read for
    /// their <c>[ModApi]</c> marks, their events and as callees, not audited.
    /// </summary>
    Engine,

    /// <summary>
    /// The audited code: the built-in mods (Sadk.Simulation, Sadk.Client, Sadk.MainMenu, Sadk.MapEditor) and the engine's
    /// Godot side (Sadk.Presentation).
    /// </summary>
    BaseGame,

    /// <summary>
    /// The repository's mods (every project below src/Mods through the SDK's <c>src/Sdk/Mod.props</c>, below tests/TestMods through its
    /// <c>Directory.Build.props</c>, tests/SimTestTypes, tests/Sadk.TestTargets, the SDK's example, and the Salzfeld test's
    /// source mod): what they call is the surface mods use.
    /// </summary>
    Mod,
}

/// <summary>
/// One C# project of the repository, compiled from its sources.
/// </summary>
/// <param name="Name">the project's file name without <c>.csproj</c> (the source mod: its folder's name)</param>
/// <param name="RelativeDirectory">its folder, relative to the repository and with <c>/</c></param>
/// <param name="Role">what it is to the audit</param>
/// <param name="Compilation">its sources and references, with what the read model's generator writes for it</param>
public sealed record AuditProject(string Name, string RelativeDirectory, ProjectRole Role, CSharpCompilation Compilation)
{
    /// <summary>
    /// The project's own files (and its usings file): the compilation's trees but the generated ones, whose path is the
    /// generator's hint, not a file of the repository.
    /// </summary>
    public IEnumerable<SyntaxTree> SourceTrees => Compilation.SyntaxTrees.Where(t => Path.IsPathRooted(t.FilePath));
}

/// <summary>
/// The repository's projects as Roslyn compilations, built from each project's sources and its restore output
/// (<c>obj/&lt;OS&gt;/project.assets.json</c>: the project references after MSBuild's evaluation, the packages' compile
/// assemblies, the targeting pack). A project must have been restored (built) once; source generators do not run, so
/// members they would add stay unbound (the error count per project says how many such places there are).
/// </summary>
public sealed class AuditWorkspace
{
    /// <summary>
    /// The folders searched for project files that declare a role (<see cref="ProjectRole"/>).
    /// </summary>
    static readonly string[] ProjectFolders = ["src", "tests"];

    /// <summary>
    /// The MSBuild property that names a project's role.
    /// </summary>
    const string RoleProperty = "SadkAuditRole";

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
        var withRole = new List<(string Name, ProjectRole Role)>();
        foreach (var folder in ProjectFolders.Select(f => Path.Combine(ws.Root, f)).Where(Directory.Exists))
        {
            foreach (var csproj in ProjectFiles(folder))
            {
                var name = Path.GetFileNameWithoutExtension(csproj);
                ws.csprojByName[name] = csproj;
                if (ws.RoleOf(csproj) is { } role) withRole.Add((name, role));
            }
        }
        // the engine first, then the base game, then the mods, each in ordinal order: dependencies load before the projects
        // that need them either way
        foreach (var (name, role) in withRole.OrderBy(p => p.Role).ThenBy(p => p.Name, StringComparer.Ordinal))
        {
            ws.roleByName[name] = role;
        }
        foreach (var (name, _) in withRole.OrderBy(p => p.Role).ThenBy(p => p.Name, StringComparer.Ordinal)) ws.Get(name);
        ws.LoadSourceMod();
        return ws;
    }

    /// <summary>
    /// The project files below <paramref name="folder"/>, without the build folders.
    /// </summary>
    static IEnumerable<string> ProjectFiles(string folder)
    {
        var stack = new Stack<string>([folder]);
        var found = new List<string>();
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            found.AddRange(Directory.GetFiles(d, "*.csproj"));
            foreach (var sub in Directory.GetDirectories(d).Where(s => !SkippedFolders.Contains(Path.GetFileName(s)))) stack.Push(sub);
        }
        return found.Order(StringComparer.Ordinal);
    }

    /// <summary>
    /// A project's role: <see cref="RoleProperty"/> in its project file, else in a file it imports by a path relative to
    /// it, else in the nearest <c>Directory.Build.props</c> at or above its folder (within the repository), as MSBuild would
    /// find it for this repository's files; null when none sets it.
    /// </summary>
    ProjectRole? RoleOf(string csproj)
    {
        var value = PropertyIn(csproj, depth: 0);
        for (var dir = Path.GetDirectoryName(csproj); value is null && dir is not null && dir.StartsWith(Root, StringComparison.Ordinal);
             dir = Path.GetDirectoryName(dir))
        {
            var props = Path.Combine(dir, "Directory.Build.props");
            if (File.Exists(props))
            {
                value = PropertyIn(props, depth: 0);
                break;
            }
        }
        if (value is null) return null;
        return Enum.TryParse<ProjectRole>(value, ignoreCase: false, out var role)
            ? role
            : throw new InvalidOperationException($"{Relative(csproj)}: {RoleProperty} is {value}, not one of {string.Join(", ", Enum.GetNames<ProjectRole>())}");
    }

    /// <summary>
    /// The value of <see cref="RoleProperty"/> in an MSBuild file, or in the files it imports by a relative path.
    /// </summary>
    static string? PropertyIn(string file, int depth)
    {
        var doc = XDocument.Load(file);
        if (Property(doc, RoleProperty) is { Length: > 0 } value) return value;
        if (depth > 4) return null;
        foreach (var import in doc.Descendants().Where(e => e.Name.LocalName == "Import").Select(e => e.Attribute("Project")?.Value))
        {
            if (import is null || import.Contains("$([", StringComparison.Ordinal)) continue;
            var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!,
                import.Replace("$(MSBuildThisFileDirectory)", "", StringComparison.Ordinal).Replace('\\', '/')));
            if (File.Exists(path) && PropertyIn(path, depth + 1) is { } found) return found;
        }
        return null;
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
            if (!csprojByName.ContainsKey(dependency)) throw new InvalidOperationException($"{name} references {dependency}, which the audit does not find");
            if (!roleByName.ContainsKey(dependency)) throw new InvalidOperationException($"{name} references {dependency}, which declares no {RoleProperty}");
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
        // the read model's generator, where the project runs it: its change streams' members and events are what the code
        // that uses them compiles against
        if (project.Descendants().Any(e => e.Name.LocalName == "ProjectReference"
                && (e.Attribute("Include")?.Value ?? "").Replace('\\', '/').EndsWith("/Sadk.ReadModel.Generator.csproj", StringComparison.Ordinal)
                && e.Attribute("OutputItemType")?.Value == "Analyzer"))
        {
            CSharpGeneratorDriver.Create(new[] { new Sadk.ReadModel.Generator.ReadModelGenerator().AsSourceGenerator() }, parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out _);
            compilation = (CSharpCompilation)generated;
        }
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
