using System.Numerics;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Particles;
using Sadk.Formats.Effects;
using Sadk.Presentation.Rendering;
using Sadk.Tests.Lua;

namespace Sadk.Tests.Renderer;

/// <summary>
/// core.game's particle effects without a scene tree (docs/remake/renderer.md §16; sadk-resurrected docs/sim/particles.md):
/// the effect files against the original's numbers, the curves, the mapping of a definition to an emitter, the bounds
/// Godot culls an emitter by, the caps, core.game's <c>visuals/particles.xml</c>, and the building layer's fire points and
/// demolition dust.
/// </summary>
public sealed class ParticleTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
    static string Effects => Path.Combine(InstallationFactAttribute.Root, "data", "game", "scripts", "effects");
    static PfxFile Effect(string name) => PfxFile.Load(Path.Combine(Effects, name + ".pfx"));

    // ── the effect files (particles.md §3.1, §6.1) ──────────────────────────────────────────────────────────────

    [InstallationFact]
    public void EveryShippedEffectReadsAndConvertsWithoutLoss()
    {
        var files = Directory.GetFiles(Effects, "*.pfx");
        Assert.Equal(64, files.Length);
        foreach (var f in files)
        {
            var raw = PfxFile.Parse(File.ReadAllBytes(f), applyLoadFixups: false);
            Assert.Equal("0002", raw.Version);
            Assert.Equal(PfxJson.Write(raw), PfxJson.Write(PfxJson.Read(PfxJson.Write(raw), applyLoadFixups: false)));
        }
        // the statistics of §3.1: renderers, passes, maxLoops
        var all = files.Select(f => PfxFile.Load(f)).ToList();
        Assert.Equal((49, 12, 2, 1, 0), (all.Count(p => p.Renderer == PfxRenderer.Decal), all.Count(p => p.Renderer == PfxRenderer.TexAnim),
            all.Count(p => p.Renderer == PfxRenderer.GroundDecal), all.Count(p => p.Renderer == PfxRenderer.GroundDecalAnimated),
            all.Count(p => p.Renderer == PfxRenderer.Default)));
        Assert.Equal((34, 16, 8, 6), (all.Count(p => p.PassIndex == 3), all.Count(p => p.PassIndex == 2), all.Count(p => p.PassIndex == 0),
            all.Count(p => p.PassIndex == 1)));
        Assert.Equal((44, 18, 1, 1), (all.Count(p => p.MaxLoops == 0), all.Count(p => p.MaxLoops == 1), all.Count(p => p.MaxLoops == 2),
            all.Count(p => p.MaxLoops == 5)));
    }

    [InstallationFact]
    public void TheEffectsTheBuildingsStartHaveTheOriginalsValues()
    {
        // §6.1: renderer, frames, count, curve types, pass, maxLoops, ttl, spawn, size
        var fire = Effect("BuildingFire");
        Assert.Equal((PfxRenderer.TexAnim, 6, 59, 3, 0), (fire.Renderer, fire.NumFrames, fire.ParticleCount, fire.PassIndex, fire.MaxLoops));
        Assert.Equal((1.8f, 0.015f, 1.8f), (fire.Ttl, fire.Spawn, fire.Size));
        Assert.Equal(new[] { 3, 3, 1, 1 }, fire.Curves.Select(c => c.Type));
        var dust = Effect("DemolitionDust");
        Assert.Equal((PfxRenderer.Decal, 50, 1, 1, 5f, 7f), (dust.Renderer, dust.ParticleCount, dust.PassIndex, dust.MaxLoops, dust.Ttl, dust.Size));
        var small = Effect("SmallDemolitionDust");
        Assert.Equal((50, 1, 5f), (small.ParticleCount, small.MaxLoops, small.Size));
        var smoke = Effect("WhiteSmoke");
        Assert.Equal((PfxRenderer.Decal, 50, 2, 0), (smoke.Renderer, smoke.ParticleCount, smoke.PassIndex, smoke.MaxLoops));
        // Buoy_Fire's worked example (§6.1): colour linear 0 → 20, opacity 1 → 0.33
        var buoy = Effect("Buoy_Fire");
        Assert.Equal((1, 20f), (buoy.Curves[2].Type, buoy.Curves[2].Values[1]));
        Assert.Equal(0f, buoy.Curves[2].Values[0], 6);            // a denormal (bits 5) in the file
    }

    // ── curves (§3.6) ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheCubicRunsFromStartValueToEndValueAndItsSlopesArePoints()
    {
        var c = new PfxCurve(3, new[] { 0.1f, -2f, 3f, 10f });       // Buoy_Fire's velocity
        Assert.Equal(0.1f, ParticleCurves.Eval(c, 0), 5);
        Assert.Equal(3f, ParticleCurves.Eval(c, 1), 4);
        // c3 = p3 - p2 - p1 + p0 = 9.1, c2 = p1 - p0 - c3 = -11.2, c1 = p2 - p1 = 5
        Assert.Equal(0.1f + 5 * 0.5f - 11.2f * 0.25f + 9.1f * 0.125f, ParticleCurves.Eval(c, 0.5f), 4);
    }

    [Fact]
    public void TheHermiteEndsAtEndValueWithTheOriginalsTangents()
    {
        var c = new PfxCurve(4, new[] { 1f, 2f, 0.5f, 3f, 0f, 0f });
        Assert.Equal(1f, ParticleCurves.Eval(c, 0), 5);
        Assert.Equal(0.5f, ParticleCurves.Eval(c, 1), 5);
        // m0 = 0.5 (p0 - p1) + 0.5 (p3 - p0) = 0.5, m1 = 0.5 (p3 - p0) + 0.5 (p2 - p3) = -0.25 at t = 0.5
        float t = 0.5f, t2 = t * t, t3 = t2 * t;
        float expected = 1 * (2 * t3 - 3 * t2 + 1) + 0.5f * (t3 - 2 * t2 + t) - 0.25f * (t3 - t2) + 0.5f * (3 * t2 - 2 * t3);
        Assert.Equal(expected, ParticleCurves.Eval(c, t), 5);
    }

    [Fact]
    public void LinearCosineAndUnknownCurves()
    {
        Assert.Equal(1f, ParticleCurves.Eval(new PfxCurve(1, new[] { 1f, 0.33f }), 0), 5);
        Assert.Equal(0.665f, ParticleCurves.Eval(new PfxCurve(1, new[] { 1f, 0.33f }), 0.5f), 5);
        Assert.Equal(2f, ParticleCurves.Eval(new PfxCurve(2, new[] { 0f, 2f }), 1), 5);
        Assert.Equal(1f, ParticleCurves.Eval(new PfxCurve(2, new[] { 0f, 2f }), 0.5f), 5);
        Assert.Equal(0.7f, ParticleCurves.Eval(new PfxCurve(9, new[] { 0.7f }), 0.3f), 5);
        // the cosine table is quantised to 256 steps per turn: cos(0.01) reads cos(0)
        Assert.Equal(1f, ParticleCurves.CosLut(0.01f), 6);
    }

    [Fact]
    public void TheNoiseLatticeLiesBetweenSevenEighthsAndOne()
    {
        for (int j = -1000; j < 1000; j++)
        {
            float v = ParticleCurves.Lattice(j);
            Assert.InRange(v, 0.875f, 1f);
        }
    }

    // ── emitter setup (renderer.md §16) ──────────────────────────────────────────────────────────────────────────

    [InstallationFact]
    public void AnEffectMapsToItsEmitter()
    {
        var fire = EmitterSetup.For(Effect("BuildingFire"));
        Assert.Equal((59, 59, 3, true, true, false, null), (fire.Pool, fire.Amount, fire.Pass, fire.Billboard, fire.Animated, fire.HalfTexel, fire.Lasts));
        var d = Effect("DemolitionDust");
        var dust = EmitterSetup.For(d);
        Assert.Equal((50, 1, true, false, true), (dust.Amount, dust.Pass, dust.Billboard, dust.Animated, dust.HalfTexel));
        Assert.Equal(2 * (d.Ttl + d.TtlVar), dust.Lasts!.Value, 4);           // maxLoops 1: done within two cycles
        var wake = EmitterSetup.For(Effect("ShipFX"));
        Assert.Equal((false, true), (wake.Billboard, wake.Animated));         // GroundDecalAnimated
        var boat = EmitterSetup.For(Effect("BoatFX"));
        Assert.Equal((false, false, false), (boat.Billboard, boat.Animated, boat.HalfTexel));
    }

    [Fact]
    public void ALowerDetailSpreadsFewerParticlesOverThePool()
    {
        var f = new PfxFile { ParticleCount = 59, Ttl = 1, Size = 1, Renderer = PfxRenderer.Decal, Curves = Constant() };
        var half = EmitterSetup.For(f, 0.5f);
        Assert.Equal(30, half.Amount);
        Assert.Equal(new[] { 0, 1, 3, 5 }, new[] { 0, 1, 2, 3 }.Select(half.PoolIndex));   // every other one, across the stagger
        Assert.Equal(57, half.PoolIndex(29));
        Assert.Equal(1, EmitterSetup.For(f, 0.001f).Amount);                                // never none of a non-empty pool
        Assert.Equal(10, EmitterSetup.For(f, 1, maxParticles: 10).Amount);
        Assert.Equal(0, EmitterSetup.For(new PfxFile { Curves = Constant() }).Amount);
    }

    /// <summary>
    /// Godot processes and draws an emitter only while its box is in view; the box must hold every particle the closed form
    /// can place (§3.3, §3.7), with the most extreme draws at every point of the life.
    /// </summary>
    [InstallationFact]
    public void TheBoxHoldsEveryParticleOfEveryShippedEffect()
    {
        foreach (var path in Directory.GetFiles(Effects, "*.pfx"))
        {
            var f = PfxFile.Load(path);
            var s = EmitterSetup.For(f);
            for (int i = 0; i <= 32; i++)
            {
                float t = i / 32f;
                float fv = ParticleCurves.Eval(f.Curves[0], t), fs = ParticleCurves.Eval(f.Curves[1], t);
                foreach (var sign in Corners())
                {
                    var pos = f.Pos + sign * f.PosVar;
                    var vel = f.Vel + sign * f.VelVar;
                    float half = MathF.Abs((f.Size + MathF.Abs(f.SizeVar)) * fs) / 2;
                    var p = pos + vel * fv * (t * s.TtlMax);
                    var g = new Vector3(p.X, p.Y, -p.Z);
                    foreach (var e in new[] { -half, half })
                    {
                        var q = g + new Vector3(e);
                        Assert.True(q.X >= s.BoundsMin.X - 1e-3f && q.Y >= s.BoundsMin.Y - 1e-3f && q.Z >= s.BoundsMin.Z - 1e-3f
                                    && q.X <= s.BoundsMax.X + 1e-3f && q.Y <= s.BoundsMax.Y + 1e-3f && q.Z <= s.BoundsMax.Z + 1e-3f,
                            $"{Path.GetFileName(path)} at t = {t}: {q} outside {s.BoundsMin} .. {s.BoundsMax}");
                    }
                }
            }
        }

        static IEnumerable<Vector3> Corners()
        {
            for (int m = 0; m < 8; m++) yield return new Vector3((m & 1) != 0 ? 1 : -1, (m & 2) != 0 ? 1 : -1, (m & 4) != 0 ? 1 : -1);
        }
    }

    // ── the caps ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheBudgetRefusesBeyondTheCapsAndTakesBackWhatGoes()
    {
        var b = new EmitterBudget { EmittersPerEffect = 2, Particles = 100 };
        Assert.True(b.TryTake("BuildingFire", 40));
        Assert.True(b.TryTake("buildingfire", 40));            // names without regard to case, as the effect table
        Assert.False(b.TryTake("BuildingFire", 1));            // the effect is full
        Assert.False(b.TryTake("DemolitionDust", 50));         // the total is full
        Assert.True(b.TryTake("DemolitionDust", 20));
        Assert.Equal((3, 100, 2), (b.Emitters, b.ParticlesInUse, b.Refused));
        b.Release("BuildingFire", 40);
        Assert.Equal(1, b.Of("BuildingFire"));
        Assert.True(b.TryTake("BuildingFire", 40));
        b.Release("Nothing", 10);                              // an effect that has no emitter changes nothing
        Assert.Equal(100, b.ParticlesInUse);
        Assert.False(b.TryTake("BuildingFire", 1, counted: false));   // a parked emitter waiting for room is not counted
        Assert.Equal(2, b.Refused);
    }

    // ── the emitters' life (particles.md §3.8) ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>CullAndSortEmitters</c> S 004e0660 deletes only an emitter its owner let go (<c>Particles::Stop</c> S 00696400): one the
    /// owner holds stays however long it pauses or has run out, parked while it shows nothing, so the owner's handle stays
    /// valid.
    /// </summary>
    [Theory]
    [InlineData(false, false, false, EmitterFate.Keep)]        // let go, its particles still in flight
    [InlineData(false, false, true, EmitterFate.Free)]         // let go and done
    [InlineData(false, true, true, EmitterFate.Free)]          // parked, then let go: done
    [InlineData(false, true, false, EmitterFate.Keep)]         // parked, let go while its last particles fade: no wake
    [InlineData(true, false, false, EmitterFate.Keep)]         // held, running
    [InlineData(true, false, true, EmitterFate.Park)]          // held, paused or run out: never freed
    [InlineData(true, true, true, EmitterFate.Keep)]           // held and parked
    [InlineData(true, true, false, EmitterFate.Wake)]          // held, made to emit again
    public void AnEmitterIsFreedOnlyOnceItsOwnerLetItGo(bool attached, bool parked, bool done, EmitterFate fate) =>
        Assert.Equal(fate, EmitterLife.Next(attached, parked, done));

    [Fact]
    public void CoreGamesParticleLooksNameEveryPassAndBothDetails()
    {
        var doc = XDocument.Load(Path.Combine(Repo(), "src", "Base", "core.game", "assets", "visuals", "particles.xml"));
        var l = ParticleLooks.Parse(doc);
        Assert.Empty(l.Problems);
        Assert.Equal("game/scripts/effects", l.EffectFolder);
        Assert.Equal(@"[data]\gfx\particles_texture.tga", l.Atlas);
        for (int pass = 0; pass <= 5; pass++)
        {
            var shader = l.PassShader(pass);
            Assert.NotNull(shader);
            Assert.True(File.Exists(Path.Combine(Repo(), "src", "Base", "core.game", "assets", shader!)), shader);
        }
        Assert.True(File.Exists(Path.Combine(Repo(), "src", "Base", "core.game", "assets", l.ProcessShader)));
        var (share, perEffect, particles) = l.Budget(ParticleDetail.Faithful);
        Assert.Equal(1f, share);
        Assert.True(perEffect > 0 && particles > 0);
        Assert.Equal(0.5f, l.Budget(ParticleDetail.Low).Share);
        Assert.Equal(0f, l.Budget(ParticleDetail.Off).Share);   // off is no budget: nothing starts
        Assert.NotEmpty(ParticleLooks.Parse(null).Problems);
    }

    // ── the building layer's particles (rendering.md §3.9) ──────────────────────────────────────────────────────

    [Fact]
    public void TheFirePointsAreEveryThirdFireNodeFromThree()
    {
        // InitFirePoints S 006ac510: the counter grows by 3 before each lookup and stops at the first missing name
        var bones = Enumerable.Range(0, 31).Select(i => $"FIRE_{i:00}").ToHashSet();
        Assert.Equal(new[] { "FIRE_03", "FIRE_06", "FIRE_09", "FIRE_12", "FIRE_15", "FIRE_18", "FIRE_21", "FIRE_24", "FIRE_27", "FIRE_30" },
            BuildingRules.FireBoneNames(bones.Contains));
        bones.Remove("FIRE_09");
        Assert.Equal(new[] { "FIRE_03", "FIRE_06" }, BuildingRules.FireBoneNames(bones.Contains));
        Assert.Empty(BuildingRules.FireBoneNames(n => n == "FIRE_00"));
    }

    [Fact]
    public void TheFallbackFirePointsSpreadOverEightyPercentAtTheCentresHeight()
    {
        var bounds = new Godot.Aabb(new Godot.Vector3(10, 2, -20), new Godot.Vector3(6, 8, 4));
        var r = new ParticleRandom(BuildingRules.FireStreamSeed);
        var points = BuildingRules.FallbackFirePoints(bounds, r.Unit);
        Assert.Equal(5, points.Length);
        foreach (var p in points)
        {
            Assert.Equal(6f, p.Y, 5);                                   // the centre's height
            Assert.InRange(p.X, 13 - 0.4f * 6 - 1e-4f, 13 + 0.4f * 6 + 1e-4f);
            Assert.InRange(p.Z, -18 - 0.4f * 4 - 1e-4f, -18 + 0.4f * 4 + 1e-4f);
        }
        // two draws per point from the stream seeded 0x5432ace0, x first; z in the original's axes is Godot's negated
        var again = new ParticleRandom(BuildingRules.FireStreamSeed);
        float rx = again.Unit(), rz = again.Unit();
        Assert.Equal(13 + (2 * rx - 1) * 2.4f, points[0].X, 4);
        Assert.Equal(-18 - (2 * rz - 1) * 1.6f, points[0].Z, 4);
    }

    [Theory]
    [InlineData(7, "DemolitionDust")]       // SizeSmall: fits every plot
    [InlineData(6, "DemolitionDust")]
    [InlineData(4, "DemolitionDust")]       // SizeLarge
    [InlineData(8, "SmallDemolitionDust")]  // SizeMine
    [InlineData(16, "SmallDemolitionDust")] // SizeShip
    [InlineData(68, "DemolitionDust")]      // SizeLarge | SizeMilitary
    public void TheDemolitionDustFollowsTheLargePlotBit(int size, string effect)
    {
        // the plot looks are the base game's registrations: made here, not left to a test that ran before
        BaseSelection.Ensure();
        Assert.Equal(effect, BuildingRules.DemolitionDust(size));
    }

    [Fact]
    public void ABuildingClipEventsOffsetIsThreeNumbers()
    {
        var d = BuildingDescriptors.Parse(System.Xml.Linq.XDocument.Parse("""
            <Buildings><Building name="A" mesh="a.KEX"><Working file="w.KEX">
              <Particle start="1" name="Smoke" offset="0.5 1 2"/><Particle start="2" name="Dust" offset="3"/><Particle start="3" name="Fire"/>
            </Working></Building></Buildings>
            """));
        var events = d.Find("A")!.Working!.Events;
        Assert.Equal(new[] { 0.5f, 1, 2 }, events[0].Offset);
        Assert.Equal(new[] { 3f, 0, 0 }, events[1].Offset);
        Assert.Null(events[2].Offset);
        Assert.Equal(0f, events[2].Duration);
        Assert.Empty(d.Problems);
    }

    // ── EventBase::Tick (S 006b00f0) ──

    sealed class Recorded : Core.Game.Rendering.Clips.ClipEvent
    {
        public readonly List<string> Log = new();
        public int Updates = int.MaxValue;
        public double At;

        public Recorded(float start, float duration) : base(start, duration) { }

        protected override void Begin(double now, float localTime, float rate)
        {
            Log.Add($"start {localTime}");
            At = rate > 0 ? now - (localTime - Start) / rate : now;
        }

        protected override bool Update(float localTime)
        {
            Log.Add($"update {localTime}");
            return --Updates > 0;
        }

        protected override void Destroy() => Log.Add("destroy");
    }

    [Fact]
    public void AClipEventStartsOnceAtItsTimeWhileEnabledAndUpdatesInTheSameTick()
    {
        var e = new Recorded(1.0f, 0) { Updates = 2 };
        var late = new Recorded(5.0f, 0);
        var runner = new Core.Game.Rendering.Clips.ClipEventRunner(new[] { e, late });
        runner.Tick(9.75, 0.5f, 2, true);
        Assert.Empty(e.Log);
        Assert.False(runner.Due(0.5f));
        Assert.True(runner.Due(1.5f));
        runner.Tick(10, 1.5f, 2, false);                        // due, but the visual is not enabled
        Assert.Empty(e.Log);
        runner.Tick(10, 1.5f, 2, true);
        Assert.Equal(new[] { "start 1.5", "update 1.5" }, e.Log);
        Assert.Equal(10 - 0.5 / 2, e.At, 6);                    // dated to its own moment: start / rate after the clip's start
        runner.Tick(10.25, 2f, 2, true);
        Assert.False(e.Active);                                 // its update said so
        runner.Tick(10.75, 3f, 2, true);
        Assert.Equal(3, e.Log.Count);
        Assert.Empty(late.Log);
        runner.End();                                           // RemoveAnimation: every event's destructor
        Assert.Equal("destroy", e.Log[^1]);
        Assert.Equal(new[] { "destroy" }, late.Log);
        // a mod's kind is not re-armed for the clip's next play: its events are made anew
        var rearm = typeof(Core.Game.Rendering.Clips.ClipEventRunner).GetMethod("Rearm",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.False((bool)rearm.Invoke(runner, null)!);
    }

    static PfxCurve[] Constant() => Enumerable.Range(0, 4).Select(_ => new PfxCurve(0, new[] { 1f })).ToArray();
}
