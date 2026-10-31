using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// One effect movie playing on an owner (<c>ai::render::EffectList</c>, one <c>S2CG::EffectMovieElement</c> 0x4c per keyframe;
/// sadk-resurrected docs/sim/particles.md §3.13): made by <see cref="ParticleLayer.Play"/>, advanced by the layer every frame,
/// done when every keyframe has left it. Each keyframe's particle effect starts at the moment its keyframe starts, at the
/// link's transform of that moment: its position and its rotation (<c>EffectMovieElement::Start</c> S 006c6bc0 with
/// <c>GetWorldRotationAndPosition</c> S 006c6a60: the world matrix is the link bone's node matrix times the owner's matrix,
/// or the owner's alone without a link (<c>EffectMovieElement::ctor</c> S 006c69a0), its quaternion
/// (<c>Quaternion::FromMatrix44</c> S 006e8350) turns the emitter, <c>Particles::StartByName</c> S 00696620). Whether it follows
/// the link afterwards depends on the owner [known]: <c>EffectList::UpdateEmitterTransforms</c> S 006c6da0 moves every
/// element's emitter to <c>attach × local</c> again, position and rotation (<c>Particles::SetEmitterPositionAndColor</c>
/// S 00696450: <c>ParticleEmitter::SetPosition</c> and <c>SetRotation</c>), and only <c>CCharacter::Update</c> S 00690bd0
/// (every frame) and <c>Ship::UpdateVisuals</c> S 006a5cc0 call it; the building owners (<c>Building::Update</c> S 006abcf0,
/// the sacrifice building's S 006acd90 / S 006ace00) only run <c>EffectList::Update</c> S 006c6d20, so there the effect stays
/// where it started. A play without an owner node is a character's or a ship's, placed in world space by
/// <see cref="Place"/>: it follows (<see cref="Follows"/>). A keyframe's sound starts with it at the element's world position
/// and follows it (the element is the sound's source, <c>EffectMovieElement::GetSoundPositionAndVelocity</c> S 006c6910)
/// until the keyframe stops (<c>EffectMovieElement::Stop</c> S 006c6790: <c>RemoveSource</c>).
/// <para>
/// The emitter takes the link's rotation without its scale (<see cref="EffectEmitter.TurnTo"/>). [inferred] For a scaled
/// matrix the original's quaternion is not a unit one (<c>D3DXQuaternionRotationMatrix</c>, a D3DX import whose code is not
/// in the binary), and <c>Quaternion::RotateVec3</c> S 004f3620 (<c>q · v · q*</c>) then also scales the particles' start
/// offsets and velocities; presentation only.
/// </para>
/// </summary>
public sealed class MoviePlay : IMovieHandle
{
    internal MoviePlay(EffectMovie movie, Node3D? owner, Func<string?, Transform3D> place, double startTime)
    {
        Movie = movie;
        Owner = owner;
        Place = place;
        StartTime = startTime;
        States = new MovieFxState[movie.Keyframes.Count];
        Emitters = new EffectEmitter?[movie.Keyframes.Count];
        Sounds = new MovieSound?[movie.Keyframes.Count];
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
    /// The link's transform (position and rotation) in the owner's space (or the world's without an owner) at this moment.
    /// </summary>
    internal Func<string?, Transform3D> Place { get; }

    /// <summary>
    /// Whether the running emitters follow the link every frame (S 006c6da0): a play without an owner node (a character's or
    /// a ship's); a building's stays where it started.
    /// </summary>
    public bool Follows => Owner is null;

    /// <summary>
    /// Every keyframe has left the list (<c>EffectList</c> count 0): the owner drops the list.
    /// </summary>
    public bool Done => !Present.Any(p => p);

    /// <summary>
    /// Each keyframe's sound source while its element plays one.
    /// </summary>
    public MovieSound?[] Sounds { get; }
}

/// <summary>
/// The sound of a movie keyframe (<c>EffectMovieElement +0x44</c> sound id): its element's world position is the sound's
/// (<c>GetWorldPosition</c>, the owner's transform with the link's), the last one kept once the owner is gone.
/// </summary>
public sealed class MovieSound : Sadk.Presentation.Audio.ISoundSource
{
    readonly MoviePlay play;
    readonly string? link;
    Vector3 last;

    internal MovieSound(MoviePlay play, string? link, int sound)
    {
        this.play = play;
        this.link = link;
        Sound = sound;
        last = Where() ?? Vector3.Zero;
    }

    /// <summary>
    /// The record id (<c>FindSoundIdByName</c> of the keyframe's <c>sound</c>), −1 when no sound has that name.
    /// </summary>
    public int Sound { get; }

    public Vector3 SoundPosition
    {
        get
        {
            if (Where() is { } p) last = p;
            return last;
        }
    }

    Vector3? Where()
    {
        if (play.Owner is not { } owner) return play.Place(link).Origin;
        if (!GodotObject.IsInstanceValid(owner) || !owner.IsInsideTree()) return null;
        return owner.GlobalTransform * play.Place(link).Origin;
    }
}
