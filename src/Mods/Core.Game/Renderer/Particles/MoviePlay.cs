using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One effect movie playing on an owner (<c>ai::render::EffectList</c>, one <c>S2CG::EffectMovieElement</c> 0x4c per keyframe;
/// sadk-resurrected docs/sim/particles.md §3.13): made by <see cref="ParticleLayer.Play"/>, advanced by the layer every frame,
/// done when every keyframe has left it. Each keyframe's particle effect starts at the moment its keyframe starts, at the
/// link's transform of that moment (<c>EffectMovieElement::Start</c> S 006c6bc0). Whether it follows the link afterwards
/// depends on the owner [known]: <c>EffectList::UpdateEmitterTransforms</c> S 006c6da0 moves every element's emitter to
/// <c>attach × local</c> (<c>Particles::SetEmitterPositionAndColor</c> S 00696450), and only <c>CCharacter::Update</c>
/// S 00690bd0 (every frame) and <c>Ship::UpdateVisuals</c> S 006a5cc0 call it; the building owners
/// (<c>Building::Update</c> S 006abcf0, the sacrifice building's S 006acd90 / S 006ace00) only run <c>EffectList::Update</c>
/// S 006c6d20, so there the effect stays where it started. A play without an owner node is a character's or a ship's, placed
/// in world space by <see cref="Place"/>: it follows (<see cref="Follows"/>). Sounds are the audio layer's
/// (sadk-resurrected docs/sim/audio.md) and are not played here.
/// <para>
/// [TODO] S 006c6da0: the original also turns the emitter to the link's rotation (<c>Quaternion::FromMatrix44</c>); the
/// remake's placing function gives a position only.
/// </para>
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
    /// Whether the running emitters follow the link every frame (S 006c6da0): a play without an owner node (a character's or
    /// a ship's); a building's stays where it started.
    /// </summary>
    public bool Follows => Owner is null;

    /// <summary>
    /// Every keyframe has left the list (<c>EffectList</c> count 0): the owner drops the list.
    /// </summary>
    public bool Done => !Present.Any(p => p);
}
