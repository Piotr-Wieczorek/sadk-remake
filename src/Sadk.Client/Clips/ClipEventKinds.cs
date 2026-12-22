using Core.Game.Rendering.Audio;
using Core.Game.Rendering.Particles;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Clips;

/// <summary>
/// The kinds of the timed events of a playing clip by the name of their element (docs/remake/renderer.md §16.1,
/// docs/remake/mod-api.md M12): the original's <c>EffectScriptMgr::LoadAnimEvents</c> S 006867d0 knows <c>Sound</c>,
/// <c>Particle</c> and <c>Item</c>; the base game's entries are the first two, and a mod adds a kind of its own by the element
/// name its clips use, or replaces one by its name. An event whose element has no entry is left out and reported once by the
/// layer that plays the clip. Characters and buildings make their clips' events through it (<see cref="ClipEventRunner"/>).
/// <code><![CDATA[
/// sealed class Flash : ClipEventKind
/// {
///     public override ClipEvent? Make(ClipEventContext context, AnimationEvent e, IClipPlaces places, long owner, int slot) =>
///         new FlashEvent(e.Start, e.Duration, e.Attributes.GetValueOrDefault("colour"), places, owner, slot);
/// }
/// ctx.Register(ClipEventKinds.Registry, "Flash", new Flash());
/// ]]></code>
/// [TODO] S 006b0800, S 006b0840, S 006b0a50: the original's <c>Item</c> event (a visual item of the named type that
/// follows the event's place and never ends by itself); no clip of the shipped data has one (animation-models.md §3.12),
/// so the base game registers no kind for it and such an event is reported.
/// </summary>
[ModApi(Since = "0.4")]
public static class ClipEventKinds
{
    /// <summary>
    /// The clip event kinds by element name.
    /// </summary>
    public static readonly RegistryKey<ClipEventKind> Registry = new("core.game.clipEventKinds", RegistryTie.Registration);

    /// <summary>The sound event (<c>SoundEvent</c>, <see cref="CoreGameSoundEvent"/>).</summary>
    public const string Sound = "Sound";

    /// <summary>The particle event (<c>ParticleEvent</c>, <see cref="CoreGameParticleEvent"/>).</summary>
    public const string Particle = "Particle";

    /// <summary>
    /// Registers the base game's two kinds (core.game's client entry point does).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(Registry, Sound, new CoreGameSoundEvent(), 100);
        to.Register(Registry, Particle, new CoreGameParticleEvent(), 200);
    }
}

/// <summary>
/// One kind of clip event (<see cref="ClipEventKinds"/>): it makes the event of a descriptor of its element's name.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class ClipEventKind
{
    /// <summary>
    /// Whether a descriptor makes an event here, asked before its place is looked up (false: the service it needs is missing,
    /// the descriptor names nothing). True by default.
    /// </summary>
    public virtual bool Makes(ClipEventContext context, AnimationEvent e) => true;

    /// <summary>
    /// The event of a descriptor; null for none. It is placed by asking <paramref name="places"/> for
    /// <paramref name="owner"/>'s <paramref name="slot"/> (<see cref="IClipPlaces.PlaceOf"/>: its slot bone's place now; null
    /// once the model is gone), so an event keeps the three and needs no function of its own.
    /// </summary>
    /// <param name="context">what the event is made with</param>
    /// <param name="e">the descriptor</param>
    /// <param name="places">the places of the layer's models</param>
    /// <param name="owner">the event's model among them</param>
    /// <param name="slot">its slot's key (<see cref="IClipPlaces.SlotOf"/> of the descriptor's <c>slot</c>)</param>
    public abstract ClipEvent? Make(ClipEventContext context, AnimationEvent e, IClipPlaces places, long owner, int slot);
}

/// <summary>
/// What a clip's events are made with: the kinds of the scope (<see cref="ClipEventKinds"/>), the renderer's sounds and
/// particles (each null where the renderer has none), its services for a kind of a mod's, and where the layer reports what is
/// missing. A layer keeps one for the map it shows.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ClipEventContext
{
    readonly Registry<ClipEventKind> kinds;
    readonly Action<string>? report;
    readonly HashSet<string> reported = new(StringComparer.Ordinal);

    /// <param name="sounds">the world's sounds, or null</param>
    /// <param name="particles">the renderer's particles, or null</param>
    /// <param name="services">the renderer's services, or null</param>
    /// <param name="report">where a missing kind is reported (once per name), or null</param>
    /// <param name="kinds">the kinds; null: the current scope's</param>
    public ClipEventContext(WorldSounds? sounds, IParticles? particles, RenderServices? services = null, Action<string>? report = null,
        Registry<ClipEventKind>? kinds = null)
    {
        Sounds = sounds;
        Particles = particles;
        Services = services;
        this.report = report;
        this.kinds = kinds ?? ClipEventKinds.Registry.Current;
    }

    /// <summary>The world's sounds, or null.</summary>
    public WorldSounds? Sounds { get; }

    /// <summary>The renderer's particles, or null.</summary>
    public IParticles? Particles { get; }

    /// <summary>The renderer's services, or null.</summary>
    public RenderServices? Services { get; }

    /// <summary>
    /// Reports a line once (a kind's own diagnostics: a name its descriptor gives that is not found).
    /// </summary>
    public void Report(string line)
    {
        if (reported.Add(line)) report?.Invoke(line);
    }

    /// <summary>
    /// The kind of an element name, or null (reported once).
    /// </summary>
    public ClipEventKind? KindOf(string name)
    {
        if (kinds.TryGet(name, out var kind)) return kind;
        Report($"clip event <{name}>: no clip event kind of that name (core.game.clipEventKinds): the event is left out");
        return null;
    }
}

/// <summary>
/// The base game's <c>&lt;Sound start duration name slot&gt;</c> (<c>SoundEvent</c>, audio.md §3.9): a
/// <see cref="ClipSoundEvent"/> of the named sound at the event's place, while the renderer has sounds.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class CoreGameSoundEvent : ClipEventKind
{
    public override bool Makes(ClipEventContext context, AnimationEvent e) => context.Sounds is not null;

    public override ClipEvent? Make(ClipEventContext context, AnimationEvent e, IClipPlaces places, long owner, int slot) =>
        context.Sounds is { } sounds
            ? new ClipSoundEvent(sounds, e.Start, e.Duration, sounds.IdOf(e.Name), places, owner, slot)
            : null;
}

/// <summary>
/// The base game's <c>&lt;Particle start duration name slot offset&gt;</c> (<c>ParticleEvent</c>, particles.md §3.13): a
/// <see cref="ClipParticleEvent"/> of the named effect, while the renderer has particles and the event names one.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class CoreGameParticleEvent : ClipEventKind
{
    public override bool Makes(ClipEventContext context, AnimationEvent e) => context.Particles is not null && e.Name.Length > 0;

    public override ClipEvent? Make(ClipEventContext context, AnimationEvent e, IClipPlaces places, long owner, int slot) =>
        context.Particles is { } particles && e.Name.Length > 0 ? new ClipParticleEvent(particles, e, places, owner, slot) : null;
}
