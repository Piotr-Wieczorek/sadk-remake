using Sadk.Engine.Settings;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The volumes (<c>&lt;Audio&gt;</c> of the game folder's <c>settings.xml</c>; the options screen's "Sound" tab). Each is a linear
/// gain 0..1, the volume of one of the audio buses (<see cref="Audio.AudioBuses"/>), applied at once.
/// <para>
/// The original's four sliders (<c>menuoptions.xml</c>: <c>masterVol</c>, <c>musicVol</c>, <c>effectVol</c>, <c>interfaceVol</c>;
/// <c>nMenu::OptionsPanel::ApplyOptionValue</c> S 005e5bd0) set the master volume and the sound categories 1 (music), 0 and 3
/// together (ambience and effects) and 2 (interface and voice-over). The remake keeps those four and splits two of them: the
/// ambience has a slider of its own beside the effects, and the voice-over one beside the interface, whose slider covers the
/// clicks and the message list's notifications (<c>uiMessage0</c> / <c>uiMessage1</c>, GUI records played by
/// <c>nMenu::Messages::PollNewMessages</c> S 005f73e0) together. The defaults are the original's
/// (<c>Sound_ResetVolumesToDefaults</c> S 0056a110): the music 0.3, the others 1.0. A later port of <c>menuoptions.xml</c> binds
/// its sliders to these same settings (<c>effectVol</c> to <see cref="Effects"/> and <see cref="Ambience"/> together,
/// <c>interfaceVol</c> to <see cref="Interface"/> and <see cref="Voice"/> together).
/// </para>
/// </summary>
[SettingsSection("Audio", "!engine.audio")]
public sealed class AudioSettings : SettingsSection
{
    /// <summary>
    /// The game's audio settings (bound to the game folder's <c>settings.xml</c> at the start).
    /// </summary>
    public static AudioSettings Current { get; } = new();

    /// <summary>
    /// <c>masterVol</c>: every sound (<c>SoundSystem::SetSfxVolume</c> S 0056a050, FMOD's master volume in 255 steps).
    /// </summary>
    [Setting("master", Min = 0, Max = 1, Step = 0.01)]
    public float Master { get; set; } = 1f;

    /// <summary>
    /// <c>musicVol</c>: the music (category 1); 0.3 by default (S 0056a110).
    /// </summary>
    [Setting("music", Min = 0, Max = 1, Step = 0.01)]
    public float Music { get; set; } = 0.3f;

    /// <summary>
    /// <c>effectVol</c>: the sounds of the world (category 3: work, steps, doors, fights).
    /// </summary>
    [Setting("effects", Min = 0, Max = 1, Step = 0.01)]
    public float Effects { get; set; } = 1f;

    /// <summary>
    /// The remake's own: the ambience of the landscape (category 0, the emitters), in the original on the effects slider.
    /// </summary>
    [Setting("ambience", Min = 0, Max = 1, Step = 0.01)]
    public float Ambience { get; set; } = 1f;

    /// <summary>
    /// <c>interfaceVol</c>: the interface's sounds (category 2): clicks, dialogs and the message list's notifications.
    /// </summary>
    [Setting("interface", Min = 0, Max = 1, Step = 0.01)]
    public float Interface { get; set; } = 1f;

    /// <summary>
    /// The remake's own: the spoken texts of the campaign (category 2's voice-over), in the original on the interface slider.
    /// </summary>
    [Setting("voice", Min = 0, Max = 1, Step = 0.01)]
    public float Voice { get; set; } = 1f;

    /// <summary>
    /// The sound goes quiet while the window is not active or is minimised (<c>SoundManager::SetMuted</c> S 005c6730 on
    /// <c>WM_ACTIVATE</c>, <c>CApplicationEx::HandleWindowMessage</c> S 00401f30). On by default, as in the original.
    /// </summary>
    [Setting("muteInBackground")]
    public bool MuteInBackground { get; set; } = true;
}
