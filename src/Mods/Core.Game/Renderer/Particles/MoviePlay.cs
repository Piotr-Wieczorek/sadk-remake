using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One effect movie playing on an owner (<c>ai::render::EffectList</c>, one <c>S2CG::EffectMovieElement</c> 0x4c per keyframe;
/// sadk-resurrected docs/sim/particles.md §3.13): made by <see cref="ParticleLayer.Play"/>, advanced by the layer every frame,
/// done when every keyframe has left it. Each keyframe's particle effect starts at the moment its keyframe starts, at the
/// link's transform of that moment (<c>EffectMovieElement::Start</c> S 006c6bc0 places it once; the emitter does not follow
/// the bone afterwards [inferred: no later write of its position was found]). Sounds are the audio layer's
/// (sadk-resurrected docs/sim/audio.md) and are not played here.
/// </summary>
public sealed class MoviePlay
{
    internal MoviePlay(EffectMovie movie, Node3D? owner, Func<string?, Vector3> place, double startTime)
    {
        Movie = movie;
        Owner = owner;
        Place = place;
        StartTime = startTime;
        States = new MovieFxState[movie.Keyframes.Count];
        Emitters = new EffectEmitter?[movie.Keyframes.Count];
        Present = new bool[movie.Keyframes.Count];
        Array.Fill(Present, true);
    }

    public EffectMovie Movie { get; }

    /// <summary>
    /// The node the effects are placed under (they hide and go with it); null: world space under the layer's node.
    /// </summary>
    public Node3D? Owner { get; }

    /// <summary>
    /// The presentation time the movie's timeline starts at (back-dated for a sacrifice already running,
    /// <see cref="EffectMovieTiming.StartTime"/>).
    /// </summary>
    public double StartTime { get; }

    /// <summary>
    /// Each keyframe's state.
    /// </summary>
    public MovieFxState[] States { get; }

    /// <summary>
    /// Each keyframe's emitter while it has one.
    /// </summary>
    public EffectEmitter?[] Emitters { get; }

    /// <summary>
    /// Whether a keyframe is still in the list (a stopped one leaves it one frame later).
    /// </summary>
    internal bool[] Present { get; }

    /// <summary>
    /// The link's position in the owner's space (or the world's without an owner) at this moment.
    /// </summary>
    internal Func<string?, Vector3> Place { get; }

    /// <summary>
    /// Every keyframe has left the list (<c>EffectList</c> count 0): the owner drops the list.
    /// </summary>
    public bool Done => !Present.Any(p => p);
}
