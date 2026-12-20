using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Presentation.Assets;

/// <summary>
/// What a <c>vfs://</c> load of a kind of asset gives Godot (docs/remake/assets.md §5.3b): the resource type Godot is told
/// (<c>ResourceLoader</c> asks before it loads) and the function that makes the resource from the asset the cache holds. A mod
/// registers one for a kind of its own, or over an engine's kind (<see cref="VfsResourceFactories.Registry"/>), so its assets
/// come out of <c>ResourceLoader.Load</c> as proper Godot resources and not as a <see cref="VfsAsset"/>.
/// <code><![CDATA[
/// ctx.Register(VfsResourceFactories.Registry, "mymod.track",
///     new VfsResourceFactory("AudioStream", r => ((Track)r.Asset).Stream));
/// ]]></code>
/// </summary>
/// <param name="ResourceType">the Godot class Godot is told (<c>Texture2D</c>, <c>AudioStream</c>, <c>Resource</c>)</param>
/// <param name="Make">the resource of an asset; null to give Godot a <see cref="VfsAsset"/> around it</param>
[ModApi(Since = "0.4")]
public sealed record VfsResourceFactory(string ResourceType, Func<VfsResourceRequest, Resource?> Make);

/// <summary>
/// One asset a <see cref="VfsResourceFactory"/> makes a resource of: the asset the cache loaded, its file, its kind, the
/// <c>vfs://</c> path Godot asked for, and the cache (for the files it names, a model's textures).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record VfsResourceRequest(object Asset, VfsEntry Entry, AssetKind Kind, string Path, AssetCache Cache);

/// <summary>
/// The factories of <c>vfs://</c> resources by asset kind (docs/remake/mods.md §14.5): the engine's own (a model as a
/// <c>PackedScene</c> of its node tree, a text table as a <c>Translation</c>, a texture, a sound and a font as the resource the
/// cache holds), then those registered, which cover the engine's of the same kind name while they stand. A kind without
/// one gives the asset itself when it is a Godot resource, else a <see cref="VfsAsset"/> around it.
/// </summary>
[ModApi(Since = "0.4")]
public static class VfsResourceFactories
{
    /// <summary>
    /// The factories mods add, by kind name; they go with the mod.
    /// </summary>
    public static readonly RegistryKey<VfsResourceFactory> Registry = new("engine.vfsResourceFactories", RegistryTie.Registration);

    static Resource? Itself(VfsResourceRequest r) => r.Asset as Resource;

    static readonly Dictionary<string, VfsResourceFactory> own = new(StringComparer.Ordinal)
    {
        [AssetKinds.Model.Name] = new("PackedScene", r => r.Asset is ModelAsset model ? VfsResourceLoader.ModelScene(model, r.Path, r.Cache) : Itself(r)),
        [AssetKinds.TextTable.Name] = new("Translation", r => r.Asset is TextTableAsset table ? new VfsTextTable(table, r.Entry.Path) : Itself(r)),
        [AssetKinds.Texture.Name] = new("Texture2D", Itself),
        [AssetKinds.Sound.Name] = new("AudioStream", Itself),
        [AssetKinds.Font.Name] = new("FontFile", Itself),
    };

    /// <summary>
    /// The factory of a kind: the registered one, else the engine's own, else null.
    /// </summary>
    public static VfsResourceFactory? For(AssetKind kind) =>
        Registry.Current.TryGet(kind.Name, out var registered) ? registered : own.GetValueOrDefault(kind.Name);

    /// <summary>
    /// The resource of an asset: its kind's factory's, else the asset when it is a Godot resource, else a <see cref="VfsAsset"/>.
    /// </summary>
    public static Resource Make(VfsResourceRequest request) =>
        For(request.Kind)?.Make(request) ?? Itself(request) ?? new VfsAsset(request.Asset, request.Entry.Path, request.Kind.Name);

    /// <summary>
    /// The Godot class a kind's resources are of: its factory's, else <c>Resource</c>.
    /// </summary>
    public static string ResourceType(AssetKind kind) => For(kind)?.ResourceType ?? "Resource";
}
