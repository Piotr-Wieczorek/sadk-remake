using System.Xml.Linq;
using Godot;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The selection marker of a map cell (<c>CMapRenderer::UpdateSelectionMarkers</c> S 00689500, case 0: a cell with a radius,
/// style 1; rendering.md §3.14): a decal projected onto the terrain under it (<c>SelectionMarker::UpdateDecal</c> S 006b0d00,
/// <c>CLandscape::ProjectDecal</c> S 0068aad0). The decal is a square <see cref="Width"/> world units wide
/// (<c>DecalProjector::SetSize</c> S 004efd10 takes the radius as the full width and height: its clip planes stand at half of
/// it, S 004f0390) whose texture spans it once (UV 0..1, colour white, <c>SelectionMarker::CreateDecal</c> S 006b0b50), with
/// the u axis along world x and v along <c>normal × u</c> (<c>DecalProjector::SetOrientation</c> S 004efb60 with the normal
/// (0, 1, 0)). The texture is the decal renderer's texture of the style: <c>decals.xml</c>'s <c>&lt;Texture&gt;</c> number 1
/// (<c>buildingselect.dds</c>, the green ring) [inferred: <c>DecalRenderer::CreateDecal(style)</c> S 004df1d0 indexes the file's
/// list; not read].
/// <para>
/// The remake lays a grid over the square on the drawn terrain (the original clips the terrain's own triangles to it). The
/// original turns the decal by <c>time · 0.0251327</c> (2π / 250) about the normal (S 006b0d00); the time's unit
/// (<c>CMapRenderer::markerUpdateArg</c> + 4) is not established, so the ring is not turned.
/// </para>
/// </summary>
public static class GroundRing
{
    /// <summary>
    /// The settings file that lists the decal textures.
    /// </summary>
    public const string DecalsFile = "game/settings/decals.xml";

    /// <summary>
    /// The style of an own selection (S 00689500: 1; an enemy building gets 2).
    /// </summary>
    public const int OwnStyle = 1;

    /// <summary>
    /// The size a cell marker is given (<c>BeginBuildPlacement</c> S 006176d0 and <c>SelectCell</c> S 00617770: 4).
    /// </summary>
    public const float Width = 4f;

    // the grid's quads per side and the lift over the drawn terrain [the remake's own; ProjectDecal's 0.3 argument is
    // read as the decal's offset, inferred]
    const int Grid = 8;
    const float Lift = 0.3f;

    /// <summary>
    /// The texture of a style: the <paramref name="style"/>-th <c>&lt;Texture name&gt;</c> of <c>decals.xml</c>, or null.
    /// </summary>
    public static string? Texture(XDocument? decals, int style) =>
        (string?)decals?.Root?.Elements("Texture").ElementAtOrDefault(style)?.Attribute("name");

    /// <summary>
    /// The decal's texture coordinates of a point <paramref name="dx"/>, <paramref name="dz"/> from its centre (S 004efb60:
    /// u along x, v along <c>(0, 1, 0) × (1, 0, 0) = (0, 0, −1)</c>).
    /// </summary>
    public static Vector2 Uv(float dx, float dz, float width) => new(dx / width + 0.5f, -dz / width + 0.5f);

    /// <summary>
    /// The decal's mesh over the drawn terrain around <paramref name="centre"/>.
    /// </summary>
    public static ArrayMesh Mesh(MapGeometry g, Vector3 centre, float width = Width)
    {
        var st = new SurfaceTool();
        st.Begin(Godot.Mesh.PrimitiveType.Triangles);
        float step = width / Grid, half = width / 2;
        for (int j = 0; j < Grid; j++)
            for (int i = 0; i < Grid; i++)
            {
                float x0 = -half + i * step, x1 = x0 + step, z0 = -half + j * step, z1 = z0 + step;
                void V(float dx, float dz)
                {
                    st.SetUV(Uv(dx, dz, width));
                    float x = centre.X + dx, z = centre.Z + dz;
                    st.AddVertex(new Vector3(x, g.HeightAt(x, z) + Lift, z));
                }
                V(x0, z0); V(x1, z0); V(x0, z1);
                V(x1, z0); V(x1, z1); V(x0, z1);
            }
        return st.Commit();
    }

    /// <summary>
    /// The decal's material: the texture, unshaded, blended, over the terrain and the streets.
    /// </summary>
    public static StandardMaterial3D Material(Texture2D? texture) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        AlbedoTexture = texture, AlbedoColor = Colors.White, RenderPriority = 1, TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
    };
}
