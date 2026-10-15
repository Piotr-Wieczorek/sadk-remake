using System.Numerics;
using Sadk.Formats.Container;
using Sadk.Formats.Effects;

namespace Sadk.Viewer.Particles;

/// <summary>
/// The draws of ai::math::RandomGenerator that the particle system makes (sadk-resurrected
/// docs/sim/particles.md §2.9): unit() S 006ec410 and NextInRange S 006ec3a0 on the Park-Miller generator.
/// </summary>
public sealed class ParticleRandom
{
    ParkMiller g;
    public ParticleRandom(uint seed) => g = new ParkMiller(seed);
    /// <summary>
    /// SetSeed S 006ec2a0 (with its bit balancing).
    /// </summary>
    public void SetSeed(uint seed) => g = new ParkMiller(seed);
    /// <summary>
    /// (state mod 1000001) / 1000000, 0 .. 1.000001.
    /// </summary>
    public float Unit() => (float)((g.Next() % 1000001) / 1000000.0);
    /// <summary>
    /// a + (state mod (b - a + 1)), unsigned modulo, a .. b inclusive.
    /// </summary>
    public int Range(int a, int b) => unchecked(a + (int)(g.Next() % (uint)(b - a + 1)));
}

/// <summary>
/// The four curves of an effect, each multiplying its channel by f(t) over the normalised life
/// (particles.md §2.5, §3.6; the evaluators S 004f1db0 .. S 004f2830).
/// </summary>
static class ParticleCurves
{
    static readonly float[] SinTable = Enumerable.Range(0, 256).Select(i => (float)Math.Sin(2 * Math.PI * i / 256)).ToArray();

    /// <summary>
    /// Math_FastCosLut S 006e8a50: sinTable[(round(x * 256 / 2pi) + 64) &amp; 255].
    /// </summary>
    static float CosLut(float x) => SinTable[((int)MathF.Round(x * 40.743664f) + 64) & 255];

    public static float Eval(PfxCurve c, float t)
    {
        var v = c.Values;
        switch (c.Type)
        {
            case 1: return v[0] + (v[1] - v[0]) * t;
            case 2: return v[0] + (v[1] - v[0]) * (1 - CosLut(MathF.PI * t)) / 2;
            case 3:
            {
                // four-point cubic from startValue (p0) to endValue (p2); startSlope and endSlope are points
                float c3 = v[3] - v[2] - v[1] + v[0], c2 = v[1] - v[0] - c3, c1 = v[2] - v[1];
                return v[0] + c1 * t + c2 * t * t + c3 * t * t * t;
            }
            case 4:
            {
                // the original's own tangents (Prepare S 004f22c0), not a textbook hermite
                float k = (1 - v[4]) / 2, b = v[5];
                float m0 = k * (1 + b) * (v[0] - v[1]) + k * (1 - b) * (v[3] - v[0]);
                float m1 = k * (1 + b) * (v[3] - v[0]) + k * (1 - b) * (v[2] - v[3]);
                float t2 = t * t, t3 = t2 * t;
                return v[0] * (2 * t3 - 3 * t2 + 1) + m0 * (t3 - 2 * t2 + t) + m1 * (t3 - t2) + v[2] * (3 * t2 - 2 * t3);
            }
            case 5:
            case 6:
            {
                float x = v[0] * t;
                int i = (int)x;
                float f = x - i;
                float w = c.Type == 5 ? f : (1 - MathF.Cos(MathF.PI * f)) / 2;
                float noise = (1 - w) * Lattice(i + c.Offset) + w * Lattice(i + c.Offset + 1);
                return noise * v[1] + v[2];
            }
            default: return v[0];
        }
    }

    /// <summary>
    /// The noise lattice of S 004f2620 / S 004f2830 (32-bit wrapping), values in (0.875, 1].
    /// </summary>
    static float Lattice(int j)
    {
        unchecked
        {
            int n = j * 0x3a;
            n ^= n << 13;
            return (float)(1 - ((n * (n * n * 0x3d73 + 0xc0ae5) + 0x208dd0d) & 0x7ffffff) * (1.0 / (1 << 30)));
        }
    }
}

/// <summary>
/// ai::render::Particle (0x78 bytes, particles.md §2.6).
/// </summary>
public sealed class Particle
{
    public float CamDistSq = -1;
    public Vector3 CurPos;
    public float CurSize;
    public Vector4 CurColor = Vector4.One;
    public float LifeT;
    public Vector3 CurVelocity;
    public bool Spawned;
    public float SpawnTime, Ttl;
    public Vector3 StartPos, Velocity;
    public Vector4 StartColor;
    public float StartSize;
}

/// <summary>
/// ai::render::ParticleEmitter with its ParticleEmitterParams: one started effect (particles.md §2.2, §2.3, §3).
/// Positions are in the original's world (left-handed; Godot's with z negated). Nothing is integrated over time:
/// the state at a frame follows from the elapsed time and the stored cycle values.
/// </summary>
public sealed class ParticleEmitter
{
    /// <summary>
    /// ParticleEmitterParams +0x70: the low 16 bits of the params vtable pointer S 007e53a0.
    /// </summary>
    public const uint RandomSeed = 0x53a0;

    public readonly PfxFile Def;
    public readonly string Name;
    readonly ParticleRandom random = new(RandomSeed);
    public readonly Particle[] Particles;
    public Vector3 Position;
    public Quaternion Rotation = Quaternion.Identity;
    public float StartTime;
    public bool Active, Emitting;
    /// <summary>
    /// -1: deleted only by its owner; 0: deleted once it has shown a particle and shows none; 1: has shown one.
    /// </summary>
    public int AutoDelete = -1;
    public int VisibleCount;
    /// <summary>
    /// The visible particles of the last update, far to near.
    /// </summary>
    public readonly List<Particle> Sorted = new();
    public Vector3 BoundsMin = new(float.MaxValue), BoundsMax = new(float.MinValue);

    /// <summary>
    /// ParticleManager::LoadEmitterFile S 004e0950: construct, Restart(managerTime), Load. The load advances the
    /// generator: Spawn of every particle (13 draws each), then Reset(params) of every particle (11 draws each).
    /// </summary>
    public ParticleEmitter(PfxFile def, string name, float managerTime)
    {
        Def = def;
        Name = name;
        StartTime = managerTime;
        Particles = new Particle[def.ParticleCount];
        for (int n = 0; n < Particles.Length; n++)
        {
            Particles[n] = new Particle();
            Spawn(Particles[n], (n + 1) * def.Spawn);
        }
        foreach (var p in Particles) Reset(p, true);
    }

    /// <summary>
    /// ParticleEmitterParams::Reseed S 004f2c90: SetSeed(randomSeed + offset).
    /// </summary>
    public void Reseed(int offset) => random.SetSeed(unchecked(RandomSeed + (uint)offset));

    /// <summary>
    /// SetPosition S 004f0730: also adds the point to the bounds.
    /// </summary>
    public void SetPosition(Vector3 p)
    {
        Position = p;
        Grow(p);
    }

    /// <summary>
    /// Restart S 004f04b0: particle n begins its first cycle (n + 1) * spawn plus one spawn delay after startTime.
    /// </summary>
    public void Restart(float startTime)
    {
        StartTime = startTime;
        Sorted.Clear();
        for (int n = 0; n < Particles.Length; n++)
        {
            Reset(Particles[n], false);
            Spawn(Particles[n], (n + 1) * Def.Spawn);
        }
    }

    float Draw(float value, float var) => value + var * (2 * random.Unit() - 1);
    Vector3 Draw(Vector3 v, Vector3 var) { float x = Draw(v.X, var.X), y = Draw(v.Y, var.Y), z = Draw(v.Z, var.Z); return new(x, y, z); }
    Vector4 Draw(Vector4 v, Vector4 var)
    {
        float x = Draw(v.X, var.X), y = Draw(v.Y, var.Y), z = Draw(v.Z, var.Z), w = Draw(v.W, var.W);
        return new(x, y, z, w);
    }
    // the params' draws (slots 4..9, particles.md §3.3); R(q) rotates by the emitter quaternion ([TODO] the
    // handedness of S 004f3620 for non-identity rotations: every effect started here has the identity)
    float DrawTtl() => MathF.Max(Draw(Def.Ttl, Def.TtlVar), 0.1f);
    float DrawDelay() => MathF.Max(Draw(Def.Spawn, Def.SpawnVar), 0);
    Vector3 DrawPosition() => Vector3.Transform(Draw(Def.Pos, Def.PosVar), Rotation) + Position;
    Vector3 DrawVelocity() => Vector3.Transform(Draw(Def.Vel, Def.VelVar), Rotation);
    Vector4 DrawColor() => Draw(Def.Color, Def.ColorVar);
    float DrawSize() => Draw(Def.Size, Def.SizeVar);

    /// <summary>
    /// Particle::Spawn S 004f1660: ttl, spawn time, position, velocity, colour, size (13 draws).
    /// </summary>
    void Spawn(Particle p, float baseTime)
    {
        p.Ttl = DrawTtl();
        p.SpawnTime = DrawDelay() + baseTime;
        p.StartPos = DrawPosition();
        p.Velocity = DrawVelocity();
        p.StartColor = DrawColor();
        p.StartSize = DrawSize();
        p.Spawned = true;
    }

    /// <summary>
    /// Particle::Reset S 004f1820; with the params: position, velocity, colour, ttl (11 draws); without: zeros.
    /// </summary>
    void Reset(Particle p, bool withParams)
    {
        if (withParams)
        {
            p.StartPos = DrawPosition();
            p.Velocity = DrawVelocity();
            p.StartColor = DrawColor();
            p.Ttl = DrawTtl();
        }
        else
        {
            p.StartPos = Vector3.Zero; p.Velocity = Vector3.Zero; p.StartColor = Vector4.One; p.Ttl = 0;
        }
        p.StartSize = 0; p.SpawnTime = 0; p.Spawned = false; p.CurColor = Vector4.One;
    }

    void Grow(Vector3 p) { BoundsMin = Vector3.Min(BoundsMin, p); BoundsMax = Vector3.Max(BoundsMax, p); }

    /// <summary>
    /// ParticleEmitter::Update S 004f0790: the bounds start at the emitter position; every visible particle is
    /// sorted far to near and grows the bounds by a cube of its size.
    /// </summary>
    public void Update(float time, Vector3 cameraPos)
    {
        if (Particles.Length == 0) return;
        BoundsMin = BoundsMax = Position;
        VisibleCount = 0;
        Sorted.Clear();
        float elapsed = time - StartTime;
        foreach (var p in Particles)
        {
            p.CamDistSq = -1;
            if (!UpdateParticle(p, elapsed)) continue;
            p.CamDistSq = (p.CurPos - cameraPos).LengthSquared();
            int at = Sorted.Count;
            while (at > 0 && Sorted[at - 1].CamDistSq < p.CamDistSq) at--;
            Sorted.Insert(at, p);
            var h = new Vector3(p.CurSize / 2);
            Grow(p.CurPos - h); Grow(p.CurPos + h);
            VisibleCount++;
            if (AutoDelete == 0) AutoDelete = 1;
        }
    }

    /// <summary>
    /// Particle::Update S 004f16c0 (particles.md §3.5); true when the particle is visible.
    /// </summary>
    bool UpdateParticle(Particle p, float elapsed)
    {
        float age = elapsed - p.SpawnTime;
        if (age < 0)
        {
            if (!Emitting && age > -p.Ttl) p.SpawnTime += p.Ttl;      // never born while not emitting
            p.StartPos = DrawPosition();                               // re-drawn every frame until birth
            p.Velocity = DrawVelocity();
            return false;
        }
        int loops = (int)(age / p.Ttl);
        if (Def.MaxLoops > 0 && (int)(p.SpawnTime / p.Ttl) + loops >= Def.MaxLoops) return false;
        if (loops >= 1)
        {
            if (!Emitting)
            {
                p.Spawned = false;                                     // retired
                p.StartPos = DrawPosition();
                return false;
            }
            p.StartPos = DrawPosition();
            p.Velocity = DrawVelocity();
            p.StartColor = DrawColor();
            if (!p.Spawned)                                            // re-arm a retired particle
            {
                p.Spawned = true;
                p.SpawnTime += (loops + 1) * p.Ttl;
                p.StartPos = DrawPosition();
                return false;
            }
            p.SpawnTime += loops * p.Ttl;                              // next cycle; ttl and size are kept
        }
        float t = age / p.Ttl - loops;
        p.LifeT = t;
        ApplyCurves(p, t);
        return true;
    }

    /// <summary>
    /// Particle::ApplyCurves S 004f1960: the position is the start position plus the curved velocity of this
    /// instant times the age, not an integral of the velocity.
    /// </summary>
    void ApplyCurves(Particle p, float t)
    {
        p.CurVelocity = p.Velocity * ParticleCurves.Eval(Def.Curves[0], t);
        p.CurSize = p.StartSize * ParticleCurves.Eval(Def.Curves[1], t);
        float fc = ParticleCurves.Eval(Def.Curves[2], t);
        p.CurColor = new Vector4(p.StartColor.X * fc, p.StartColor.Y * fc, p.StartColor.Z * fc,
                                 p.StartColor.W * ParticleCurves.Eval(Def.Curves[3], t));
        p.CurPos = p.StartPos + p.CurVelocity * (t * p.Ttl);
    }

    /// <summary>
    /// Particles::Stop S 00696400 for an emitter the caller lets go: it deletes itself once it shows nothing;
    /// immediate also stops emitting, so it fades out.
    /// </summary>
    public void Stop(bool immediate)
    {
        AutoDelete = 0;
        if (immediate) Emitting = false;
    }
}
