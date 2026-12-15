using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The particle effects and effect movies as the layers and the scene's events start them (docs/remake/renderer.md §2.2,
/// §16): a building's fires, a clip's particle event, a demolition's dust, a projectile's trail, a sacrifice's movie.
/// core.game's <see cref="ParticleLayer"/> serves it; a layer resolves it from <see cref="WorldRenderer.Services"/> when it
/// is shown and starts nothing when there is none. Times are on the renderer's clock (<see cref="WorldRenderer.Clock"/>).
/// </summary>
[ModApi]
public interface IParticles
{
    /// <summary>
    /// Starts an effect by name (<c>Particles::StartByName</c> S 00696620) at a position in its owner's space (in world space
    /// without an owner), started at <paramref name="startedAt"/> (now when null). Null when it is not started: no map, the
    /// particles off, an unknown effect, or the budget spent. The caller holds the effect until it lets it go with
    /// <see cref="Stop"/> (<see cref="IEffectHandle"/>); a fire-and-forget effect is a <see cref="OneShot"/>.
    /// </summary>
    IEffectHandle? Start(string effect, Node3D? owner, Vector3 position, double? startedAt = null);

    /// <summary>
    /// Starts an effect placed and turned by <paramref name="at"/> in its owner's space, as <see cref="Start(string, Node3D?, Vector3, double?)"/>.
    /// </summary>
    IEffectHandle? Start(string effect, Node3D? owner, Transform3D at, double? startedAt = null);

    /// <summary>
    /// A one-shot at a world position that its owner lets go at once.
    /// </summary>
    IEffectHandle? OneShot(string effect, Vector3 world);

    /// <summary>
    /// Moves an emitter every frame to <paramref name="where"/> of the renderer's time while it emits.
    /// </summary>
    void Follow(IEffectHandle? e, Func<double, Vector3> where);

    /// <summary>
    /// The owner lets go of an emitter (<c>Particles::Stop</c> S 00696400): immediate, no particle is born any more; otherwise
    /// only an effect with <c>maxLoops &gt; 0</c> runs out.
    /// </summary>
    void Stop(IEffectHandle? e, bool immediate);

    /// <summary>
    /// Plays an effect movie on an owner (<c>EffectList::AddEffect</c> S 006c6ac0), each keyframe placed by
    /// <paramref name="place"/> of its link; null when the movie is unknown or no map is shown.
    /// </summary>
    IMovieHandle? Play(string? movie, Node3D? owner, Func<string?, Transform3D> place, double? startTime = null);

    /// <summary>
    /// Stops a movie and drops it (<c>EffectList::StopAndClear</c> S 006c68a0).
    /// </summary>
    void StopMovie(IMovieHandle? play);
}
