using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// A started particle effect as its starter holds it (<see cref="IParticles.Start(string, Node3D?, Vector3, double?)"/>): a
/// building's fire, a clip's event, a ship's wake. core.game's <see cref="EffectEmitter"/> is one; a mod's particle service
/// gives its own. The starter holds it until it lets it go (<see cref="IParticles.Stop"/>): until then the effect stays,
/// paused or run out, and only the node it was started under going takes it along (the original's owner handle,
/// <c>S2CG::Particles</c>, particles.md §3.8). A handle let go is not used again.
/// </summary>
[ModApi]
public interface IEffectHandle
{
    /// <summary>
    /// Whether the effect still exists: false once it was freed (let go and run out, its owner node gone, or the shown map
    /// cleared); a handle that is not alive is dropped.
    /// </summary>
    bool Alive { get; }

    /// <summary>
    /// Whether new particles are born.
    /// </summary>
    bool Emits { get; }

    /// <summary>
    /// Starts or stops the birth of particles at the renderer's time <paramref name="now"/>.
    /// </summary>
    void SetEmitting(bool on, double now);

    /// <summary>
    /// Places and turns the effect in its owner's space.
    /// </summary>
    void TurnTo(Transform3D at);
}

/// <summary>
/// A playing effect movie as its starter holds it (<see cref="IParticles.Play"/>): a sacrifice's movie on its building.
/// core.game's <see cref="MoviePlay"/> is one.
/// </summary>
[ModApi]
public interface IMovieHandle
{
    /// <summary>
    /// Whether the movie has played to its end.
    /// </summary>
    bool Done { get; }
}
