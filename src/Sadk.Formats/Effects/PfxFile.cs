using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Sadk.Formats.Effects;

/// <summary>
/// The vertex builder of an effect (sadk-resurrected docs/sim/particles.md §2.4, §3.10).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public enum PfxRenderer { Default, Decal, TexAnim, GroundDecal, GroundDecalAnimated }

/// <summary>
/// One curve of the curve set (§2.5): its type id and its properties in file order. The noise curves' first
/// property (`offset`) is an integer and is kept in <see cref="Offset"/>; <see cref="Values"/> holds the floats.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record PfxCurve(int Type, float[] Values, int Offset = 0);

/// <summary>
/// One particle effect, <c>[data]\scripts\effects\&lt;name&gt;.pfx</c>: one emitter definition (particles.md §3.1;
/// ParticleEmitter::Load S 004f1150, ParticleEmitterParams::Load S 004f3250, ParticleCurveSet::Load S 004f2430).
/// The files are not encrypted. The reader accepts exactly the grammar of §3.1 and rejects what the original would
/// crash on (an unknown params, renderer or particle type).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class PfxFile
{
    public string Version = "";
    public int MaxLoops;
    public Vector3 Pos, PosVar, Vel, VelVar;
    public float Size, SizeVar, Ttl, TtlVar, Spawn, SpawnVar;
    public Vector4 Color, ColorVar;
    public PfxRenderer Renderer;
    public Vector2 TexMin, TexMax;
    public int NumFrames = 1;
    public int ParticleCount;
    /// <summary>
    /// Velocity, size, colour, opacity (§2.5).
    /// </summary>
    public PfxCurve[] Curves = new PfxCurve[4];
    public int PassIndex;

    public static PfxFile Load(string path) => Parse(File.ReadAllBytes(path));

    /// <summary>
    /// <c>applyLoadFixups</c>: the ttl correction the original applies after reading (S 004f3250); off for a lossless copy.
    /// </summary>
    public static PfxFile Parse(byte[] data, bool applyLoadFixups = true)
    {
        int at = 0;
        int I32() { int v = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at, 4)); at += 4; return v; }
        float F32() { float v = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at, 4)); at += 4; return v; }
        Vector3 V3() => new(F32(), F32(), F32());
        Vector4 V4() => new(F32(), F32(), F32(), F32());
        // NBase::File::ReadString S 006e6960: u32 length, then the bytes; the value ends at the first zero
        string Str()
        {
            int n = I32();
            if (n < 0 || n >= 260) throw new InvalidDataException($"string of {n} bytes");
            var b = data.AsSpan(at, n); at += n;
            int z = b.IndexOf((byte)0);
            return Encoding.Latin1.GetString(z < 0 ? b : b[..z]);
        }

        var f = new PfxFile { Version = Str() };
        if (Str() != "Default") throw new InvalidDataException("unknown params type");
        f.MaxLoops = I32();
        f.Pos = V3(); f.PosVar = V3(); f.Vel = V3(); f.VelVar = V3();
        f.Size = F32(); f.SizeVar = F32(); f.Ttl = F32(); f.TtlVar = F32(); f.Spawn = F32(); f.SpawnVar = F32();
        f.Color = V4(); f.ColorVar = V4();
        if (applyLoadFixups) f.ApplyLoadFixups();
        var renderer = Str();
        f.Renderer = renderer switch                                            // case sensitive (S 004f0f10)
        {
            "Default" => PfxRenderer.Default,
            "Decal" => PfxRenderer.Decal,
            "TexAnim" => PfxRenderer.TexAnim,
            "GroundDecal" => PfxRenderer.GroundDecal,
            "GroundDecalAnimated" => PfxRenderer.GroundDecalAnimated,
            _ => throw new InvalidDataException($"unknown renderer type {renderer}"),
        };
        f.TexMin = new Vector2(F32(), F32());
        f.TexMax = new Vector2(F32(), F32());
        if (f.Renderer is PfxRenderer.TexAnim or PfxRenderer.GroundDecalAnimated) f.NumFrames = I32();
        f.ParticleCount = I32();
        if (f.ParticleCount < 0) throw new InvalidDataException("negative particle count");
        if (Str() != "Default") throw new InvalidDataException("unknown particle type");
        for (int c = 0; c < 4; c++)
        {
            int type = I32();
            f.Curves[c] = type switch
            {
                1 or 2 => new PfxCurve(type, new[] { F32(), F32() }),
                3 => new PfxCurve(type, new[] { F32(), F32(), F32(), F32() }),
                4 => new PfxCurve(type, new[] { F32(), F32(), F32(), F32(), F32(), F32() }),
                5 or 6 => ReadNoise(type),
                _ => new PfxCurve(0, new[] { F32() }),                           // 0 and every unknown id: constant
            };
        }
        PfxCurve ReadNoise(int type) { int offset = I32(); return new PfxCurve(type, new[] { F32(), F32(), F32() }, offset); }
        if (f.Version == "0002") f.PassIndex = I32();
        if (at != data.Length) throw new InvalidDataException($"{data.Length - at} bytes after the last field");
        return f;
    }

    /// <summary>
    /// After the params block: <c>ttl - ttlVar &lt;= 0</c> sets <c>ttlVar = max(ttl - 0.1, 0)</c> (S 004f3250; no shipped file
    /// triggers it).
    /// </summary>
    public void ApplyLoadFixups()
    {
        if (Ttl - TtlVar <= 0) TtlVar = MathF.Max(Ttl - 0.1f, 0);
    }
}
