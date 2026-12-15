using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Particles;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A figure's <c>SettlerSpeed</c> effect frame by frame (<see cref="CharacterLayer.StepSpeedEffect"/>,
/// <c>CharacterMovement::Update</c> S 006c57b0): it emits while the figure walks, pauses while it stands, and a handle that
/// was freed in between all the same (the particle layer parks a held one; a cleared map or a mod's service frees) is
/// dropped and the effect started anew, never touched.
/// </summary>
public sealed class SpeedEffectTests
{
    /// <summary>
    /// A handle like the particle layer's emitter: once freed (<see cref="Alive"/> false) every call throws, as Godot does for
    /// a disposed node.
    /// </summary>
    sealed class Handle : IEffectHandle
    {
        public bool Alive { get; set; } = true;
        public bool Emits { get; private set; } = true;
        public Transform3D At;

        public void SetEmitting(bool on, double now)
        {
            ObjectDisposedException.ThrowIf(!Alive, this);
            Emits = on;
        }

        public void TurnTo(Transform3D at)
        {
            ObjectDisposedException.ThrowIf(!Alive, this);
            At = at;
        }
    }

    sealed class FakeParticles : IParticles
    {
        public readonly List<Handle> Started = new();

        public IEffectHandle? Start(string effect, Node3D? owner, Vector3 position, double? startedAt = null) =>
            Start(effect, owner, new Transform3D(Basis.Identity, position), startedAt);

        public IEffectHandle? Start(string effect, Node3D? owner, Transform3D at, double? startedAt = null)
        {
            Assert.Equal("SettlerSpeed", effect);
            Assert.Null(owner);
            var h = new Handle { At = at };
            Started.Add(h);
            return h;
        }

        public IEffectHandle? OneShot(string effect, Vector3 world) => Start(effect, null, world);
        public void Follow(IEffectHandle? e, Func<double, Vector3> where) { }
        public void Stop(IEffectHandle? e, bool immediate) { }
        public IMovieHandle? Play(string? movie, Node3D? owner, Func<string?, Transform3D> place, double? startTime = null) => null;
        public void StopMovie(IMovieHandle? play) { }
    }

    static Transform3D At(float x) => new(Basis.Identity, new Vector3(x, 0, 0));

    [Fact]
    public void ItEmitsWhileTheFigureWalksAndPausesWhileItStands()
    {
        var particles = new FakeParticles();
        var fx = CharacterLayer.StepSpeedEffect(particles, null, moving: true, At(1), 0.0);
        var h = Assert.Single(particles.Started);
        Assert.Same(h, fx);
        Assert.Equal(At(1), h.At);

        fx = CharacterLayer.StepSpeedEffect(particles, fx, moving: false, At(1), 0.5);
        Assert.Same(h, fx);
        Assert.False(h.Emits);

        fx = CharacterLayer.StepSpeedEffect(particles, fx, moving: true, At(2), 1.0);
        Assert.Same(h, fx);
        Assert.True(h.Emits);
        Assert.Equal(At(2), h.At);
        Assert.Single(particles.Started);
    }

    /// <summary>
    /// A figure's paused effect is freed while it stands: walking on, it must not turn or switch the freed node (it throws
    /// <see cref="ObjectDisposedException"/>).
    /// </summary>
    [Fact]
    public void AHandleFreedWhileTheFigureStoodIsDroppedAndTheEffectStartedAnew()
    {
        var particles = new FakeParticles();
        var fx = CharacterLayer.StepSpeedEffect(particles, null, moving: true, At(1), 0.0);
        fx = CharacterLayer.StepSpeedEffect(particles, fx, moving: false, At(1), 0.5);
        var freed = particles.Started[0];
        freed.Alive = false;                                        // freed under it

        // standing on: the freed handle is let go, nothing is started
        fx = CharacterLayer.StepSpeedEffect(particles, fx, moving: false, At(1), 5.0);
        Assert.Null(fx);
        Assert.Single(particles.Started);

        // walking again from a kept freed handle too: a new effect, the freed one untouched
        fx = CharacterLayer.StepSpeedEffect(particles, freed, moving: true, At(3), 6.0);
        Assert.Equal(2, particles.Started.Count);
        Assert.Same(particles.Started[1], fx);
        Assert.Equal(At(3), particles.Started[1].At);
        Assert.Equal(At(1), freed.At);
    }

    [Fact]
    public void WithoutAParticleServiceNothingIsStarted() =>
        Assert.Null(CharacterLayer.StepSpeedEffect(null, null, moving: true, At(1), 0.0));
}
