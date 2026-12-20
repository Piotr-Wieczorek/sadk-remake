using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Sadk.Presentation.Audio;

/// <summary>
/// A sound the sound system started (<see cref="SoundSystem"/>; what <c>--trace-audio</c> logs as <c>audio: &lt;player&gt;
/// &lt;name&gt; …</c>): handed to the consumers of <see cref="SoundEvents.Started"/> on the main thread, as it starts. A remake
/// addition: captions, a mod's own sound log, a reaction to a track.
/// </summary>
/// <param name="Player">the player that started it</param>
/// <param name="Record">the sound record's id, −1 for the voice-over (a file, no record)</param>
/// <param name="Sound">the sound id (the file entry of the set's table, <see cref="SoundLibrary.Entries"/>), −1 for the
/// voice-over</param>
/// <param name="Name">the record's name (<c>sn_setName</c>), empty for none</param>
/// <param name="File">the logical path of the file that plays, null when the table has none</param>
/// <param name="Position">where it plays: an effect's place (its source's when it follows one), an emitter's; null for the
/// players that are not positional</param>
[ModApi(Since = "0.4")]
public readonly record struct SoundStarted(SoundPlayerKind Player, int Record, int Sound, string Name, string? File, Vector3? Position);

/// <summary>
/// The audio's moments for mods (docs/remake/mods.md §14.5): the consumers of <see cref="SoundStarted"/> are entries of a
/// registry, read in the current scope when a sound starts, so a consumer registered in a mod's <c>OnLoad</c> hears every
/// sound of the set (the menus, a match, the map editor) and one registered in a match's scope (<c>MatchContext.Registries</c>)
/// only that match's; both go with their mod or scope, and no consumer costs anything while none is registered. A consumer
/// that throws is reported and left out from then on.
/// <code><![CDATA[
/// ctx.Register(SoundEvents.Started, "mymod.captions", e => { if (e.Player == SoundPlayerKind.Effect) Caption(e.Name); });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class SoundEvents
{
    /// <summary>
    /// The consumers of every sound started (<c>engine.soundStarted</c>), in order (a mod's default 1000), each called once per
    /// sound.
    /// </summary>
    public static readonly RegistryKey<Action<SoundStarted>> Started = new("engine.soundStarted", RegistryTie.Registration) { DefaultOrder = 1000 };
}
