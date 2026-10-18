using System.Xml.Linq;
using Godot;
using Sadk.Presentation.Audio;

namespace Core.Game.Rendering.Audio;

/// <summary>
/// The world's sound effects as core.game's layers play them (sadk-resurrected <c>docs/sim/audio.md</c> §3.3, §3.9): the fixed
/// sounds of the presentation's triggers, named in the presentation document <see cref="File"/> (a mod replaces or patches it;
/// the original has them as code constants), and the sounds the data names (animation <c>&lt;Sound&gt;</c> events, effect-movie
/// keyframes, a projectile's <c>impactSound</c>) by their <c>sn_setName</c> name. Everything goes through
/// <see cref="IEffectSounds"/> (the run's <see cref="AudioService"/>), whose <c>Play3D</c> applies the original's cut-off and
/// game-speed rule; nothing here tests distance or speed. Presentation only: the simulation never calls it.
/// <code><![CDATA[
/// var sounds = WorldSounds.Of(renderer.Context);
/// sounds.Play(WorldSounds.DoorOpen, building.Position);
/// ]]></code>
/// </summary>
public sealed class WorldSounds
{
    /// <summary>
    /// The presentation document with the triggers' sounds.
    /// </summary>
    public const string File = "audio/world.xml";

    /// <summary>
    /// A door opens (<c>Building::TriggerWorkCycle</c> S 006aa640, 0xe29ef893 in code).
    /// </summary>
    public const string DoorOpen = "doorOpen";

    /// <summary>
    /// A door closes (<c>Building::PlayStateAnimation</c> S 006aa3b0 with state 1, 0x9c700243 in code).
    /// </summary>
    public const string DoorClose = "doorClose";

    /// <summary>
    /// A building's demolition starts (<c>Building::StartDemolition</c> S 006ab840, 0xc5243073 in code).
    /// </summary>
    public const string Collapse = "collapse";

    /// <summary>
    /// A step of a walking settler (<c>CCharacter::UpdateFootstepSound</c> S 006904f0, 0x80d14ee3 in code).
    /// </summary>
    public const string Steps = "steps";

    /// <summary>
    /// A catapult's shot begins (<c>CatapultBuilding::Update</c> S 006d6000, 0x8489cc23 in code).
    /// </summary>
    public const string CatapultShot = "catapultShot";

    /// <summary>
    /// A tree starts falling (<c>TreeInstance::StartFalling</c> S 006dd050, 0x01c27b83 in code).
    /// </summary>
    public const string TreeFall = "treeFall";

    readonly Dictionary<string, string> triggers = new(StringComparer.Ordinal);
    readonly Func<IEffectSounds?> output;

    /// <param name="document">the document <see cref="File"/>; null: no trigger plays</param>
    /// <param name="output">the effects' player, asked at each call (null while there is no audio)</param>
    public WorldSounds(XDocument? document, Func<IEffectSounds?> output)
    {
        this.output = output;
        foreach (var t in document?.Root?.Elements("Trigger") ?? Enumerable.Empty<XElement>())
            if (t.Attribute("name")?.Value is { Length: > 0 } name && t.Attribute("sound")?.Value is { Length: > 0 } sound)
                triggers.TryAdd(name, sound);
    }

    /// <summary>
    /// The sounds of a render context's mod set, played through the run's audio (<see cref="AudioService.Current"/>).
    /// </summary>
    public static WorldSounds Of(Sadk.Presentation.Rendering.RenderContext rc) => new(rc.Document(File), () => AudioService.Current);

    /// <summary>
    /// The effects' player now (null: silent).
    /// </summary>
    public IEffectSounds? Output => output();

    /// <summary>
    /// The record id of a trigger's sound, −1 when the document names none or the sound is unknown.
    /// </summary>
    public int IdOfTrigger(string trigger) =>
        triggers.TryGetValue(trigger, out var sound) && output() is { } o ? o.IdOfSound(sound) : -1;

    /// <summary>
    /// A record id by its <c>sn_setName</c> name (<c>PropertiesDb::FindSoundIdByName</c> S 00545f70), −1 when none.
    /// </summary>
    public int IdOf(string? name) => !string.IsNullOrEmpty(name) && output() is { } o ? o.IdOf(name) : -1;

    /// <summary>
    /// Whether a record loops (<c>SoundProperty +0x30</c>); false for an unknown id.
    /// </summary>
    public bool Loops(int id) => id != -1 && output()?.Record(id) is { Looping: true };

    /// <summary>
    /// A trigger's sound at a place (<c>Play3D</c> with no source).
    /// </summary>
    public void Play(string trigger, Vector3 at)
    {
        int id = IdOfTrigger(trigger);
        if (id != -1) output()?.Play3D(id, at);
    }

    /// <summary>
    /// A record at a place or following a source (<c>Play3D</c> S 0056a2f0); nothing for −1.
    /// </summary>
    public void Play(int id, Vector3 at, ISoundSource? source = null)
    {
        if (id != -1) output()?.Play3D(id, at, source);
    }

    /// <summary>
    /// <c>StopSourceSound</c> S 00569f10: the record's first effect that follows the source stops.
    /// </summary>
    public void Stop(int id, ISoundSource source)
    {
        if (id != -1) output()?.StopSourceSound(id, source);
    }

    /// <summary>
    /// <c>RemoveSource</c> S 00569f60: the source goes; its looping effects stop, the others play on where it was.
    /// </summary>
    public void RemoveSource(ISoundSource source) => output()?.RemoveSource(source);

    /// <summary>
    /// <c>TreeInstance::StartFalling</c> S 006dd050: the tree's fall sound at the tree's position (the translation of its world
    /// matrix, no source).
    /// <para>
    /// [TODO] S 006dd050: no caller yet. The remake's trees do not fall on master; fix/facing builds the fall
    /// (<c>DepositGrowth.FallStarted</c>), whose event is where this is called.
    /// </para>
    /// </summary>
    public void TreeFalls(Vector3 tree) => Play(TreeFall, tree);
}
