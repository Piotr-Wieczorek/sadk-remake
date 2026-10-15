using Godot;
using Sadk.Engine.Assets;

namespace Sadk.Presentation.Assets;

/// <summary>
/// Makes the virtual file system reachable through Godot's <c>ResourceLoader</c> under the scheme <c>vfs://</c>
/// (<c>vfs://shaders/sadk/globals.gdshaderinc</c> is the logical path <c>shaders/sadk/globals.gdshaderinc</c> as the
/// layers resolve it). Registered at the front of Godot's loaders, it answers <c>ResourceLoader.Exists</c> and
/// <c>ResourceLoader.Load</c> for every <c>vfs://</c> path and leaves every other path to Godot's own loaders.
/// <list type="bullet">
/// <item><description>Shaders and shader includes are made here, so Godot's shader preprocessor resolves their
/// <c>#include</c> lines through this loader: <c>vfs://…</c> paths and paths relative to the including file. The shader
/// keeps its includes as dependencies and recompiles when one of them changes.</description></item>
/// <item><description>Every other kind comes from the game's <c>AssetCache</c> (textures, sounds, fonts, models), so a
/// resource is decoded once whichever way it is asked for.</description></item>
/// <item><description>Godot's text and binary resources (<c>.tres</c>, <c>.res</c>, <c>.tscn</c>, <c>.scn</c>) are read by
/// Godot's own loaders from the layer's file on disk; their references to <c>vfs://</c> paths come back here. A file
/// inside a zip layer has no disk path and is not loaded.</description></item>
/// </list>
/// <para>
/// Godot caches what a loader returns by path. When a layer leaves the file system, <see cref="Evict"/> takes its
/// paths out of that cache, so a later load sees the layers that are left.
/// </para>
/// </summary>
public partial class VfsResourceLoader : ResourceFormatLoader
{
    /// <summary>
    /// The scheme of virtual-file-system paths in Godot.
    /// </summary>
    public const string Scheme = "vfs://";

    static readonly string[] GodotResourceExtensions = { ".tres", ".res", ".tscn", ".scn" };

    readonly AssetCache cache = null!;

    /// <summary>
    /// For Redot, which makes a script type's objects itself in some cases; a loader is always made with its cache.
    /// </summary>
    public VfsResourceLoader() { }

    public VfsResourceLoader(AssetCache cache)
    {
        this.cache = cache;
        cache.Vfs.Unmounted += Evict;
    }

    /// <summary>
    /// The Godot path of a logical path.
    /// </summary>
    public static string PathOf(string logicalPath) => Scheme + LogicalPath.Normalize(logicalPath);

    /// <summary>
    /// The logical path of a Godot path, or null when it is not a <c>vfs://</c> path.
    /// </summary>
    public static string? LogicalOf(string path) =>
        path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) ? LogicalPath.Normalize(path[Scheme.Length..]) : null;

    /// <summary>
    /// Registers a loader at the front of Godot's loaders; <see cref="Unregister"/> takes it away again.
    /// </summary>
    public static VfsResourceLoader Register(AssetCache cache)
    {
        var loader = new VfsResourceLoader(cache);
        ResourceLoader.AddResourceFormatLoader(loader, atFront: true);
        return loader;
    }

    public void Unregister()
    {
        cache.Vfs.Unmounted -= Evict;
        ResourceLoader.RemoveResourceFormatLoader(this);
    }

    public override string[] _GetRecognizedExtensions() =>
        AssetKinds.All.SelectMany(k => k.Extensions).Concat(new[] { ".gdshaderinc" }).Concat(GodotResourceExtensions)
            .Select(e => e.TrimStart('.')).Distinct().ToArray();

    public override bool _RecognizePath(string path, StringName type) => path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    public override bool _HandlesType(StringName type) => true;

    public override string _GetResourceType(string path) => LogicalPath.Extension(path) switch
    {
        ".gdshader" => "Shader",
        ".gdshaderinc" => "ShaderInclude",
        ".tres" or ".res" => "Resource",
        ".tscn" or ".scn" => "PackedScene",
        var ext when AssetKinds.Texture.Accepts(ext) => "Texture2D",
        var ext when AssetKinds.Sound.Accepts(ext) => "AudioStream",
        var ext when AssetKinds.Font.Accepts(ext) => "FontFile",
        _ => "",
    };

    public override bool _Exists(string path) => LogicalOf(path) is { } p && cache.Vfs.Find(p) is not null;

    public override Variant _Load(string path, string originalPath, bool useSubThreads, int cacheMode)
    {
        if (LogicalOf(path) is not { } logical || cache.Vfs.Find(logical) is not { } entry) return (int)Error.FileNotFound;
        // Godot caches by the exact spelling, the file system ignores case: two spellings would make two resources
        if (!string.Equals(logical, entry.Path, StringComparison.Ordinal))
            GD.PushWarning($"{path}: the file is spelled {PathOf(entry.Path)}; Godot caches resources by the exact spelling");
        var ext = LogicalPath.Extension(logical);
        try
        {
            switch (ext)
            {
                case ".gdshaderinc":
                    {
                        // the path first: the include's own includes are resolved against it
                        var inc = new ShaderInclude();
                        inc.TakeOverPath(path);
                        inc.Code = ReadText(entry);
                        return inc;
                    }
                case ".gdshader":
                    {
                        var shader = new Shader();
                        shader.TakeOverPath(path);
                        var code = ReadText(entry);
                        CheckIncludes(path, code, new List<string>());
                        shader.Code = code;
                        return shader;
                    }
            }
            if (GodotResourceExtensions.Contains(ext))
            {
                if (entry.Layer is not DirectoryLayer dir) return (int)Error.FileUnrecognized;
                var file = System.IO.Path.Combine(dir.Root, entry.Path);
                return ResourceLoader.Load(file, "", (ResourceLoader.CacheMode)cacheMode) is { } r ? r : (int)Error.CantOpen;
            }
            var kind = AssetKinds.All.FirstOrDefault(k => k.Accepts(ext));
            if (kind is null) return (int)Error.FileUnrecognized;
            return cache.Load<object>(logical, kind) is Resource res ? res : (int)Error.FileUnrecognized;
        }
        catch (AssetLoadException e)
        {
            GD.PushError($"{path}: {e.Message}");
            return (int)Error.FileCorrupt;
        }
    }

    string ReadText(VfsEntry entry) => System.Text.Encoding.UTF8.GetString(cache.Vfs.ReadAllBytes(entry));

    [System.Text.RegularExpressions.GeneratedRegex("""^\s*#include\s+"([^"]+)"\s*$""")]
    private static partial System.Text.RegularExpressions.Regex IncludeLine();

    /// <summary>
    /// Reports a missing or cyclic include with the file and line that names it. Godot's preprocessor finds these too,
    /// but <c>Shader.Code</c> drops its errors and compiles the code unexpanded, which reports only "Unknown character
    /// '#'" (scene/resources/shader.cpp, <c>Shader::set_code</c>). Paths are resolved as the preprocessor resolves them
    /// (servers/rendering/shader_preprocessor.cpp, <c>process_include</c>): a relative path against the including file's
    /// folder.
    /// </summary>
    void CheckIncludes(string path, string code, List<string> stack)
    {
        if (stack.Contains(path))
        {
            GD.PushError($"{string.Join(" → ", stack)} → {path}: cyclic include");
            return;
        }
        stack.Add(path);
        var lines = code.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var m = IncludeLine().Match(lines[i]);
            if (!m.Success) continue;
            var name = m.Groups[1].Value;
            var target = name.SimplifyPath();
            if (target.IsRelativePath()) target = path.GetBaseDir().PathJoin(target).SimplifyPath();
            if (!ResourceLoader.Exists(target)) GD.PushError($"{path}:{i + 1}: include \"{name}\" not found ({target})");
            else if (LogicalOf(target) is { } l && cache.Vfs.Find(l) is { } e) CheckIncludes(target, ReadText(e), stack);
        }
        stack.RemoveAt(stack.Count - 1);
    }

    /// <summary>
    /// Takes every path of a layer out of Godot's resource cache (the layer left the file system): the resources stay
    /// valid for whoever holds them, but a new load no longer returns them.
    /// </summary>
    public static void Evict(VfsLayer layer)
    {
        foreach (var e in layer.Entries)
        {
            var path = PathOf(e.Path);
            if (ResourceLoader.HasCached(path) && ResourceLoader.GetCachedRef(path) is { } r) r.ResourcePath = "";
        }
    }
}
