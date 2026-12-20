using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The positional effects as the world's presentation plays them (sadk-resurrected <c>docs/sim/audio.md</c> §3.3, §3.9): records
/// found by registry key or name, <c>Play3D</c> at a place or following a source, the stop of a timed event's sound and the
/// release of a source that goes. <see cref="AudioService"/> implements it over the run's sound system; a
/// <see cref="SoundSystem"/> implements it directly (tests, tools).
/// <code><![CDATA[
/// IEffectSounds? sounds = AudioService.Current;
/// int id = sounds?.IdOf("closing Door") ?? -1;
/// sounds?.Play3D(id, buildingPosition);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public interface IEffectSounds
{
    /// <summary>
    /// A record's id by its registry key (<c>sound_dooropen</c>), else by its name; −1 when neither is known.
    /// </summary>
    int IdOfSound(string keyOrName);

    /// <summary>
    /// A record's id by its <c>sn_setName</c> name (<c>PropertiesDb::FindSoundIdByName</c> S 00545f70: the first in id order);
    /// −1 when none.
    /// </summary>
    int IdOf(string name);

    /// <summary>
    /// The record of an id, null for an unknown one.
    /// </summary>
    SoundRecord? Record(int id);

    /// <summary>
    /// <c>SoundSystem::Play3D</c> S 0056a2f0: at a place, or following <paramref name="source"/>.
    /// </summary>
    void Play3D(int id, Vector3 position, ISoundSource? source = null);

    /// <summary>
    /// <c>SoundSystem::StopSourceSound</c> S 00569f10.
    /// </summary>
    void StopSourceSound(int id, ISoundSource source);

    /// <summary>
    /// <c>SoundSystem::RemoveSource</c> S 00569f60.
    /// </summary>
    void RemoveSource(ISoundSource source);
}
