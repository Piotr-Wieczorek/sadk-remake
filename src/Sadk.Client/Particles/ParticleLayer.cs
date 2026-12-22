using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// core.game's particle layer (docs/remake/renderer.md §16; sadk-resurrected docs/sim/particles.md): it starts effects for
/// their owners (the building layer's fires, demolitions and work clips, the characters' animation events, the scene's
/// one-shots), keeps them within the budget of the detail setting, and frees an emitter once its owner let it go
/// (<see cref="Stop"/>) and nothing of it shows any more (<c>ParticleManager::CullAndSortEmitters</c> S 004e0660 deletes only
/// emitters an owner let go, when they show no particle; particles.md §3.8). An emitter its owner still holds is never
/// freed: paused or run out, it is parked (<see cref="EffectEmitter.Parked"/>) until it emits again, so the owner's handle
/// stays valid. An emitter lives under its owner's node when it has one (it moves and hides with it, and goes with it),
/// else under the layer's <c>Particles</c> node.
/// <code><![CDATA[
/// var fire = particles.Start("BuildingFire", buildingNode, firePoint);   // an owned, endless effect
/// particles.Stop(fire, immediate: true);                                // fades out and frees itself
/// particles.OneShot("DemolitionDust", worldPos);                        // runs out on its own
/// ]]></code>
/// </summary>
public sealed class ParticleLayer : IMapLayer, IParticles
{
    readonly List<EffectEmitter> live = new();
    readonly List<MoviePlay> movies = new();
    readonly List<(EffectEmitter Emitter, Func<double, Vector3> Where)> followers = new();
    readonly EmitterBudget budget = new();
    MapRenderer? renderer;
    // the shown renderer's clock (WorldRenderer.Clock): the emitters' and movies' times
    IPresentationClock clock = new PresentationClock();
    ParticleEffects? effects;
    ParticleDetail detail = ParticleDetail.Faithful;
    uint seeds;
    int started;

    public string Name => "core.game.particles";

    /// <summary>
    /// The node of the emitters without an owner node, under the renderer's pausable <see cref="WorldRenderer.Animated"/>.
    /// </summary>
    public Node3D? Root { get; private set; }

    /// <summary>
    /// The effects of the mod set, once a map is shown.
    /// </summary>
    public ParticleEffects? Effects => effects;

    /// <summary>
    /// The live emitters.
    /// </summary>
    public IReadOnlyList<EffectEmitter> Emitters => live;

    /// <summary>
    /// The caps in force and what they refused.
    /// </summary>
    public EmitterBudget Budget => budget;

    /// <summary>
    /// The detail effects start with: the setting <c>&lt;Particles detail&gt;</c> when a map is shown and whenever it changes.
    /// </summary>
    public ParticleDetail Detail
    {
        get => detail;
        set
        {
            detail = value;
            var (_, perEffect, particles) = effects?.Looks.Budget(value) ?? (0, 0, 0);
            budget.EmittersPerEffect = perEffect;
            budget.Particles = particles;
            // off hides what runs; the owners' next starts are refused until it is on again
            foreach (var e in live) e.Visible = value != ParticleDetail.Off && !e.Parked;
        }
    }

    /// <summary>
    /// The movies' keyframe sounds (<c>EffectMovieElement::Start</c> S 006c6bc0); the shown map's mod set through the run's audio
    /// unless set before.
    /// </summary>
    public Audio.WorldSounds? Sounds { get; set; }

    bool ownSounds;

    public void ProvideServices(RenderServices services) => services.Provide<IParticles>(this);

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        clock = renderer.Clock;
        if (Sounds is null)
        {
            Sounds = Audio.WorldSounds.Of(renderer.Context);
            ownSounds = true;
        }
        effects = renderer.Context.Shared(() => new ParticleEffects(renderer.Context));
        Root = new Node3D { Name = "Particles" };
        renderer.Animated.AddChild(Root);
        Detail = renderer.Settings.Particles;
    }

    public void Clear()
    {
        foreach (var m in movies.ToList()) StopMovie(m);
        movies.Clear();
        if (ownSounds)
        {
            Sounds = null;
            ownSounds = false;
        }
        followers.Clear();
        foreach (var e in live.ToList()) Free(e);
        live.Clear();
        if (Root is not null)
        {
            Root.GetParent()?.RemoveChild(Root);
            Root.QueueFree();
            Root = null;
        }
        renderer = null;
    }

    public void ApplySettings()
    {
        if (renderer is not null && renderer.Settings.Particles != detail) Detail = renderer.Settings.Particles;
    }

    /// <summary>
    /// Every frame: an emitter whose particles are all done goes when its owner let it go (a stopped fire, a finished
    /// one-shot) and is parked while its owner holds it (a paused speed effect, a carrier's boat at rest); a parked one whose
    /// owner made it emit again is shown when the budget has room (<see cref="EmitterLife.Next"/>).
    /// </summary>
    public void Frame(double delta)
    {
        double now = clock.Game;
        for (int i = movies.Count - 1; i >= 0; i--)
        {
            var m = movies[i];
            if (m.Owner is { } o && !GodotObject.IsInstanceValid(o))
            {
                StopMovie(m);                                   // its owner went: let go, and off the list already
                continue;
            }
            Advance(m, now);
            if (m.Follows) FollowLinks(m);
            if (m.Done) movies.RemoveAt(i);
        }
        for (int i = followers.Count - 1; i >= 0; i--)
        {
            var (e, where) = followers[i];
            if (!GodotObject.IsInstanceValid(e) || !e.Emits) followers.RemoveAt(i);
            else e.Position = where(now);
        }
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var e = live[i];
            switch (EmitterLife.Next(e.Attached, e.Parked, now >= e.EndsAt))
            {
                case EmitterFate.Free:
                    Free(e);
                    break;
                case EmitterFate.Park:
                    e.Parked = true;
                    e.Visible = false;
                    budget.Release(e.Effect, e.Drawn);
                    break;
                case EmitterFate.Wake:
                    if (!budget.TryTake(e.Effect, e.Drawn, counted: false)) break;
                    e.Parked = false;
                    e.Visible = detail != ParticleDetail.Off;
                    break;
            }
        }
    }

    /// <summary>
    /// Starts an effect (<c>Particles::StartByName</c> S 00696620 with <c>active</c> and <c>emitting</c> set): under
    /// <paramref name="owner"/> at <paramref name="position"/> in the owner's space, or without an owner at the world
    /// position, with the identity rotation in world space (the quaternion S 008828d4 the building's fires
    /// <c>UpdateFireEffects</c> S 006abbb0, its buffs <c>Building::Update</c> S 006abcf0 and the one-shots pass), whatever the
    /// owner's turn. Null when the effect is unknown, the detail is off or the budget is full (counted).
    /// <paramref name="startedAt"/> is the presentation time the particles' timeline starts at (now by default; an animation
    /// event starts its effect at the event's scheduled time).
    /// </summary>
    public EffectEmitter? Start(string effect, Node3D? owner, Vector3 position, double? startedAt = null)
    {
        var turn = Basis.Identity;
        if (owner is not null && GodotObject.IsInstanceValid(owner))
            turn = EffectEmitter.RotationOf(owner.IsInsideTree() ? owner.GlobalBasis : owner.Basis).Inverse();
        return Start(effect, owner, new Transform3D(turn, position), startedAt);
    }

    /// <summary>
    /// Starts an effect placed and turned by <paramref name="at"/> in the owner's space (the world's without an owner): its
    /// origin is the emitter's position and its rotation, without scale, turns the particles' start offsets and velocities
    /// (<c>Particles::StartByName</c> S 00696620 with a position and a quaternion; <c>R(q)</c> of particles.md §3.3). An effect
    /// movie's keyframe (<c>EffectMovieElement::Start</c> S 006c6bc0) and an animation's particle event
    /// (<c>ParticleEvent::Start</c> S 006b05e0) start this way.
    /// </summary>
    public EffectEmitter? Start(string effect, Node3D? owner, Transform3D at, double? startedAt = null)
    {
        if (Root is null || effects is null || detail == ParticleDetail.Off) return null;
        if (effects.Get(effect) is not { } fx || effects.ProcessShader is not { } shader) return null;
        var (share, _, _) = effects.Looks.Budget(detail);
        var setup = EmitterSetup.For(fx.Definition, share);
        if (!budget.TryTake(fx.Name, setup.Amount)) return null;
        double now = clock.Game;
        var e = new EffectEmitter { Name = $"{fx.Name} {++started}" };
        e.Configure(fx, setup, shader, NextSeed(), startedAt ?? now);
        if (setup.Lasts is { } lasts) e.EndsAt = e.StartedAt + lasts;
        e.Attached = true;
        e.TurnTo(at);
        e.Gone = Forget;
        live.Add(e);
        (owner ?? Root).AddChild(e);
        return e;
    }

    /// <summary>
    /// A one-shot at a world position that its owner lets go at once (<c>StartByName</c> then <c>Stop(false)</c>, as the
    /// demolition S 006ab840 and the scene's one-shots do): it runs out by itself when its effect has <c>maxLoops &gt; 0</c>;
    /// an endless effect started this way stops emitting at once instead of burning on (the original keeps it).
    /// </summary>
    public EffectEmitter? OneShot(string effect, Vector3 world)
    {
        var e = Start(effect, null, world);
        if (e is not null) Stop(e, immediate: e.Setup?.Lasts is null);
        return e;
    }

    /// <summary>
    /// Moves an emitter every frame to <paramref name="where"/> of the presentation time while it emits
    /// (<c>Particles::SetEmitterPositionAndColor</c> S 00696450 from its owner's update: a flying projectile's trail).
    /// </summary>
    public void Follow(EffectEmitter? e, Func<double, Vector3> where)
    {
        if (e is null) return;
        e.Position = where(clock.Game);
        followers.Add((e, where));
    }

    /// <summary>
    /// The movies playing.
    /// </summary>
    public IReadOnlyList<MoviePlay> Movies => movies;

    /// <summary>
    /// Plays an effect movie on an owner (<c>EffectList::AddEffect</c> S 006c6ac0 with the owner's model and matrix): its
    /// keyframes start and stop by the time since <paramref name="startTime"/> (<see cref="EffectMovieTiming"/>), each placed and
    /// turned by <paramref name="place"/> of its link, under <paramref name="owner"/> (or in world space without one). Null when the movie
    /// is unknown (an exact name, <c>FindEffectMovieByName</c> S 006858b0) or has no keyframes, or no map is shown. The first
    /// frame runs at once (<c>SacrificeBuilding::StartEffect</c> S 006ace00 updates the new list in the same call).
    /// </summary>
    public MoviePlay? Play(string? movie, Node3D? owner, Func<string?, Transform3D> place, double? startTime = null)
    {
        if (Root is null || effects?.Movies.Get(movie) is not { } m) return null;
        var play = new MoviePlay(m, owner, place, startTime ?? clock.Game);
        movies.Add(play);
        Advance(play, clock.Game);
        return play;
    }

    /// <summary>
    /// Stops a movie and drops it (<c>EffectList::StopAndClear</c> S 006c68a0, then its deletion): every keyframe's effect is
    /// let go (<c>Particles::Stop(false)</c>) and its handle destroyed (<c>Particles::dtor</c> S 00696570 stops the emitting), so an
    /// endless effect stops being born at once and its particles in flight finish, and an effect with <c>maxLoops &gt; 0</c> runs
    /// out its loops.
    /// </summary>
    public void StopMovie(MoviePlay? play)
    {
        if (play is null) return;
        for (int i = 0; i < play.States.Length; i++)
        {
            Release(play.Emitters[i]);
            play.Emitters[i] = null;
            StopSound(play, i);
            play.States[i] = MovieFxState.Stopped;
            play.Present[i] = false;
        }
        movies.Remove(play);
    }

    // EffectMovieElement::Start S 006c6bc0: the keyframe's sound (FindSoundIdByName) at the element's world position, the element
    // its source
    void StartSound(MoviePlay play, int i, EffectMovieFx fx)
    {
        if (fx.Sound is not { Length: > 0 } name || Sounds is not { } sounds) return;
        var source = new MovieSound(play, fx.Link, sounds.IdOf(name));
        play.Sounds[i] = source;
        sounds.Play(source.Sound, source.SoundPosition, source);
    }

    // EffectMovieElement::Stop S 006c6790: with a sound, the element stops being a source (its looping sound stops, a one-shot
    // plays on where it was)
    void StopSound(MoviePlay play, int i)
    {
        if (play.Sounds[i] is not { } source) return;
        play.Sounds[i] = null;
        if (source.Sound != -1) Sounds?.RemoveSource(source);
    }

    // EffectList::Update S 006c6d20: every keyframe, last to first
    void Advance(MoviePlay play, double now)
    {
        float elapsed = (float)(now - play.StartTime);
        for (int i = play.States.Length - 1; i >= 0; i--)
        {
            if (!play.Present[i]) continue;
            var fx = play.Movie.Keyframes[i];
            switch (EffectMovieTiming.Step(fx, play.States[i], elapsed))
            {
                case MovieFxStep.Start:
                    // particles at the link's position and rotation of now (GetWorldRotationAndPosition S 006c6a60), with the
                    // start time now (S 006c6bc0 passes *now)
                    if (fx.Particles is { } name)
                    {
                        var owner = play.Owner is { } o && GodotObject.IsInstanceValid(o) ? o : null;
                        play.Emitters[i] = Start(name, owner, play.Place(fx.Link), now);
                    }
                    StartSound(play, i, fx);
                    play.States[i] = MovieFxState.Running;
                    break;
                case MovieFxStep.Stop:
                    // Particles::Stop(false): an effect with maxLoops > 0 is let go to run out; an endless one stays until the
                    // element is deleted in the next update; the element's sound source goes
                    Stop(play.Emitters[i], immediate: false);
                    StopSound(play, i);
                    play.States[i] = MovieFxState.Stopped;
                    break;
                case MovieFxStep.Remove:
                    Release(play.Emitters[i]);
                    play.Emitters[i] = null;
                    play.Present[i] = false;
                    break;
            }
        }
    }

    // EffectList::UpdateEmitterTransforms S 006c6da0 (a character's or a ship's movie): every element's emitter that is still
    // attached to it (a running one, or a stopped endless one, which Stop(false) does not let go) moves to its link now and
    // turns to its rotation (SetEmitterPositionAndColor S 00696450: SetPosition, SetRotation)
    static void FollowLinks(MoviePlay play)
    {
        for (int i = play.States.Length - 1; i >= 0; i--)
        {
            if (!play.Present[i] || play.Emitters[i] is not { } e || !GodotObject.IsInstanceValid(e) || !e.Attached) continue;
            e.TurnTo(play.Place(play.Movie.Keyframes[i].Link));
        }
    }

    // the owner handle goes (Particles::Stop(false) then Particles::dtor S 00696570, which stops what is still attached as
    // Stop(true) does): an effect with maxLoops > 0 runs out by itself, an endless one stops emitting; both are let go
    void Release(EffectEmitter? e)
    {
        if (e is not null && GodotObject.IsInstanceValid(e)) Stop(e, immediate: e.Setup?.Lasts is null);
    }

    /// <summary>
    /// The owner lets go of an emitter (<c>Particles::Stop</c> S 00696400, particles.md §3.8). Immediate: no particle is born
    /// any more, it is let go, those in flight finish, then it is freed. Otherwise only an effect with <c>maxLoops &gt; 0</c> is
    /// let go to run out; an endless one stays with its owner and goes on emitting (its owner stops it at last with
    /// <paramref name="immediate"/>, as the handle's destructor S 00696570 does).
    /// </summary>
    public void Stop(EffectEmitter? e, bool immediate)
    {
        if (e is null || !GodotObject.IsInstanceValid(e)) return;
        if (immediate) e.SetEmitting(false, clock.Game);
        if (immediate || e.Setup?.Lasts is not null) e.Attached = false;
    }

    // the service hands out and takes its emitters and movies as handles
    IEffectHandle? IParticles.Start(string effect, Node3D? owner, Vector3 position, double? startedAt) => Start(effect, owner, position, startedAt);
    IEffectHandle? IParticles.Start(string effect, Node3D? owner, Transform3D at, double? startedAt) => Start(effect, owner, at, startedAt);
    IEffectHandle? IParticles.OneShot(string effect, Vector3 world) => OneShot(effect, world);
    void IParticles.Follow(IEffectHandle? e, Func<double, Vector3> where) => Follow(e as EffectEmitter, where);
    void IParticles.Stop(IEffectHandle? e, bool immediate) => Stop(e as EffectEmitter, immediate);
    IMovieHandle? IParticles.Play(string? movie, Node3D? owner, Func<string?, Transform3D> place, double? startTime) => Play(movie, owner, place, startTime);
    void IParticles.StopMovie(IMovieHandle? play) => StopMovie(play as MoviePlay);

    /// <summary>
    /// Takes an emitter away at once (<c>ParticleManager::RemoveEmitter</c> S 004dfd40: its owner went).
    /// </summary>
    public void Remove(EffectEmitter? e)
    {
        if (e is not null && GodotObject.IsInstanceValid(e)) Free(e);
    }

    void Free(EffectEmitter e)
    {
        if (GodotObject.IsInstanceValid(e))
        {
            e.GetParent()?.RemoveChild(e);           // leaves the tree: Forget
            e.QueueFree();
        }
        else Forget(e);
    }

    void Forget(EffectEmitter e)
    {
        if (!live.Remove(e)) return;
        if (!e.Parked) budget.Release(e.Effect, e.Drawn);       // a parked one gave its room back when it was parked
    }

    // a different stream per emitter (the original reseeds with the start position, particles.md §3.4)
    uint NextSeed() => unchecked(++seeds * 0x9e3779b9u);

    public void Report(List<string> lines)
    {
        if (effects is null) return;
        int particles = live.Where(e => !e.Parked).Sum(e => e.Drawn), parked = live.Count(e => e.Parked);
        if (movies.Count > 0) lines.Add($"effect movies: {string.Join(", ", movies.GroupBy(m => m.Movie.Name).Select(g => $"{g.Key} {g.Count()}"))}");
        lines.Add($"particles: {live.Count} emitters with {particles} particles, {parked} parked ({detail}; {started} started, {budget.Refused} refused by the caps "
                  + $"{budget.EmittersPerEffect} per effect / {budget.Particles} in all); {effects.Names.Count()} effect files");
        foreach (var g in live.GroupBy(e => e.Effect).OrderBy(g => g.Key, StringComparer.Ordinal))
            lines.Add($"  {g.Key}: {g.Count()} emitters, {g.Where(e => !e.Parked).Sum(e => e.Drawn)} particles, {g.Count(e => e.Parked)} parked");
        foreach (var l in effects.Log) lines.Add("  " + l);
    }
}
