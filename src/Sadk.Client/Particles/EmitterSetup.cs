using System.Numerics;
using Sadk.Formats.Effects;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// How one effect definition (<c>.pfx</c>, sadk-resurrected docs/sim/particles.md §3.1) becomes a Godot particle system
/// (docs/remake/renderer.md §16), without Godot: the pool, the particles drawn, the pass, the vertex builder's switches,
/// the bounds every particle stays in and how long a one-shot lasts. The particles themselves are the original's closed
/// form (§3.4 – §3.7), evaluated per frame by the process shader from the emitter's start time; nothing is integrated, so
/// an emitter Godot does not process while it is out of view shows the right state when it comes back (§3.5, last
/// point).
/// </summary>
/// <param name="Pool">the file's <c>particleCount</c>: the indices of the stagger <c>(n + 1) · spawn</c> (§3.4)</param>
/// <param name="Amount">the particles drawn: the pool, or every <c>Pool / Amount</c>-th of it at a lower detail or
/// under the cap</param>
/// <param name="Pass">the pass of <c>particle_shader.fx</c> (§3.11), 0 for an index outside 0 .. 5</param>
/// <param name="Billboard">camera-facing quads (<c>Decal</c>, <c>TexAnim</c>, and <c>Default</c>, whose point sprites no
/// shipped effect uses); else flat quads along the horizontal motion (<c>GroundDecal</c>, <c>GroundDecalAnimated</c>)</param>
/// <param name="Animated">a flip-book over the cycle (<c>TexAnim</c>, <c>GroundDecalAnimated</c>)</param>
/// <param name="HalfTexel">the half-texel shift of the <c>Decal</c> builder (S 004f3b80)</param>
/// <param name="TtlMax">the longest cycle a particle can draw, <c>ttl + ttlVar</c> (at least the clamp 0.1)</param>
/// <param name="BoundsMin">the box every particle stays in, around the emitter in Godot's axes</param>
/// <param name="BoundsMax"><inheritdoc cref="BoundsMin"/></param>
/// <param name="Lasts">seconds after the start by which every particle of an effect with <c>maxLoops &gt; 0</c> is done; null
/// for an endless effect</param>
public sealed record EmitterSetup(int Pool, int Amount, int Pass, bool Billboard, bool Animated, bool HalfTexel, float TtlMax,
    Vector3 BoundsMin, Vector3 BoundsMax, float? Lasts)
{
    /// <summary>
    /// The setup of a definition: <paramref name="share"/> of the pool is drawn (1 at the faithful detail), at most
    /// <paramref name="maxParticles"/>, at least one particle of a non-empty pool.
    /// </summary>
    public static EmitterSetup For(PfxFile f, float share = 1, int maxParticles = int.MaxValue)
    {
        int pool = Math.Max(0, f.ParticleCount);
        int amount = pool == 0 ? 0 : Math.Clamp((int)MathF.Ceiling(pool * Math.Clamp(share, 0, 1)), 1, Math.Max(1, Math.Min(pool, maxParticles)));
        bool billboard = f.Renderer is PfxRenderer.Decal or PfxRenderer.TexAnim or PfxRenderer.Default;
        bool animated = f.Renderer is PfxRenderer.TexAnim or PfxRenderer.GroundDecalAnimated;
        // RandomTtl S 004f3170 clamps every draw at 0.1
        float ttlMax = MathF.Max(f.Ttl + MathF.Abs(f.TtlVar), 0.1f);
        var (lo, hi) = Bounds(f, ttlMax, billboard);
        float? lasts = f.MaxLoops > 0 ? (f.MaxLoops + 1) * ttlMax : null;
        return new EmitterSetup(pool, amount, f.PassIndex is >= 0 and <= 5 ? f.PassIndex : 0, billboard, animated,
            f.Renderer == PfxRenderer.Decal, ttlMax, lo, hi, lasts);
    }

    /// <summary>
    /// The box around the emitter that holds every particle (§3.3, §3.7): the spawn box, the farthest the curved velocity
    /// carries a particle (<c>|vel| · max |fVel(t)| · t · ttl</c>) and half the largest size, in the original's emitter
    /// axes, then turned into Godot's (z negated). A ground quad turns with its motion, so it reaches its half diagonal.
    /// </summary>
    static (Vector3 Min, Vector3 Max) Bounds(PfxFile f, float ttlMax, bool billboard)
    {
        var (_, velT) = ParticleCurves.Max(f.Curves[ParticleCurves.Velocity]);
        var (sizeMax, _) = ParticleCurves.Max(f.Curves[ParticleCurves.Size]);
        var reach = (Abs(f.Vel) + Abs(f.VelVar)) * velT * ttlMax;
        float half = (MathF.Abs(f.Size) + MathF.Abs(f.SizeVar)) * sizeMax / 2 * (billboard ? 1 : MathF.Sqrt(2));
        var spread = Abs(f.PosVar) + reach + new Vector3(half);
        var lo = f.Pos - spread;
        var hi = f.Pos + spread;
        return (new Vector3(lo.X, lo.Y, -hi.Z), new Vector3(hi.X, hi.Y, -lo.Z));

        static Vector3 Abs(Vector3 v) => Vector3.Abs(v);
    }

    /// <summary>
    /// The pool index a drawn particle stands for: the drawn ones spread evenly over the pool, so a lower detail keeps the
    /// stagger's span (the process shader's <c>n</c>).
    /// </summary>
    public int PoolIndex(int drawn) => Amount <= 0 ? 0 : (int)((long)drawn * Pool / Amount);
}

/// <summary>
/// The remake's bound on the particle cost (renderer.md §16, principle 14; the original has none): at most so many live
/// emitters of one effect and so many particles in all; a start beyond either is refused and counted. The values are
/// core.game's <c>visuals/particles.xml</c> per detail level, the remake's own design values.
/// </summary>
public sealed class EmitterBudget
{
    readonly Dictionary<string, int> perEffect = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Live emitters allowed per effect (0 = none).
    /// </summary>
    public int EmittersPerEffect { get; set; } = int.MaxValue;

    /// <summary>
    /// Live particles allowed in all.
    /// </summary>
    public int Particles { get; set; } = int.MaxValue;

    /// <summary>
    /// The particles of the live emitters.
    /// </summary>
    public int ParticlesInUse { get; private set; }

    /// <summary>
    /// The live emitters.
    /// </summary>
    public int Emitters { get; private set; }

    /// <summary>
    /// Starts refused since the budget was made.
    /// </summary>
    public int Refused { get; private set; }

    /// <summary>
    /// The live emitters of one effect.
    /// </summary>
    public int Of(string effect) => perEffect.GetValueOrDefault(effect);

    /// <summary>
    /// Takes room for an emitter of <paramref name="amount"/> particles; false when the effect or the total is full, counted
    /// in <see cref="Refused"/> unless <paramref name="counted"/> is false (a parked emitter that waits for room to show
    /// again asks every frame).
    /// </summary>
    public bool TryTake(string effect, int amount, bool counted = true)
    {
        if (Of(effect) >= EmittersPerEffect || (long)ParticlesInUse + amount > Particles)
        {
            if (counted) Refused++;
            return false;
        }
        perEffect[effect] = Of(effect) + 1;
        ParticlesInUse += amount;
        Emitters++;
        return true;
    }

    /// <summary>
    /// Gives an emitter's room back.
    /// </summary>
    public void Release(string effect, int amount)
    {
        int n = Of(effect);
        if (n <= 0) return;
        if (n == 1) perEffect.Remove(effect);
        else perEffect[effect] = n - 1;
        ParticlesInUse = Math.Max(0, ParticlesInUse - amount);
        Emitters = Math.Max(0, Emitters - 1);
    }
}
