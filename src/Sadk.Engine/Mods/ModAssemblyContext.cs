using System.Reflection;
using System.Runtime.Loader;
using Sadk.Engine.Assets;

namespace Sadk.Engine.Mods;

/// <summary>
/// One collectible load context per mod (docs/remake/mods.md §7.1, unloadable since the maintainer chose in-process
/// unloading). The engine, <c>base</c>, Harmony, Godot and the .NET libraries resolve to the instances already loaded, in
/// the context that loaded the engine (in an exported Godot game that is not .NET's default context), so mods share
/// their types; the built-in base game's assemblies (<c>Sadk.Simulation</c>, <c>Sadk.Client</c>, <c>Sadk.MainMenu</c>) are
/// the engine's. A mod's reference to an assembly of another mod it depends on resolves to the copy that mod loaded, so
/// both use the same types; anything else comes from the mod's
/// own <c>bin/</c>, so two mods may carry different versions of a library.
/// </summary>
public sealed class ModAssemblyContext : AssemblyLoadContext
{
    static readonly string[] SharedPrefixes =
    {
        "Sadk.", "System.", "Microsoft.", "MonoMod.", "Mono.Cecil",
    };

    static readonly HashSet<string> SharedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "mscorlib", "netstandard", "System", "0Harmony", "GodotSharp", "GodotSharpEditor",
    };

    readonly AssemblyLoadContext host = GetLoadContext(typeof(ModAssemblyContext).Assembly) ?? Default;
    readonly VfsLayer files;
    readonly string binFolder;
    readonly Func<AssemblyName, Assembly?>? fromDependencies;

    public string ModId { get; }

    /// <summary>
    /// <c>fromDependencies</c>: the assembly of that name among the code of the mods this one depends on, if any.
    /// </summary>
    public ModAssemblyContext(string modId, VfsLayer files, string binFolder = "bin", Func<AssemblyName, Assembly?>? fromDependencies = null)
        : base($"mod:{modId}", isCollectible: true)
    {
        ModId = modId;
        this.files = files;
        this.binFolder = binFolder;
        this.fromDependencies = fromDependencies;
    }

    public static bool IsShared(AssemblyName name) =>
        name.Name is { } n && (SharedNames.Contains(n) || SharedPrefixes.Any(p => n.StartsWith(p, StringComparison.Ordinal)));

    protected override Assembly? Load(AssemblyName name)
    {
        if (IsShared(name)) return host.LoadFromAssemblyName(name);
        // a dependency's code before the mod's own copy, which a mod may have shipped by mistake: one type identity
        return fromDependencies?.Invoke(name) ?? LoadFromMod($"{binFolder}/{name.Name}.dll");
    }

    /// <summary>
    /// An assembly of the mod's files, by path inside the mod (<c>bin/Mod.dll</c>); read into memory, so a zip mod works
    /// the same and no file stays locked.
    /// </summary>
    public Assembly? LoadFromMod(string path)
    {
        if (!files.TryGet(LogicalPath.Key(path), out var entry)) return null;
        var bytes = files.ReadAllBytes(entry);
        byte[]? pdb = files.TryGet(LogicalPath.Key(System.IO.Path.ChangeExtension(path, ".pdb")), out var p) ? files.ReadAllBytes(p) : null;
        return LoadFromImage(bytes, pdb);
    }

    readonly Dictionary<string, byte[]> images = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// An assembly from its image and symbols: a source part the game compiled (mods.md §7.5), or a file of the mod
    /// (<see cref="LoadFromMod"/>). The image is kept by name (<see cref="ImageOf"/>).
    /// </summary>
    public Assembly LoadFromImage(byte[] image, byte[]? pdb)
    {
        var asm = pdb is null ? LoadFromStream(new MemoryStream(image)) : LoadFromStream(new MemoryStream(image), new MemoryStream(pdb));
        images[asm.GetName().Name!] = image;
        return asm;
    }

    /// <summary>
    /// The image of an assembly this context loaded, by its name: what a source part that uses it compiles against (its
    /// own mod's other parts, or a mod that depends on this one).
    /// </summary>
    public byte[]? ImageOf(string name) => images.GetValueOrDefault(name);
}
