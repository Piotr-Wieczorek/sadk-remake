using System.Buffers.Binary;

namespace Sadk.Formats.Settings;

/// <summary>
/// Writes a map's environment sidecar <c>&lt;name&gt;.bin</c> (map-format.md §4.17), the inverse of
/// <see cref="EnvData.ParseBin"/>: what <c>ai::render::MapEnvData::LoadBin</c> S 006aea80 reads, field by field. The original
/// has no writer of its own (its editor's Save writes only the <c>.s2m</c>, map-editor-devtools.md §3.9); the layout follows the
/// reader's calls:
/// <list type="bullet">
/// <item><description>S 006aea80: the skydome index, the light's heading and its elevation (u32 each), the map's environment
/// (<c>EnvData::Load</c>), the sphere count (u32), then each sphere (<c>EnvSphere::Load</c>);</description></item>
/// <item><description><c>S2CG::EnvData::Load</c> S 006ae220: the background, ambient and light colours interleaved per
/// component (bg.r, ambient.r, light.r, bg.g, …), the shadow intensity, the fog's start and end (12 f32);</description></item>
/// <item><description><c>S2CG::EnvSphere::Load</c> S 006ae290: its environment as above, then its centre (x, z), inner and
/// outer radius (4 f32).</description></item>
/// </list>
/// Every shipped <c>.bin</c> read and written again gives its bytes back (<c>FormatTests.EveryShippedBinWritesBackToItsBytes</c>).
/// </summary>
public static class EnvDataBin
{
    /// <summary>
    /// The size of the head (the three integers, the map's 12 floats and the sphere count) and of one sphere, in bytes.
    /// </summary>
    public const int HeadSize = 64, SphereSize = 64;

    /// <summary>
    /// The <c>.bin</c> bytes of an environment: <see cref="HeadSize"/> + <see cref="SphereSize"/> per sphere. What only the remake
    /// knows (partial zones, the smooth blend) is written as the original holds it (<see cref="EnvData.AsOriginal"/>).
    /// </summary>
    public static byte[] Write(EnvData env)
    {
        if (env.HasRemakeParts) env = env.AsOriginal();
        var b = new byte[HeadSize + SphereSize * env.Spheres.Count];
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(0), env.Skydome);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), env.Heading);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), env.Elevation);
        Values(b, 0x0c, env);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(0x3c), env.Spheres.Count);
        for (int k = 0; k < env.Spheres.Count; k++)
        {
            var (cx, cz, inner, outer, sphere) = env.Spheres[k];
            int o = HeadSize + SphereSize * k;
            Values(b, o, sphere);
            Float(b, o + 0x30, cx);
            Float(b, o + 0x34, cz);
            Float(b, o + 0x38, inner);
            Float(b, o + 0x3c, outer);
        }
        return b;
    }

    // EnvData::Load S 006ae220: the colours interleaved per component, the shadow intensity, the fog pair
    static void Values(byte[] b, int o, EnvData e)
    {
        for (int i = 0; i < 3; i++)
        {
            Float(b, o + 12 * i, Component(e.Background, i));
            Float(b, o + 12 * i + 4, Component(e.Ambient, i));
            Float(b, o + 12 * i + 8, Component(e.LightColor, i));
        }
        Float(b, o + 0x24, e.ShadowIntensity);
        Float(b, o + 0x28, Component(e.Fog, 0));
        Float(b, o + 0x2c, Component(e.Fog, 1));
    }

    static float Component(float[] values, int i) => i < values.Length ? values[i] : 0f;

    static void Float(byte[] b, int o, float f) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(o), f);
}
