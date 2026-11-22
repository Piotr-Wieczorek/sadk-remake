using System.Numerics;
using Sadk.Formats.Lobby;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The graphics options the faithful lobby materials read, resolved from the game's render settings (the lobby shares the
/// game's settings; the original's lobby had its own five options, <c>CLobby::SetLobbyGraphicsOptions</c> S 004f5290,
/// <c>LobbyRenderSettings::Apply</c> S 005006e0; lobby-rendering.md §3.1, §3.7). Shadows off, per-pixel light off and the
/// mirror off are the cheap settings. Texture quality is not applied, as in the match ([TODO] S 004e79f0).
/// </summary>
/// <param name="Shadows">The shader manager's shadow flag (the original's lobby shadow quality ≠ 0): the materials' <c>shadow</c> variants and the shadow map</param>
/// <param name="PerPixelLighting">The shader manager's per-pixel lighting flag (the original's lobby shader detail = 1): the <c>pplighting</c> variants</param>
/// <param name="Mirror">The water reflects the village (the original's lobby mirror option); off, it shows the static <c>skyWaterReflection.dds</c></param>
/// <param name="ReflectionShadows">The shadow map in the mirror view too, as the original binds it there; off spares a second shadow render</param>
/// <param name="Fog">The zone's distance fog (the original's lobby always draws it)</param>
[Sadk.Engine.ModApi]
public sealed record LobbyRenderOptions(bool Shadows = true, bool PerPixelLighting = true, bool Mirror = true, bool ReflectionShadows = true,
    bool Fog = true)
{
    /// <summary>
    /// The options of the game's render settings through <see cref="LobbyGraphics"/> (shadows, the high shader detail, the
    /// mirror unless the reflections are off: the lobby's water has only the planar mirror, so <c>ScreenSpace</c> gets it
    /// too), <c>ReflectionShadows</c> and the fog unless the game's is off.
    /// </summary>
    public static LobbyRenderOptions From(Sadk.Presentation.Rendering.RenderSettings s) =>
        new(LobbyGraphics.Shadows(s), LobbyGraphics.HighShaderDetail(s), LobbyGraphics.Mirror(s), s.ReflectionShadows, LobbyGraphics.Fog(s));
}

/// <summary>
/// The zone's light-map object as the light-map projection and the shadow map's coverage need it (<c>light_map_object</c>;
/// lobby-rendering.md §3.2): its mesh's local bounds and its placement, all in the engine's axes.
/// </summary>
/// <param name="Min">The mesh's local bounding box minimum (<c>CMesh::ComputeAABB</c> S 0076b6f0)</param>
/// <param name="Size">The box's size</param>
/// <param name="Position">The object's position</param>
/// <param name="Rotation">The object's rotation</param>
[Sadk.Engine.ModApi]
public sealed record LobbyLightMapBox(Vector3 Min, Vector3 Size, LobbyVector3 Position, LobbyQuaternion Rotation)
{
    /// <summary>
    /// The box of a mesh given in Godot's axes (the converted models' axes, <see cref="LobbyAxes"/>): the engine's z is the
    /// negated Godot z, so its range swaps ends.
    /// </summary>
    public static LobbyLightMapBox FromGodotBounds(Vector3 godotMin, Vector3 godotMax, LobbyVector3 position, LobbyQuaternion rotation)
    {
        var min = new Vector3(godotMin.X, godotMin.Y, -godotMax.Z);
        var max = new Vector3(godotMax.X, godotMax.Y, -godotMin.Z);
        return new LobbyLightMapBox(min, max - min, position, rotation);
    }

    /// <summary>
    /// The planar light map's texture coordinate as two planes over Godot's world (<c>u = (x, y, z, 1) · U</c>,
    /// <c>v = (x, y, z, 1) · V</c>): <c>M_lm = T(−t) · R(conj q) · S</c>, the point taken into the object's local frame,
    /// local x mapped to <c>(x − min.x) / size.x</c> and local z to <c>(z − min.z) / size.z</c>; height is ignored. A side of
    /// size 0 gives a plane of zeros. [known] S 004f9960 for the construction; [inferred] the assignment of its temporaries
    /// </summary>
    public (Vector4 U, Vector4 V) Planes()
    {
        var q = Rotation;
        var t = new Vector3(Position.X, Position.Y, Position.Z);
        return (Plane(LobbyAxes.RotateEngine(q, Vector3.UnitX), Min.X, Size.X, t), Plane(LobbyAxes.RotateEngine(q, Vector3.UnitZ), Min.Z, Size.Z, t));
    }

    static Vector4 Plane(Vector3 axis, float min, float size, Vector3 t)
    {
        if (size == 0) return Vector4.Zero;
        // engine: (dot(axis, p - t) - min) / size; Godot's p is the engine's with z negated
        var a = axis / size;
        return new Vector4(a.X, a.Y, -a.Z, -(Vector3.Dot(axis, t) + min) / size);
    }

    /// <summary>
    /// The box's eight corners in Godot's world: the zone's bounds the shadow map covers
    /// (<c>ShadowManager::UpdateMatrices(6, bounds)</c> S 0076a3d0).
    /// </summary>
    public IEnumerable<Vector3> WorldCorners()
    {
        var t = new Vector3(Position.X, Position.Y, Position.Z);
        for (int i = 0; i < 8; i++)
        {
            var local = Min + new Vector3((i & 1) != 0 ? Size.X : 0, (i & 2) != 0 ? Size.Y : 0, (i & 4) != 0 ? Size.Z : 0);
            yield return LobbyAxes.ToWorld(LobbyAxes.RotateEngine(Rotation, local) + t);
        }
    }
}

/// <summary>
/// The tangents the original gives a mesh whose model file has none, when the vertex declaration asks for them
/// (<c>CMesh::ComputeTangents</c> S 0076c320; the lobby's object declaration S 007e6e80 has a tangent element, so every
/// lobby mesh gets them; animation-models.md §3.2): per triangle the direction of increasing u,
/// <c>sdir = (dv2 · e1 − dv1 · e2) / (du1 · dv2 − du2 · dv1)</c> (no division where the determinant is 0), summed at its
/// three corners, then made orthogonal to the normal and normalised: <c>T = normalize(sdir − N (N · sdir))</c>. [known]
/// </summary>
public static class LobbyTangents
{
    /// <summary>
    /// The tangents of a mesh: one per vertex, from its positions, normals, first texture coordinates and triangle list.
    /// A vertex whose summed tangent is parallel to its normal (or has no triangle) gets a zero tangent, where the original
    /// divides by zero. Mirroring the positions and normals (the change to Godot's axes) mirrors the tangents with them.
    /// </summary>
    public static Vector3[] Compute(IReadOnlyList<Vector3> positions, IReadOnlyList<Vector3> normals, IReadOnlyList<Vector2> uv, IEnumerable<uint> triangles)
    {
        int n = positions.Count;
        var sdir = new Vector3[n];
        using var e = triangles.GetEnumerator();
        while (true)
        {
            if (!e.MoveNext()) break;
            uint i0 = e.Current;
            if (!e.MoveNext()) break;
            uint i1 = e.Current;
            if (!e.MoveNext()) break;
            uint i2 = e.Current;
            if (i0 >= n || i1 >= n || i2 >= n) continue;
            var p0 = positions[(int)i0];
            var e1 = positions[(int)i1] - p0;
            var e2 = positions[(int)i2] - p0;
            var w0 = uv[(int)i0];
            float du1 = uv[(int)i1].X - w0.X, du2 = uv[(int)i2].X - w0.X;
            float dv1 = uv[(int)i1].Y - w0.Y, dv2 = uv[(int)i2].Y - w0.Y;
            float r = du1 * dv2 - du2 * dv1;
            if (r != 0) r = 1 / r;
            var s = (dv2 * e1 - dv1 * e2) * r;
            sdir[i0] += s;
            sdir[i1] += s;
            sdir[i2] += s;
        }
        var result = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            var nn = normals[i];
            var t = sdir[i] - nn * Vector3.Dot(nn, sdir[i]);
            float len = t.Length();
            result[i] = len > 0 ? t / len : Vector3.Zero;
        }
        return result;
    }
}

/// <summary>
/// The constants a zone hands the faithful lobby shaders (<c>CLobby::RenderFrame</c> S 004f9960 sets them every frame from
/// the zone's settings; lobby-rendering.md §3.2), apart from Godot so they can be tested. Colours are the settings' values
/// as they are (gamma space); directions and planes are in Godot's axes.
/// </summary>
/// <param name="LightDirection"><c>MAIN_LIGHT</c>: <c>light_dir</c> normalised, the direction the light travels</param>
/// <param name="LightColor"><c>LIGHT_COLOR</c>: <c>diffuse</c></param>
/// <param name="Ambient"><c>AMBIENT</c>: <c>ambient</c></param>
/// <param name="ShadowIntensity"><c>SHADOW_INTENSITY</c>: <c>1 − clamp(shadow_light_intensity, 0, 1)</c> (S 004f5120)</param>
/// <param name="FogColor">The fog and background colour: <c>fog_color</c></param>
/// <param name="FogRange">The table fog's start and end: <c>fog_start</c>, <c>fog_end</c></param>
/// <param name="LightMapU">The planar light map's u plane (<see cref="LobbyLightMapBox.Planes"/>)</param>
/// <param name="LightMapV">Its v plane</param>
[Sadk.Engine.ModApi]
public sealed record LobbyZoneLight(
    Vector3 LightDirection, Vector3 LightColor, Vector3 Ambient, float ShadowIntensity, Vector3 FogColor, Vector2 FogRange,
    Vector4 LightMapU, Vector4 LightMapV)
{
    /// <summary>
    /// The constants of a zone; a zone without settings is neutral (light straight down without colour, white ambient, no
    /// shadow, no fog: the remake's own, no game data), a zone without a light-map box maps every point to (0, 0).
    /// </summary>
    public static LobbyZoneLight From(LobbyZoneSettings? s, LobbyLightMapBox? box)
    {
        var (u, v) = box?.Planes() ?? (Vector4.Zero, Vector4.Zero);
        if (s is null) return new LobbyZoneLight(-Vector3.UnitY, Vector3.Zero, Vector3.One, 1, Vector3.Zero, Vector2.Zero, u, v);
        return new LobbyZoneLight(
            LobbyAxes.ToWorld(s.LightDirection), Rgb(s.Diffuse), Rgb(s.Ambient), 1 - Math.Clamp(s.ShadowLightIntensity, 0, 1),
            Rgb(s.FogColor), new Vector2(s.FogStart, s.FogEnd), u, v);
    }

    static Vector3 Rgb(LobbyColor c) => new(c.R, c.G, c.B);
}
