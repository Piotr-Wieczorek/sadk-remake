using Godot;
using Sadk.Engine;
using Sadk.Formats.Gltf;
using Sadk.Formats.Lobby;
using Sadk.Presentation.Rendering;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// What the lobby world asks of the material for one surface of one mesh of an object class. The surface is the KEX file's
/// material (its name, which <c>config/materials.xml</c> defines the passes of, and its texture slots); the world view caches
/// the answer per class and surface, so every object of the class shares it.
/// </summary>
/// <param name="Class">The object class the mesh is drawn for (<c>lobbyobj.xml</c>: its <c>gfxclass</c>, <c>lod_class</c>, <c>rank</c>, fade)</param>
/// <param name="Surface">The model's material of the surface: <see cref="SadkMaterial.Name"/> and its texture list</param>
/// <param name="Definition">The material's entry in <c>config/materials.xml</c>: the one whose name equals the surface's, without regard to case, else <c>default_opacity</c> (<c>MaterialManager</c>'s fallback; lobby-rendering.md §3.1); null only when the file has neither</param>
/// <param name="Context">The file system and texture cache: <see cref="RenderContext.Texture"/> loads a slot's <see cref="SadkTexture.Path"/></param>
/// <param name="Instanced">The class draws its objects as one <c>MultiMesh</c> (<c>instancing="true"</c>): the material may read per-instance data</param>
/// <param name="Category">The render-mask category of the class's objects</param>
/// <param name="RenderPriority">The draw order of the class's rank (<see cref="LobbyRanks"/>): 0 without one; the world view sets it on the material that comes back</param>
public sealed record LobbyMaterialRequest(
    LobbyObjectClass Class, SadkMaterial Surface, LobbyMaterial? Definition, RenderContext Context, bool Instanced,
    LobbyRenderCategory Category, int RenderPriority)
{
    /// <summary>
    /// The texture of sampler stage <paramref name="stage"/> (0..3), or null when the surface has none or it does not load. The
    /// stage is the position in the KEX material's texture list; the original ignores the usage strings
    /// (<see cref="SadkTexture.Usage"/>). [known] lobby-rendering.md §3.1
    /// </summary>
    public Texture2D? Texture(int stage) =>
        stage >= 0 && stage < Surface.Textures.Count ? Context.Texture(Surface.Textures[stage].Path) : null;
}

/// <summary>
/// The zone the world view shows, handed to the materials when it changes: the settings the zone's light, fog and light map
/// come from.
/// </summary>
/// <param name="Zone">The zone index (0 outdoors; <c>CLobby.currentZone</c> +0x54)</param>
/// <param name="Settings">The zone's entry of the settings table, or null without one</param>
/// <param name="Context">The file system and texture cache (the light map by <see cref="LobbyZoneSettings.LightMap"/>)</param>
public sealed record LobbyZoneContext(int Zone, LobbyZoneSettings? Settings, RenderContext Context)
{
    /// <summary>
    /// The zone's <c>light_map_object</c> (its mesh bounds and placement), or null when the zone names none or it is not
    /// found: the planar light map's projection and the shadow map's coverage.
    /// </summary>
    public LobbyLightMapBox? LightMapBox { get; init; }

    /// <summary>
    /// The view's light and fog nodes (the zone's sun, which a material that receives shadows sets up), or null.
    /// </summary>
    public LobbyZoneEnvironment? Environment { get; init; }
}

/// <summary>
/// The lobby world's materials: one <see cref="Material"/> per surface of an object class's mesh. The default is the
/// original's shaders (<see cref="OriginalLobbyMaterials"/>: <c>lobby_shader.fx</c> and the others the materials file names);
/// <see cref="DefaultLobbyMaterials"/> is Godot's <c>StandardMaterial3D</c> on the diffuse texture. A mod replaces them by
/// registering its own with <see cref="LobbyMaterialProviders.Register"/>.
/// <para>
/// A surface whose KEX material lists no texture is never drawn (a mesh entry without textures has no technique,
/// S 00509db0): the view does not ask for its material. The world view builds a surface's material once per object class,
/// when it first meets the class, and sets it on the mesh itself, so all the class's objects (and the <c>MultiMesh</c> of an
/// instanced class) share it; a second class with the same model draws a copy of the mesh with its own materials. It sets
/// <see cref="Material.RenderPriority"/> from the class's rank afterwards (ranked surfaces: below the unranked 0, in rank order). Fog and the zone's light come from the zone's
/// <c>WorldEnvironment</c> and <c>DirectionalLight3D</c>; a material that does the original's own lighting reads the zone
/// in <see cref="ZoneShown"/>.
/// </para>
/// </summary>
[ModApi]
public interface ILobbyMaterials
{
    /// <summary>
    /// The material of one surface.
    /// </summary>
    Material For(LobbyMaterialRequest request);

    /// <summary>
    /// Whether the surface can cast a shadow under some options: the view turns casting on for an object node when one of
    /// its surfaces can (the material decides in which passes it draws).
    /// </summary>
    bool CastsShadow(LobbyMaterialRequest request) => false;

    /// <summary>
    /// The materials fade each object themselves (the original's per-object opacity, S 00518b70): the view then gives a
    /// fading class's nodes a visibility range that only culls beyond the fade's end, without Godot's node fade.
    /// </summary>
    bool FadesObjects => false;

    /// <summary>
    /// The materials read the vertices' tangents: the view gives every mesh the original's (<see cref="LobbyTangents"/>,
    /// S 0076c320) unless its model has its own.
    /// </summary>
    bool NeedsTangents => false;

    /// <summary>
    /// The view now shows <paramref name="zone"/> (called once when the view is built for its first zone and at every change):
    /// the hook where a material takes the zone's light map, shadow intensity and fog into its shader globals.
    /// </summary>
    void ZoneShown(LobbyZoneContext zone) { }

    /// <summary>
    /// The view whose light and fog nodes are <paramref name="environment"/> is being freed (on the main thread): the hook
    /// where a material lets go of what it made for that view (its materials, nodes and global textures), so that nothing
    /// is left for the garbage collector to free after the rendering server has shut down.
    /// </summary>
    void ViewFreed(LobbyZoneEnvironment environment) { }

    /// <summary>
    /// Once per frame before the view is drawn, with the camera that looks at it: the hook for per-frame globals (the
    /// water's clock, the sky's eye, the reflection view).
    /// </summary>
    void Frame(Camera3D camera, double delta) { }
}

/// <summary>
/// The materials the lobby world uses: the latest registered <see cref="ILobbyMaterials"/>, else the original's shaders. A mod (or the
/// shader port) registers its own when it loads and hands the registration to its context, which disposes it with the mod:
/// <code><![CDATA[
/// ctx.Own(LobbyMaterialProviders.Register(new MyLobbyMaterials()));
/// ]]></code>
/// A view keeps the materials it built; it builds them again when it is shown again.
/// </summary>
[ModApi]
public static class LobbyMaterialProviders
{
    sealed class Registration(ILobbyMaterials provider) : IDisposable
    {
        public readonly ILobbyMaterials Provider = provider;

        public void Dispose()
        {
            lock (registered) registered.Remove(this);
        }
    }

    static readonly List<Registration> registered = new();

    /// <summary>
    /// Makes <paramref name="provider"/> the lobby world's materials over every earlier registration. Disposing the result
    /// takes it away again, so the one it covered is the provider.
    /// </summary>
    public static IDisposable Register(ILobbyMaterials provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var r = new Registration(provider);
        lock (registered) registered.Add(r);
        return r;
    }

    /// <summary>
    /// The provider in place: the latest registration, else the original's shaders (<see cref="OriginalLobbyMaterials.Shared"/>).
    /// </summary>
    public static ILobbyMaterials Current
    {
        get
        {
            lock (registered) return registered.Count > 0 ? registered[^1].Provider : OriginalLobbyMaterials.Shared;
        }
    }
}

/// <summary>
/// The plain lobby materials: Godot's standard material on the surface's diffuse texture, the remake's own simple look (the
/// default is <see cref="OriginalLobbyMaterials"/>). By data, not by name: texture stage 0 is the colour; a pass that sorts by alpha (<c>alpha_sorting</c>: soft alpha, plants,
/// the water and the cloud planes) blends, a surface of a material with a transparent shader and an opacity map cuts at one half, the rest is opaque; water, which the default draws as a plain translucent blue (its texture slots hold normal maps); a sky mesh (a
/// <c>skydome</c> class) is unshaded and fogless; a ranked class (cloud planes, water) writes depth while blended; the cut and blended surfaces are drawn from both sides.
/// </summary>
public sealed class DefaultLobbyMaterials : ILobbyMaterials
{
    public static readonly DefaultLobbyMaterials Instance = new();

    public Material For(LobbyMaterialRequest request)
    {
        // a water pass's texture slots hold normal maps, which the default does not read: a plain translucent blue
        bool water = request.Definition?.Lods.Any(l => l.Passes.Any(p => p.Technique.Equals("Water", StringComparison.OrdinalIgnoreCase))) == true;
        var diffuse = water ? null : request.Texture(0);
        bool sorted = request.Definition?.Lods.Any(l => l.Passes.Any(p => p.AlphaSorting == true)) == true;
        // an alpha pass (a transparent shader) with an opacity map: the original's alpha test or fade, here a cut at one half
        bool cutout = request.Definition?.Lods.Any(l => l.Passes.Any(p => p.TransparentShader is not null)) == true
                      && request.Surface.Textures.Any(t => t.Usage == SadkTextureUsage.Opacity);
        var m = new StandardMaterial3D
        {
            ResourceName = request.Surface.Name,
            AlbedoTexture = diffuse,
            MetallicSpecular = 0,
            Roughness = 1,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        if (water)
        {
            m.AlbedoColor = new Color(0.25f, 0.45f, 0.6f, 0.7f);
            m.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        }
        else if (cutout)
        {
            m.Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor;
            m.AlphaScissorThreshold = 0.5f;
            m.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        }
        else if (sorted)
        {
            m.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            m.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        }
        if (request.Class.Rank >= 0) m.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Always;
        if (request.Class.GfxClass == "skydome")
        {
            m.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            m.DisableFog = true;
            m.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
            m.NoDepthTest = false;
        }
        return m;
    }
}
