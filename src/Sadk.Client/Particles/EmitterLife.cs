namespace Core.Game.Rendering.Particles;

/// <summary>
/// What the particle layer does with an emitter in a frame (<see cref="EmitterLife.Next"/>).
/// </summary>
public enum EmitterFate
{
    /// <summary>Nothing changes.</summary>
    Keep,

    /// <summary>Its owner let it go and nothing of it shows any more: it is freed.</summary>
    Free,

    /// <summary>Its owner holds it and nothing of it shows: hidden and outside the budget until it emits again.</summary>
    Park,

    /// <summary>A parked emitter its owner made emit again: shown when the budget has room.</summary>
    Wake,
}

/// <summary>
/// The life of an emitter after its start (<c>ParticleManager::CullAndSortEmitters</c> S 004e0660 and
/// <c>Particles::Stop</c> S 00696400, sadk-resurrected docs/sim/particles.md §3.8): the manager deletes only an emitter its
/// owner let go (<c>autoDelete</c> 0 or 1), once it shows no particle; one its owner holds (<c>autoDelete</c> -1) stays
/// however long it pauses (<c>SetEmitterLooping</c>) or has run out, so the owner's handle is always valid. The remake parks
/// a held emitter that shows nothing (the original keeps updating it in view, to the same picture), and frees a let-go
/// emitter once its particles are done even if it never showed one again (the original keeps that one for good
/// [inferred from the branches]).
/// </summary>
public static class EmitterLife
{
    /// <summary>
    /// The fate of an emitter this frame: <paramref name="attached"/> its owner holds it, <paramref name="parked"/> it is
    /// parked, <paramref name="done"/> nothing of it shows any more (its <see cref="EffectEmitter.EndsAt"/> has passed).
    /// </summary>
    public static EmitterFate Next(bool attached, bool parked, bool done) => (attached, parked, done) switch
    {
        (false, _, true) => EmitterFate.Free,
        (true, false, true) => EmitterFate.Park,
        (true, true, false) => EmitterFate.Wake,
        _ => EmitterFate.Keep,
    };
}
