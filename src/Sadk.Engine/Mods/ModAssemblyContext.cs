using System.Reflection;
using System.Runtime.Loader;
using Sadk.Engine.Assets;

namespace Sadk.Engine.Mods;

/// One collectible load context per mod (docs/remake/mods.md §7.1, unloadable since the maintainer chose in-process
/// unloading). The engine, `base`, Harmony, Godot and the .NET libraries resolve to the instances already loaded, in
/// the context that loaded the engine (in an exported Redot game that is not .NET's default context), so mods share
/// their types; anything else comes from the mod's own `bin/`, so two mods may carry different versions of a library.
public sealed class ModAssemblyContext : AssemblyLoadContext
{
    static readonly string[] SharedPrefixes =
    {
        "Sadk.", "System.", "Microsoft.", "MonoMod.", "Mono.Cecil",
    };

    static readonly HashSet<string> SharedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "mscorlib", "netstandard", "System", "0Harmony", "GodotSharp", "RedotSharp", "GodotSharpEditor",
    };

    readonly AssemblyLoadContext host = GetLoadContext(typeof(ModAssemblyContext).Assembly) ?? Default;
    readonly VfsLayer files;
    readonly string binFolder;

    public string ModId { get; }

    public ModAssemblyContext(string modId, VfsLayer files, string binFolder = "bin") : base($"mod:{modId}", isCollectible: true)
    {
        ModId = modId;
        this.files = files;
        this.binFolder = binFolder;
    }

    public static bool IsShared(AssemblyName name) =>
        name.Name is { } n && (SharedNames.Contains(n) || SharedPrefixes.Any(p => n.StartsWith(p, StringComparison.Ordinal)));

    protected override Assembly? Load(AssemblyName name)
    {
        if (IsShared(name)) return host.LoadFromAssemblyName(name);
        return LoadFromMod($"{binFolder}/{name.Name}.dll");
    }

    /// An assembly of the mod's files, by path inside the mod (`bin/Mod.dll`); read into memory, so a zip mod works
    /// the same and no file stays locked.
    public Assembly? LoadFromMod(string path)
    {
        if (!files.TryGet(LogicalPath.Key(path), out var entry)) return null;
        var bytes = files.ReadAllBytes(entry);
        byte[]? pdb = files.TryGet(LogicalPath.Key(System.IO.Path.ChangeExtension(path, ".pdb")), out var p) ? files.ReadAllBytes(p) : null;
        return pdb is null ? LoadFromStream(new MemoryStream(bytes)) : LoadFromStream(new MemoryStream(bytes), new MemoryStream(pdb));
    }
}
