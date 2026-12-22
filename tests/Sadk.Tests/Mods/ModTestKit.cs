using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// Builds mod folders for tests: a manifest, files, and the compiled test mods (copied by the test project's build
/// into <c>testmods/&lt;name&gt;/bin</c>). The sets it loads register into a scope of the kit's own (<see cref="TestScope"/>).
/// </summary>
sealed class ModTestKit : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "sadk-mods-" + Guid.NewGuid().ToString("N"));
    public string ModsFolder => Path.Combine(Root, "mods");
    public List<string> Log { get; } = new();
    readonly TestScope scope = new();

    public ModTestKit() => Directory.CreateDirectory(ModsFolder);

    public string Mod(string id, string version = "1.0.0", string extra = "", string? folder = null)
    {
        var dir = Path.Combine(ModsFolder, folder ?? id);
        Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(Path.Combine(dir, "mod.xml"), $"<Mod id=\"{id}\" version=\"{version}\"><Title>{id}</Title>{extra}</Mod>");
        return dir;
    }

    public void File(string modDir, string path, string text)
    {
        var p = Path.Combine(modDir, path);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, text);
    }

    /// <summary>
    /// A code mod: a test mod's compiled assembly as <c>bin/&lt;name&gt;.dll</c> of a new mod folder.
    /// </summary>
    public string CodeMod(string id, string assembly, string extra = "")
    {
        var dir = Mod(id, extra: $"<Assemblies><Simulation>bin/{assembly}.dll</Simulation></Assemblies>{extra}");
        var built = Path.Combine(AppContext.BaseDirectory, "testmods", assembly, "bin", assembly + ".dll");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        System.IO.File.Copy(built, Path.Combine(dir, "bin", assembly + ".dll"));
        return dir;
    }

    /// <summary>
    /// The mods folder's mods, with the given built-in mods (none unless named: most tests load test mods alone).
    /// </summary>
    public ModCatalog Catalog(params ModSource[] builtIns) => ModCatalog.Scan(builtIns, ModsFolder, Array.Empty<string>());

    /// <summary>
    /// The built-in <c>core.game</c> as the headless runner loads it: its simulation (<c>Sadk.Simulation</c>) with its data
    /// from the repository's <c>src/Base/core.game</c>.
    /// </summary>
    public static ModSource CoreGame()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Base", "core.game"))) dir = Path.GetDirectoryName(dir);
        return ModSource.BuiltIn(Path.Combine(dir ?? throw new DirectoryNotFoundException("src/Base/core.game"), "src", "Base", "core.game"));
    }

    public ModHost Host(VirtualFileSystem vfs, AssetLoaders loaders) => new()
    {
        Vfs = vfs, AssetLoaders = loaders, Log = line => { lock (Log) Log.Add(line); },
    };

    public void Dispose()
    {
        scope.Dispose();
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }
}
