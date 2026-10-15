using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// Builds mod folders for tests: a manifest, files, and the compiled test mods (copied by the test project's build
/// into `testmods/<name>/bin`).
sealed class ModTestKit : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "sadk-mods-" + Guid.NewGuid().ToString("N"));
    public string ModsFolder => Path.Combine(Root, "mods");
    public string BaseAssets => Path.Combine(Root, "base-assets");
    public List<string> Log { get; } = new();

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

    /// A code mod: a test mod's compiled assembly as `bin/<name>.dll` of a new mod folder.
    public string CodeMod(string id, string assembly, bool simulation = true)
    {
        var dir = Mod(id, extra: $"<Simulation>{simulation.ToString().ToLowerInvariant()}</Simulation><Assemblies><Simulation>bin/{assembly}.dll</Simulation></Assemblies>");
        var built = Path.Combine(AppContext.BaseDirectory, "testmods", assembly, "bin", assembly + ".dll");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        System.IO.File.Copy(built, Path.Combine(dir, "bin", assembly + ".dll"));
        return dir;
    }

    public ModSource BaseSource() => new()
    {
        Manifest = new ModManifest { Id = "base", Version = new SemVer(1, 0, 0), Simulation = true },
        Origin = ModOrigin.BuiltIn,
        Location = BaseAssets,
    };

    public ModCatalog Catalog() => ModCatalog.Scan(new[] { BaseSource() }, ModsFolder, Array.Empty<string>());

    public ModHost Host(VirtualFileSystem vfs, AssetLoaders loaders) => new()
    {
        Vfs = vfs, AssetLoaders = loaders, Log = line => { lock (Log) Log.Add(line); },
    };

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }
}
