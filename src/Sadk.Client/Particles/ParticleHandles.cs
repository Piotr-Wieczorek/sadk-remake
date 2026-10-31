using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// A started particle effect as its starter holds it (<see cref="IParticles.Start(string, Node3D?, Vector3, double?)"/>): a
/// building's fire, a clip's event, a ship's wake. core.game's <see cref="EffectEmitter"/> is one; a mod's particle service
/// gives its own.
/// </summary>
[ModApi]
public interface IEffectHandle
{
    /// <summary>
    /// Whether the effect still exists (its node was not freed); a handle that is not alive is dropped.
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
