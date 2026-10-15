using System.Collections.Concurrent;
using System.Security.Cryptography;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Formats.Resources;

namespace Sadk.Presentation.Assets;

/// <summary>
/// Makes the virtual file system reachable through Godot's <c>ResourceLoader</c>, for every asset kind, under two schemes:
/// <list type="bullet">
/// <item><description><c>vfs://</c> names one file as the layers resolve it: <c>vfs://shaders/sadk/globals.gdshaderinc</c> is the
/// logical path <c>shaders/sadk/globals.gdshaderinc</c>. As everywhere in the file system, the extension is a hint: when no
/// layer has the exact file, the kind's lookup by stem decides (<c>vfs://…/x.dds</c> finds a mod's
/// <c>x.png</c>).</description></item>
/// <item><description><c>doc://</c> names a presentation document as the loaded mod set merged and patched it
/// (<c>doc://game/settings/graphics.xml</c>, <c>PresentationDocuments</c>); there is none while no mod set is
/// loaded.</description></item>
/// </list>
/// Registered at the front of Godot's loaders, it answers <c>ResourceLoader.Exists</c> and <c>ResourceLoader.Load</c>
/// (threaded loads included) for those paths and leaves every other path to Godot's own loaders. What it returns:
/// <list type="table">
/// <listheader><term>files</term><description>resource</description></listheader>
/// <item><term>textures (cube maps too), sounds, fonts</term><description>the resource the <c>AssetCache</c> holds</description></item>
/// <item><term><c>.gdshader</c>, <c>.gdshaderinc</c></term><description>a <c>Shader</c> or <c>ShaderInclude</c> with its path, so
/// Godot's preprocessor resolves includes through this loader (a relative path against the including file) and a shader
/// recompiles when an include changes; the <c>AssetCache</c>'s shaders are these</description></item>
/// <item><term>models (<c>.glb</c>, <c>.gltf</c>, <c>.kex</c>)</term><description>a <c>PackedScene</c> of the cached model's node
/// tree (<c>ModelLoader.Instantiate</c>)</description></item>
/// <item><term>text tables (<c>.txt</c>)</term><description>a <c>Translation</c> (<see cref="VfsTextTable"/>) around the cached
/// table</description></item>
/// <item><term><c>.tres</c>, <c>.res</c>, <c>.tscn</c>, <c>.scn</c></term><description>the resource Godot's own loader reads,
/// with its <c>vfs://</c> path; see below</description></item>
/// <item><term>every other kind (XML, Lua, effects, map packages, GLSL, a mod's own kinds)</term><description>a
/// <see cref="VfsAsset"/> around the cached object</description></item>
/// </list>
/// <para>
/// Godot's own loaders read only real files. A directory layer's <c>.tres</c>, <c>.res</c>, <c>.tscn</c> or <c>.scn</c> is read in
/// place; any other layer's (a zipped mod, a map package) from a copy in <c>user://vfs-cache/&lt;layer&gt;/</c> named by its
/// content. Godot resolves a text resource's relative external-resource paths against the folder of the file it reads,
/// so they are written against the file's <c>vfs://</c> folder first (<c>TextResourcePaths</c>; a file that has some is
/// read from a copy in a directory layer too). A binary resource's relative paths are not rewritten: it must name its
/// files by <c>vfs://</c> paths.
/// </para>
/// <para>
/// Godot caches what a loader returns by path; the <c>AssetCache</c> stays the owner of the decoded assets. Godot's entry
/// is dropped (the resource stays valid for whoever holds it) when the layer that provided it leaves the file system,
/// when a layer mounted on top shadows it, when the <c>AssetCache</c> is cleared, and, for <c>doc://</c>, when the mod set's
/// documents change. A layer's copies are deleted when it leaves.
/// </para>
/// </summary>
public partial class VfsResourceLoader : ResourceFormatLoader
{
    /// <summary>
    /// The scheme of one file of the virtual file system.
    /// </summary>
    public const string Scheme = "vfs://";

    /// <summary>
    /// The scheme of a merged and patched presentation document.
    /// </summary>
    public const string DocumentScheme = "doc://";

    /// <summary>
    /// The folder of the copies Godot's own loaders read (a layer without files on disk), one folder per layer.
    /// </summary>
    public const string CopyFolder = "user://vfs-cache";

    static readonly string[] GodotResourceExtensions = { ".tres", ".res", ".tscn", ".scn" };
    static readonly string[] TextResourceExtensions = { ".tres", ".tscn" };

    readonly AssetCache cache = null!;
    readonly ConcurrentDictionary<string, VfsLayer> loaded = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, byte> documentsLoaded = new(StringComparer.Ordinal);
    PresentationDocuments? documents;

    /// <summary>
    /// For Godot, which makes a script type's objects itself in some cases; a loader is always made with its cache.
    /// </summary>
    public VfsResourceLoader() { }

    public VfsResourceLoader(AssetCache cache)
    {
        this.cache = cache;
        cache.Vfs.Unmounted += OnUnmounted;
        cache.Vfs.Mounted += OnMounted;
        cache.Cleared += EvictFiles;
    }

    /// <summary>
    /// The loaded mod set's documents (<c>doc://</c>); setting it drops every <c>doc://</c> resource Godot cached. The game sets
    /// it when a mod set is loaded and clears it when the set is unloaded.
    /// </summary>
    public PresentationDocuments? Documents
    {
        get => documents;
        set
        {
            documents = value;
            EvictDocuments();
        }
    }

    /// <summary>
    /// The Godot path of a logical path.
    /// </summary>
    public static string PathOf(string logicalPath) => Scheme + LogicalPath.Normalize(logicalPath);

    /// <summary>
    /// The logical path of a <c>vfs://</c> path, or null for any other path.
    /// </summary>
    public static string? LogicalOf(string path) => After(path, Scheme);

    /// <summary>
    /// The logical path of a <c>doc://</c> path, or null for any other path.
    /// </summary>
    public static string? DocumentOf(string path) => After(path, DocumentScheme);

    static string? After(string path, string scheme) =>
        path.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? LogicalPath.Normalize(path[scheme.Length..]) : null;

    /// <summary>
    /// Registers a loader at the front of Godot's loaders; <see cref="Unregister"/> takes it away again. Copies left by an
    /// earlier run are deleted.
    /// </summary>
    public static VfsResourceLoader Register(AssetCache cache)
    {
        DeleteFolder(CopyFolder);
        var loader = new VfsResourceLoader(cache);
        ResourceLoader.AddResourceFormatLoader(loader, atFront: true);
        return loader;
    }

    public void Unregister()
    {
        cache.Vfs.Unmounted -= OnUnmounted;
        cache.Vfs.Mounted -= OnMounted;
        cache.Cleared -= EvictFiles;
        EvictFiles();
        Documents = null;
        ResourceLoader.RemoveResourceFormatLoader(this);
    }

    /// <summary>
    /// One layer's <c>.tres</c>, <c>.res</c>, <c>.tscn</c> or <c>.scn</c>, whatever the layers above it hold: for a resource
    /// made from every layer's file of one path (<c>VirtualFileSystem.FindAll</c>; the UI theme). It is read as a
    /// <c>vfs://</c> load reads it, but not cached under a path; the files it names load and cache as usual. Null when Godot
    /// cannot read it (Godot reports why).
    /// </summary>
    public Resource? LoadLayerFile(VfsEntry entry)
    {
        var ext = LogicalPath.Extension(entry.Path);
        if (!GodotResourceExtensions.Contains(ext)) throw new ArgumentException($"{entry}: not a Godot resource file", nameof(entry));
        var loaded = LoadGodotResource(entry, ext, ResourceLoader.CacheMode.Ignore);
        return loaded.VariantType == Variant.Type.Object ? loaded.AsGodotObject() as Resource : null;
    }

    public override string[] _GetRecognizedExtensions() =>
        AssetKinds.All.SelectMany(k => k.Extensions).Concat(GodotResourceExtensions)
            .Select(e => e.TrimStart('.')).Distinct().ToArray();

    public override bool _RecognizePath(string path, StringName type) =>
        path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase) || path.StartsWith(DocumentScheme, StringComparison.OrdinalIgnoreCase);

    public override bool _HandlesType(StringName type) => true;

    public override string _GetResourceType(string path)
    {
        if (DocumentOf(path) is not null) return "Resource";
        var ext = LogicalPath.Extension(path);
        if (ext == ".gdshader") return "Shader";
        if (ext == ".gdshaderinc") return "ShaderInclude";
        if (ext is ".tres" or ".res") return "Resource";
        if (ext is ".tscn" or ".scn" || AssetKinds.Model.Accepts(ext)) return "PackedScene";
        if (AssetKinds.Texture.Accepts(ext)) return "Texture2D";
        if (AssetKinds.Sound.Accepts(ext)) return "AudioStream";
        if (AssetKinds.Font.Accepts(ext)) return "FontFile";
        if (AssetKinds.TextTable.Accepts(ext)) return "Translation";
        return AssetKinds.ForExtension(ext).Any() ? "Resource" : "";
    }

    public override bool _Exists(string path)
    {
        if (DocumentOf(path) is { } doc) return documents?.Get(doc) is not null;
        return LogicalOf(path) is { } logical && Find(logical) is not null;
    }

    /// <summary>
    /// The file a logical path names, found as the <c>AssetCache</c> finds it: through the kinds that take its extension
    /// (top layer first, whatever the extension), else the exact file (a Godot resource file, which is no asset kind).
    /// </summary>
    VfsEntry? Find(string logical) =>
        AssetKinds.ForExtension(LogicalPath.Extension(logical)).Select(k => cache.Vfs.Resolve(logical, k)).FirstOrDefault(e => e is not null)
        ?? cache.Vfs.Find(logical);

    /// <summary>
    /// Loads one path. The resource gets its path from Godot when the load is done: a load that finishes while the cache
    /// already holds a resource for the path (two threads, or a thread that ran another load of the same path while it
    /// waited) gives that resource, so everyone gets one object (core/io/resource_loader.cpp, <c>_run_load_task</c>).
    /// Nothing here takes a path over or holds a lock while Godot works.
    /// </summary>
    public override Variant _Load(string path, string originalPath, bool useSubThreads, int cacheMode)
    {
        var mode = (ResourceLoader.CacheMode)cacheMode;
        if (DocumentOf(path) is { } doc)
        {
            if (documents?.Get(doc) is not { } xml) return (int)Error.FileNotFound;
            documentsLoaded.TryAdd(path, 0);
            return new VfsAsset(xml, doc, "document");
        }
        if (LogicalOf(path) is not { } logical || Find(logical) is not { } entry) return (int)Error.FileNotFound;
        // Godot caches by the exact spelling, the file system ignores case: two spellings would make two resources
        if (string.Equals(logical, entry.Path, StringComparison.OrdinalIgnoreCase) && !string.Equals(logical, entry.Path, StringComparison.Ordinal))
            GD.PushWarning($"{path}: the file is spelled {PathOf(entry.Path)}; Godot caches resources by the exact spelling");
        try
        {
            var result = LoadEntry(path, entry, mode);
            if (result.AsGodotObject() is Resource) loaded[path] = entry.Layer;
            return result;
        }
        catch (Exception e) when (e is AssetLoadException or IOException or InvalidDataException or InvalidCastException)
        {
            GD.PushError($"{path}: {e.Message}");
            return (int)Error.FileCorrupt;
        }
    }

    Variant LoadEntry(string path, VfsEntry entry, ResourceLoader.CacheMode cacheMode)
    {
        var ext = LogicalPath.Extension(entry.Path);
        switch (ext)
        {
            case ".gdshaderinc":
                return new ShaderInclude { Code = ShaderCode(path, entry) };
            case ".gdshader":
                {
                    var code = ShaderCode(path, entry);
                    CheckIncludes(path, code, new List<string>());
                    return new Shader { Code = code };
                }
        }
        if (GodotResourceExtensions.Contains(ext)) return LoadGodotResource(entry, ext, cacheMode);
        var kind = AssetKinds.ForExtension(ext).FirstOrDefault();
        if (kind is null) return (int)Error.FileUnrecognized;
        var asset = cache.Load<object>(entry.Path, kind);
        return asset switch
        {
            ModelAsset model => ModelScene(model, path),
            TextTableAsset table => new VfsTextTable(table, entry.Path),
            Resource resource => resource,
            _ => new VfsAsset(asset, entry.Path, kind.Name),
        };
    }

    /// <summary>
    /// A <c>.tres</c>, <c>.res</c>, <c>.tscn</c> or <c>.scn</c>, read by Godot's own loader from the layer's file on disk, or
    /// from a copy when the layer has none or a text resource names other files by relative paths (which Godot resolves
    /// against the folder of the file it reads).
    /// </summary>
    Variant LoadGodotResource(VfsEntry entry, string ext, ResourceLoader.CacheMode cacheMode)
    {
        string file;
        if (TextResourceExtensions.Contains(ext))
        {
            var text = TextResourcePaths.MakeAbsolute(ReadText(entry), PathOf(LogicalPath.Directory(entry.Path)), out var changed);
            file = changed == 0 && entry.Layer is DirectoryLayer dir ? dir.FullPath(entry) : Copy(entry, System.Text.Encoding.UTF8.GetBytes(text));
        }
        else file = entry.Layer is DirectoryLayer dir ? dir.FullPath(entry) : Copy(entry, cache.Vfs.ReadAllBytes(entry));
        // the file itself stays out of Godot's cache (the resource is cached under its vfs:// path when the load is done);
        // its own references load as usual, from the cache when they are there
        var mode = cacheMode == ResourceLoader.CacheMode.IgnoreDeep ? cacheMode : ResourceLoader.CacheMode.Ignore;
        return ResourceLoader.Load(file, "", mode) is { } res ? res : (int)Error.CantOpen;
    }

    /// <summary>
    /// Writes a layer's file into the layer's copy folder, named by its content, and returns the copy's Godot path.
    /// </summary>
    static string Copy(VfsEntry entry, byte[] bytes)
    {
        var name = $"{System.IO.Path.GetFileNameWithoutExtension(entry.Path)}.{Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant()}{LogicalPath.Extension(entry.Path)}";
        var godotPath = $"{LayerFolder(entry.Layer)}/{name}";
        var full = ProjectSettings.GlobalizePath(godotPath);
        if (!File.Exists(full))
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            var tmp = $"{full}.{System.Environment.CurrentManagedThreadId}.tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, full, overwrite: true);
        }
        return godotPath;
    }

    /// <summary>
    /// A layer's copy folder: its name made safe for a folder, with a hash of the name so two names never share one.
    /// </summary>
    public static string LayerFolder(VfsLayer layer)
    {
        var safe = new string(layer.Name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray());
        var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(layer.Name)))[..8].ToLowerInvariant();
        return $"{CopyFolder}/{safe}-{hash}";
    }

    static void DeleteFolder(string godotPath)
    {
        var full = ProjectSettings.GlobalizePath(godotPath);
        try
        {
            if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
        }
        catch (IOException e) { GD.PushWarning($"{godotPath}: not deleted: {e.Message}"); }
        catch (UnauthorizedAccessException e) { GD.PushWarning($"{godotPath}: not deleted: {e.Message}"); }
    }

    /// <summary>
    /// A model as a scene: its node tree (meshes and bones as named nodes, <c>ModelLoader.Instantiate</c>) with its
    /// textures from the cache, packed.
    /// </summary>
    PackedScene ModelScene(ModelAsset model, string path)
    {
        var root = ModelLoader.Instantiate(model, Texture);
        Own(root, root);
        var scene = new PackedScene();
        var err = scene.Pack(root);
        root.Free();
        if (err != Error.Ok) throw new InvalidDataException($"{path}: the model's nodes could not be packed ({err})");
        return scene;
    }

    static void Own(Node node, Node owner)
    {
        foreach (var child in node.GetChildren())
        {
            child.Owner = owner;
            Own(child, owner);
        }
    }

    Texture2D? Texture(string reference)
    {
        try { return cache.Load<object>(reference, AssetKinds.Texture) as Texture2D; }
        catch (AssetLoadException e)
        {
            GD.PushWarning($"{reference}: {e.Message}");
            return null;
        }
    }

    string ReadText(VfsEntry entry) => System.Text.Encoding.UTF8.GetString(cache.Vfs.ReadAllBytes(entry));

    /// <summary>
    /// A shader's or include's code with its relative includes written against its own <c>vfs://</c> folder: Godot resolves
    /// a relative include against the path the object has while its code is set, and a freshly made object has none.
    /// </summary>
    string ShaderCode(string path, VfsEntry entry) => ShaderIncludeLines.MakeAbsolute(ReadText(entry), path.GetBaseDir(), out _);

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
    /// The layer left the file system: what came from it leaves Godot's cache and its copies are deleted.
    /// </summary>
    void OnUnmounted(VfsLayer layer)
    {
        foreach (var (path, from) in loaded)
            if (from == layer) Evict(path);
        // the layer's own paths too: a resource loaded before this loader tracked it, or through another spelling's entry
        foreach (var e in layer.Entries) Evict(PathOf(e.Path));
        DeleteFolder(LayerFolder(layer));
    }

    /// <summary>
    /// A layer joined on top: Godot's entries for the stems it has a file for would hide its files.
    /// </summary>
    void OnMounted(VfsLayer layer)
    {
        if (loaded.IsEmpty) return;
        var stems = new HashSet<string>(layer.Entries.Select(e => LogicalPath.Key(LogicalPath.WithoutExtension(e.Path))), StringComparer.Ordinal);
        foreach (var path in loaded.Keys)
            if (LogicalOf(path) is { } l && stems.Contains(LogicalPath.Key(LogicalPath.WithoutExtension(l)))) Evict(path);
    }

    /// <summary>
    /// Drops every <c>vfs://</c> entry Godot cached (the <c>AssetCache</c> was cleared: loaders or layers changed).
    /// </summary>
    void EvictFiles()
    {
        foreach (var path in loaded.Keys) Evict(path);
    }

    void EvictDocuments()
    {
        foreach (var path in documentsLoaded.Keys)
        {
            documentsLoaded.TryRemove(path, out _);
            if (ResourceLoader.HasCached(path) && ResourceLoader.GetCachedRef(path) is { } r) r.ResourcePath = "";
        }
    }

    void Evict(string path)
    {
        loaded.TryRemove(path, out _);
        if (ResourceLoader.HasCached(path) && ResourceLoader.GetCachedRef(path) is { } r) r.ResourcePath = "";
    }
}
