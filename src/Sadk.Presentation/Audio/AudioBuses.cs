using Godot;
using Sadk.Engine.Content;
using Sadk.Presentation.Settings;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The audio buses (docs/remake/godot-capabilities.md §7: one bus per volume setting): <c>Master</c> and, sending to it, one
/// bus per sound category of the original (<c>SoundSystem +0xcc</c>, indexed by <c>SoundProperty.type</c>; audio.md §2.3) plus
/// the voice-over. A bus's volume is its slider's linear gain (<see cref="AudioSettings"/>); a mod may add buses of its own
/// (<see cref="Ensure(string)"/>) and route a sound type to one (<see cref="Routes"/>), and put Godot's bus effects on any.
/// </summary>
[ModApi(Since = "0.4")]
public static class AudioBuses
{
    /// <summary>
    /// Godot's master bus: the master volume, and the mute while the window is inactive.
    /// </summary>
    public const string Master = "Master";

    /// <summary>
    /// Category 1, the music player.
    /// </summary>
    public const string Music = "Music";

    /// <summary>
    /// Category 0, the ambient emitters.
    /// </summary>
    public const string Ambience = "Ambience";

    /// <summary>
    /// Category 3, the world's effects.
    /// </summary>
    public const string Effects = "Effects";

    /// <summary>
    /// Category 2, the interface sounds (clicks, dialogs, the message list's notifications).
    /// </summary>
    public const string Interface = "Interface";

    /// <summary>
    /// The voice-over (category 2 in the original).
    /// </summary>
    public const string Voice = "Voice";

    /// <summary>
    /// The bus a positional effect plays on by its record's type, an entry by the type's name (<c>Ambient</c>, <c>Music</c>,
    /// <c>Gui</c>, <c>Sound</c>: <see cref="SoundType"/>'s) whose value is the bus's name: a mod routes a type to a bus of its
    /// own (made with <see cref="Ensure(string)"/>), and the entry goes with its registration. Without an entry the type plays
    /// on its <see cref="Base"/> bus.
    /// <code><![CDATA[
    /// ctx.Register(AudioBuses.Routes, nameof(SoundType.Gui), "MyMod.Interface");
    /// ]]></code>
    /// </summary>
    public static readonly RegistryKey<string> Routes = new("engine.audioRoutes", RegistryTie.Registration);

    /// <summary>
    /// The original's buses by record type (<c>Play3D</c> applies <c>categoryVolume[prop.type]</c>, S 0056d8d0). The other
    /// players have their own bus whatever the record's type, as the original applies their category (emitters 0, music 1,
    /// interface 2).
    /// </summary>
    public static IReadOnlyDictionary<SoundType, string> Base { get; } = new Dictionary<SoundType, string>
    {
        [SoundType.Ambient] = Ambience,
        [SoundType.Music] = Music,
        [SoundType.Gui] = Interface,
        [SoundType.Sound] = Effects,
    };

    /// <summary>
    /// The bus of a record type: the current scope's entry in <see cref="Routes"/>, else the <see cref="Base"/> one, else the
    /// effects' for a type neither lists.
    /// </summary>
    public static string OfType(SoundType type)
    {
        var routes = Routes.Current;
        if (routes.Entries.Count > 0 && routes.TryGet(NameOf(type), out var own)) return own;
        return Base.TryGetValue(type, out var bus) ? bus : Effects;
    }

    // the entry's name of a type, without a string made per sound
    static string NameOf(SoundType type) => type switch
    {
        SoundType.Ambient => nameof(SoundType.Ambient),
        SoundType.Music => nameof(SoundType.Music),
        SoundType.Gui => nameof(SoundType.Gui),
        SoundType.Sound => nameof(SoundType.Sound),
        _ => type.ToString(),
    };

    /// <summary>
    /// The engine's buses, each sending to <see cref="Master"/>.
    /// </summary>
    public static IReadOnlyList<string> All { get; } = new[] { Music, Ambience, Effects, Interface, Voice };

    /// <summary>
    /// Makes the engine's buses that are missing.
    /// </summary>
    public static void Ensure()
    {
        foreach (var name in All) Ensure(name);
    }

    /// <summary>
    /// A bus by its name, made (sending to <see cref="Master"/>) when it is missing; its index.
    /// </summary>
    public static int Ensure(string name)
    {
        int index = AudioServer.GetBusIndex(name);
        if (index >= 0) return index;
        AudioServer.AddBus();
        index = AudioServer.BusCount - 1;
        AudioServer.SetBusName(index, name);
        AudioServer.SetBusSend(index, Master);
        return index;
    }

    /// <summary>
    /// The settings' volumes on the buses.
    /// </summary>
    public static void Apply(AudioSettings s)
    {
        SetGain(Master, AudioMath.MasterGain(s.Master));
        SetGain(Music, s.Music);
        SetGain(Ambience, s.Ambience);
        SetGain(Effects, s.Effects);
        SetGain(Interface, s.Interface);
        SetGain(Voice, s.Voice);
    }

    /// <summary>
    /// A bus's linear gain.
    /// </summary>
    public static void SetGain(string bus, float gain)
    {
        int index = AudioServer.GetBusIndex(bus);
        if (index < 0) return;
        AudioServer.SetBusVolumeLinear(index, Math.Clamp(gain, 0f, 1f));
    }

    /// <summary>
    /// The master bus muted (<c>SoundManager::SetMuted</c> S 005c6730: the master volume 0 while muted, the saved one after).
    /// </summary>
    public static void SetMuted(bool muted)
    {
        int index = AudioServer.GetBusIndex(Master);
        if (index >= 0) AudioServer.SetBusMute(index, muted);
    }
}
