using Godot;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// core.game's particle layer (docs/remake/renderer.md §16; sadk-resurrected docs/sim/particles.md): it starts effects for
/// their owners (the building layer's fires, demolitions and work clips, the characters' animation events, the scene's
/// one-shots), keeps them within the budget of the detail setting, and frees each emitter once nothing of it shows any more
/// (<c>ParticleManager::CullAndSortEmitters</c> S 004e0660 deletes emitters an owner let go when they show no particle).
/// An emitter lives under its owner's node when it has one (it moves and hides with it, and goes with it), else under
/// the layer's <c>Particles</c> node.
/// <code><![CDATA[
/// var fire = particles.Start("BuildingFire", buildingNode, firePoint);   // an owned, endless effect
/// particles.Stop(fire, immediate: true);                                // fades out and frees itself
/// particles.OneShot("DemolitionDust", worldPos);                        // runs out on its own
/// ]]></code>
/// </summary>
public sealed class ParticleLayer : IMapLayer
{
    readonly List<EffectEmitter> live = new();
    readonly EmitterBudget budget = new();
    MapRenderer? renderer;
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
            foreach (var e in live) e.Visible = value != ParticleDetail.Off;
        }
    }

    public void Show(MapRenderer renderer, MapData map)
    {
        this.renderer = renderer;
        effects = renderer.Context.Shared(() => new ParticleEffects(renderer.Context));
        Root = new Node3D { Name = "Particles" };
        renderer.Animated.AddChild(Root);
        Detail = renderer.Settings.Particles;
    }

    public void Clear()
    {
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
    /// Every frame: the emitters whose particles are all done go (an owner's stopped fire, a finished one-shot).
    /// </summary>
    public void Frame(double delta)
    {
        double now = PresentationClock.Current.Game;
        for (int i = live.Count - 1; i >= 0; i--)
            if (now >= live[i].EndsAt) Free(live[i]);
    }

    /// <summary>
    /// Starts an effect (<c>Particles::StartByName</c> S 00696620 with <c>active</c> and <c>emitting</c> set): under
    /// <paramref name="owner"/> at <paramref name="position"/> in the owner's space, or without an owner at the world
    /// position. Null when the effect is unknown, the detail is off or the budget is full (counted).
    /// <paramref name="startedAt"/> is the presentation time the particles' timeline starts at (now by default; an animation
    /// event starts its effect at the event's scheduled time).
    /// </summary>
    public EffectEmitter? Start(string effect, Node3D? owner, Vector3 position, double? startedAt = null)
    {
        if (Root is null || effects is null || detail == ParticleDetail.Off) return null;
        if (effects.Get(effect) is not { } fx || effects.ProcessShader is not { } shader) return null;
        var (share, _, _) = effects.Looks.Budget(detail);
        var setup = EmitterSetup.For(fx.Definition, share);
        if (!budget.TryTake(fx.Name, setup.Amount)) return null;
        double now = PresentationClock.Current.Game;
        var e = new EffectEmitter { Name = $"{fx.Name} {++started}" };
        e.Configure(fx, setup, shader, NextSeed(), startedAt ?? now);
        if (setup.Lasts is { } lasts) e.EndsAt = e.StartedAt + lasts;
        e.Position = position;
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
        if (e is not null && e.Setup?.Lasts is null) Stop(e, immediate: true);
        return e;
    }

    /// <summary>
    /// The owner lets go of an emitter (<c>Particles::Stop</c> S 00696400). Immediate: no particle is born any more, those in
    /// flight finish, then it is freed. Otherwise only an effect with <c>maxLoops &gt; 0</c> is let go to run out; an endless one
    /// stays with its owner and goes on emitting.
    /// </summary>
    public void Stop(EffectEmitter? e, bool immediate)
    {
        if (e is null || !GodotObject.IsInstanceValid(e)) return;
        if (immediate) e.SetEmitting(false, PresentationClock.Current.Game);
    }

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
        budget.Release(e.Effect, e.Drawn);
    }

    // a different stream per emitter (the original reseeds with the start position, particles.md §3.4)
    uint NextSeed() => unchecked(++seeds * 0x9e3779b9u);

    public void Report(List<string> lines)
    {
        if (effects is null) return;
        int particles = live.Sum(e => e.Drawn);
        lines.Add($"particles: {live.Count} emitters with {particles} particles ({detail}; {started} started, {budget.Refused} refused by the caps "
                  + $"{budget.EmittersPerEffect} per effect / {budget.Particles} in all); {effects.Names.Count()} effect files");
        foreach (var g in live.GroupBy(e => e.Effect).OrderBy(g => g.Key, StringComparer.Ordinal))
            lines.Add($"  {g.Key}: {g.Count()} emitters, {g.Sum(e => e.Drawn)} particles");
        foreach (var l in effects.Log) lines.Add("  " + l);
    }
}
