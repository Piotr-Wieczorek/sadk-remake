using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The engine's audio (sadk-resurrected <c>docs/sim/audio.md</c>, <c>docs/remake/godot-capabilities.md</c> §7): one node for the
/// whole run, made by the game's host, that holds the <see cref="SoundSystem"/> of the loaded mod set over Godot's players and
/// buses (<see cref="GodotSoundOutput"/>, <see cref="AudioBuses"/>), runs it every frame on real time, applies the volumes of
/// <see cref="AudioSettings"/> and mutes while the window is inactive.
/// <para>
/// Presentation code and mods play sounds through it by record id or by name (<see cref="PlayUi(string)"/>,
/// <see cref="Play3D(string, Vector3, ISoundSource?)"/>, <see cref="AddEmitter"/>, <see cref="MenuMusic"/>, the
/// <see cref="Playlist"/>). The sounds themselves are the registry's <c>sound</c> records (<c>sounds.lua</c>, or a mod's data
/// stage with the <c>sn_*</c> setters), their files are assets of the virtual file system (a mod's file at the same path
/// replaces one), and the music tables are the presentation document <see cref="MusicDocument"/>. The simulation never calls
/// it: its events reach the presentation's feeds, which play the sounds (sim-boundary.md §5).
/// </para>
/// <code><![CDATA[
/// AudioService.Current?.PlayUi("uiClick0");
/// AudioService.Current?.Play3D("opening Door", buildingPosition);
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed partial class AudioService : Node, IEffectSounds
{
    /// <summary>
    /// The presentation document with the music tables (menu music by name, the battle loop): <c>audio/music.xml</c>, which
    /// core.game brings and a mod replaces or patches.
    /// </summary>
    public const string MusicDocument = "audio/music.xml";

    /// <summary>
    /// The remake's own sounds beside the registry's, a presentation document (<see cref="SoundLibrary.ReadDocument"/>): played as
    /// the registry's are, never a registry entry, so no map places one and no checksum holds one (core.game's: the weather's rain).
    /// </summary>
    public const string SoundsDocument = "audio/sounds.xml";

    /// <summary>
    /// The presentation document that names the interface's sounds by role (<see cref="UiSounds"/>): <c>audio/ui.xml</c>, which
    /// core.game brings and a mod replaces or patches (<c>&lt;Sound role="click" sound="uiClick0"/&gt;</c>; <c>sound=""</c>
    /// silences a role).
    /// </summary>
    public const string UiDocument = "audio/ui.xml";

    // the roles of the set's UiDocument: role → the sound's key or name ("" silent)
    readonly Dictionary<string, string> uiRoles = new(StringComparer.Ordinal);

    readonly GodotSoundOutput output = new() { Name = "Output" };
    readonly Dictionary<string, int> names = new(StringComparer.Ordinal);
    readonly HashSet<string> unknown = new(StringComparer.Ordinal);
    bool focused = true;

    /// <summary>
    /// The run's audio (null before the host made it, and in runs without Godot).
    /// </summary>
    public static AudioService? Current { get; private set; }

    /// <summary>
    /// Logs every sound started, every change of mod set and, while the music fades, its channels' volumes every 200 ms
    /// (<c>--trace-audio</c>); the music's lines end with the time since the engine's start (<c>Time.GetTicksMsec</c>), the
    /// clock <see cref="RecordTo"/> names its start on.
    /// </summary>
    public static bool Trace { get; set; }

    /// <summary>
    /// Records a bus into this WAV file for the run (<c>--record-audio=&lt;wav file&gt;</c>; the bus <see cref="RecordBus"/>;
    /// <see cref="BusRecorder"/>) from the audio's start until the game ends. A diagnostic of what the mixer made, on the
    /// trace's clock (<see cref="Trace"/>), not of what the device played: the device's underruns are not in it.
    /// </summary>
    public static string? RecordTo { get; set; }

    /// <summary>
    /// The bus <see cref="RecordTo"/> records (<c>--record-bus=&lt;name&gt;</c>; <c>Master</c> by default).
    /// </summary>
    public static string RecordBus { get; set; } = AudioBuses.Master;

    /// <summary>
    /// The seed of the variant and playlist draws (<c>--audio-seed=&lt;n&gt;</c>): every sound system the run makes (one per
    /// mod set) draws from a generator of this seed, so two runs of one flow pick the same variants and tracks while they
    /// ask in the same order (a repeatable <c>--trace-audio</c> run). Null (the default): a generator of its own each.
    /// </summary>
    public static int? Seed { get; set; }

    BusRecorder? recorder;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public AudioService()
    {
        Name = "Audio";
        System = new SoundSystem(new SoundLibrary(), output, AudioRules.None);
        MenuMusic = new MenuMusic(this);
    }

    /// <summary>
    /// The sound system of the loaded mod set (an empty one while none is loaded).
    /// </summary>
    public SoundSystem System { get; private set; }

    /// <summary>
    /// The menu's music (<c>nMenu::System::PlayMusic</c> / <c>StopMusic</c>).
    /// </summary>
    public MenuMusic MenuMusic { get; }

    /// <summary>
    /// The in-match playlist.
    /// </summary>
    public SoundPlaylist Playlist => System.Playlist;

    /// <summary>
    /// The music tables of the mod set (<see cref="MusicDocument"/>); null when no mod brings them.
    /// </summary>
    public XDocument? Music { get; private set; }

    /// <summary>
    /// The game speed the effects compare with 3.0 (<c>UserProfile +0x24</c>): a match sets it while it runs (0 while paused).
    /// </summary>
    public Func<float> GameSpeed
    {
        get => System.GameSpeed;
        set => System.GameSpeed = value;
    }

    public override void _EnterTree()
    {
        Current = this;
        ProcessMode = ProcessModeEnum.Always;
        if (output.GetParent() is null) AddChild(output);
        output.Problem += line => GD.PrintErr($"audio: {line}");
        AudioBuses.Ensure();
        AudioBuses.Apply(AudioSettings.Current);
        AudioSettings.Current.Changed += SettingsChanged;
        if (RecordTo is not null && recorder is null) AddChild(recorder = new BusRecorder(RecordBus, RecordTo));
    }

    public override void _ExitTree()
    {
        AudioSettings.Current.Changed -= SettingsChanged;
        if (Current == this) Current = null;
    }

    void SettingsChanged()
    {
        AudioBuses.Apply(AudioSettings.Current);
        AudioBuses.SetMuted(!focused && AudioSettings.Current.MuteInBackground);
    }

    public override void _Notification(int what)
    {
        // SoundManager::SetMuted S 005c6730 on WM_ACTIVATE (S 00401f30): muted while the window is inactive or minimised
        if (what == NotificationApplicationFocusOut) focused = false;
        else if (what == NotificationApplicationFocusIn) focused = true;
        else return;
        if (Trace) GD.Print($"audio: window {(focused ? "focused" : "unfocused")}, {(!focused && AudioSettings.Current.MuteInBackground ? "muted" : "not muted")}");
        AudioBuses.SetMuted(!focused && AudioSettings.Current.MuteInBackground);
    }

    /// <summary>
    /// The sounds of a loaded mod set: its registry's records, its files, its music tables, its audio rules (of its
    /// <paramref name="rules"/>, <see cref="AudioRules.From"/>). What played before stops, but the music, which fades out
    /// (<see cref="Replace"/>).
    /// </summary>
    public void Use(VirtualFileSystem vfs, AssetCache assets, Sadk.Engine.Registry.Registry registry, PresentationDocuments? documents,
        PresentationRules rules)
    {
        var rc = new RenderContext(vfs, assets, registry, documents);
        var library = SoundLibrary.FromRegistry(registry, reference => rc.Find(reference, AssetKinds.Sound)?.Path,
            SoundLibrary.ReadDocument(rc.Document(SoundsDocument)));
        foreach (var p in library.Problems.Take(20)) GD.PrintErr($"audio: {p}");
        if (library.Problems.Count > 20) GD.PrintErr($"audio: {library.Problems.Count - 20} more files not found");
        Music = rc.Document(MusicDocument);
        Replace(library, assets, AudioRules.From(rules, line => GD.PrintErr($"audio: {line}")));
        foreach (var (role, sound) in ReadUiRoles(rc.Document(UiDocument))) uiRoles[role] = sound;
        GD.Print($"audio: {library.Records.Count} sounds, {library.Entries.Count} files");
    }

    /// <summary>
    /// No sounds (the mod set unloads): everything stops but the music, which fades out (<see cref="Replace"/>); the files are
    /// let go.
    /// </summary>
    public void Release()
    {
        Music = null;
        Replace(new SoundLibrary(), null, AudioRules.None);
    }

    // the mod set changes: effects, emitters, loops, interface sounds and voice stop at once; the music's channels play on and
    // fade out in the new system as any track that is not the current one, and the new set's music comes in through the usual
    // cross-fade (issue #3: a mode change that loads another set cut the music without its fade)
    void Replace(SoundLibrary library, AssetCache? assets, AudioRules rules)
    {
        var speed = System.GameSpeed;
        var leaving = System.StopAllButMusic();
        var kept = output.Reset(leaving.Select(c => c.Channel));
        if (Trace)
            GD.Print($"audio: the mod set changes: {kept.Count} of {leaving.Count} music channels handed over"
                     + $"{string.Concat(leaving.Select(c => $", {c.Channel} at {(int)c.Current}{(kept.Contains(c.Channel) ? "" : " stopped")}"))} (at {Time.GetTicksMsec()} ms)");
        output.Library = library;
        output.Assets = assets;
        names.Clear();
        unknown.Clear();
        uiRoles.Clear();
        System = new SoundSystem(library, output, rules, Seed is { } seed ? new Random(seed) : null)
        {
            GameSpeed = speed,
            Problem = line => GD.PrintErr($"audio: {line}"),
        };
        System.Music.FadeOut(leaving.Where(c => kept.Contains(c.Channel)));
        if (Trace)
            System.OnStarted(e =>
            {
                int id = e.Record, entry = e.Sound;
                string length = e.Player == SoundPlayerKind.Music ? $" ({output.Duration(entry):0.0} s)" : "";
                GD.Print($"audio: {TraceName(e.Player)} {library.Get(id)?.Name ?? "-"} ({id:x8}) file {(entry >= 0 && entry < library.Entries.Count ? library.Entries[entry].Path : "-")}{length}");
            });
        MenuMusic.Reset();
    }

    // the players as --trace-audio names them
    static string TraceName(SoundPlayerKind player) => player switch
    {
        SoundPlayerKind.Effect => "3d",
        SoundPlayerKind.Emitter => "emitter",
        SoundPlayerKind.Interface => "ui",
        SoundPlayerKind.Music => "music",
        SoundPlayerKind.Voice => "voice",
        SoundPlayerKind.Loop => "loop",
        _ => player.ToString(),
    };

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // real time, whatever the game speed and also while paused (audio.md §4)
        System.Update((float)PresentationClock.Current.RealDelta);
        if (Trace) TraceMusic();
    }

    string musicShape = "";
    bool musicFading;
    ulong nextMusicLine;

    // --trace-audio: the music's channels and volumes when a channel comes or goes, every 200 ms while one fades, and when
    // the fades end
    void TraceMusic()
    {
        var channels = System.Music.Channels.OrderBy(c => c.Channel).ToList();
        string shape = string.Join(",", channels.Select(c => c.Channel));
        bool fading = channels.Any(c => AudioMath.Trunc(c.Current) != AudioMath.Trunc(c.Target));
        ulong now = Time.GetTicksMsec();
        if (shape == musicShape && fading == musicFading && !(fading && now >= nextMusicLine)) return;
        musicShape = shape;
        musicFading = fading;
        nextMusicLine = now + 200;
        string Name(MusicPlayer.MusicChannel c) => c.SoundId < 0 ? "handed over" : System.Library.RecordOfEntry(c.SoundId)?.Name ?? "-";
        GD.Print(channels.Count == 0 ? $"audio: music silent (at {now} ms)"
            : $"audio: music {string.Join(", ", channels.Select(c => $"{c.Channel} {Name(c)} {(int)c.Current}→{(int)c.Target}"))} (at {now} ms)");
    }

    /// <summary>
    /// A record's id by its name (<c>sn_setName</c>; the first in id order), −1 when none; an unknown name is reported once.
    /// </summary>
    public int IdOf(string name)
    {
        if (names.TryGetValue(name, out int id)) return id;
        id = System.Library.FindIdByName(name);
        names[name] = id;
        if (id == -1 && System.Library.Records.Count > 0 && unknown.Add(name)) GD.PrintErr($"audio: no sound named \"{name}\"");
        return id;
    }

    /// <summary>
    /// A record's id by its registry key (<c>music_battle</c>), else by its name (<see cref="IdOf"/>): how the presentation
    /// documents name sounds.
    /// </summary>
    public int IdOfSound(string keyOrName)
    {
        int id = System.Library.FindIdByKey(keyOrName);
        return id != -1 ? id : IdOf(keyOrName);
    }

    /// <inheritdoc/>
    public SoundRecord? Record(int id) => System.Library.Get(id);

    /// <summary>
    /// An interface sound by role or name (<c>UiResourceManager::PlaySoundByName</c> S 00494180): a role of the set's
    /// <see cref="UiDocument"/> (<see cref="UiSounds.Click"/>, ...) plays the sound the document names for it (none when it names
    /// none); any other string is a sound's name (<c>uiClick0</c>, <c>uiMessage0</c>, ...).
    /// </summary>
    public void PlayUi(string roleOrName)
    {
        int id = UiSoundId(roleOrName);
        if (id != -1) System.PlayUiSound(id);
    }

    /// <summary>
    /// The record an interface sound's role or name plays (<see cref="PlayUi(string)"/>), −1 for none.
    /// </summary>
    public int UiSoundId(string roleOrName)
    {
        if (!uiRoles.TryGetValue(roleOrName, out var sound)) return IdOf(roleOrName);
        return sound.Length == 0 ? -1 : IdOfSound(sound);
    }

    /// <summary>
    /// The roles of an interface sounds document (<see cref="UiDocument"/>): each <c>&lt;Sound role sound&gt;</c>, the later
    /// of two with one role winning; an element without a role is left out.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReadUiRoles(XDocument? document)
    {
        var roles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in document?.Root?.Elements("Sound") ?? Enumerable.Empty<XElement>())
            if ((string?)e.Attribute("role") is { Length: > 0 } role) roles[role] = (string?)e.Attribute("sound") ?? "";
        return roles;
    }

    /// <summary>
    /// An interface sound by record id (<c>SoundSystem::PlayUiSound</c> S 00569ee0).
    /// </summary>
    public void PlayUi(int id) => System.PlayUiSound(id);

    /// <summary>
    /// A positional effect by name at a place, or following <paramref name="source"/> (<c>Play3D</c> S 0056a2f0).
    /// </summary>
    public void Play3D(string name, Vector3 position, ISoundSource? source = null)
    {
        int id = IdOf(name);
        if (id != -1) System.Play3D(id, position, source);
    }

    /// <summary>
    /// A positional effect by record id (<c>Play3D</c> S 0056a2f0).
    /// </summary>
    public void Play3D(int id, Vector3 position, ISoundSource? source = null) => System.Play3D(id, position, source);

    /// <summary>
    /// The first effect of a record that follows a source stops (<c>StopSourceSound</c> S 00569f10).
    /// </summary>
    public void StopSourceSound(int id, ISoundSource source) => System.StopSourceSound(id, source);

    /// <summary>
    /// A source goes (<c>RemoveSource</c> S 00569f60): its looping effects stop, the others play on where it was.
    /// </summary>
    public void RemoveSource(ISoundSource source) => System.RemoveSource(source);

    /// <summary>
    /// An ambient emitter of a record at a place (<c>AddEmitter</c> S 0056d0e0).
    /// </summary>
    public void AddEmitter(int id, Vector3 position) => System.Emitters.Add(id, position);

    /// <summary>
    /// The ambient emitter of a record at a place goes (<c>RemoveEmitter</c> S 0056d270).
    /// </summary>
    public void RemoveEmitter(int id, Vector3 position) => System.Emitters.Remove(id, position);

    /// <summary>
    /// The world's ambient sounds held silent (their channels paused, and those started meanwhile), as while a match is paused
    /// but apart from that pause: the map editor holds them while it plays one sound of its list alone (the maintainer,
    /// 2026-12-11), and lets them go when that ends.
    /// </summary>
    public bool AmbientsHeld
    {
        get => System.Emitters.Held;
        set => System.Emitters.Held = value;
    }

    /// <summary>
    /// The listener (<c>FSOUND_3D_Listener_SetAttributes</c>), set every frame by whoever shows a world (in a match by the rule
    /// of <see cref="AudioMath.Listener"/>).
    /// </summary>
    public void SetListener(Vector3 position, Vector3 forward, Vector3 up) => output.SetListener(position, forward, up);

    /// <summary>
    /// Where the listener is (<see cref="SetListener"/>): a sound played there is heard at its full volume.
    /// </summary>
    public Vector3 ListenerPosition => output.ListenerPosition;

    /// <summary>
    /// No world is shown: the listener goes back to the viewport's camera.
    /// </summary>
    public void ClearListener() => output.ClearListener();

    /// <summary>
    /// The match whose audio is open (<see cref="Audio.MatchAudio"/>), null in the menus.
    /// </summary>
    public MatchAudio? Match { get; private set; }

    internal void Opened(MatchAudio match) => Match = match;

    // the match closes: true when it is the open one (then no match holds the audio)
    internal bool Closing(MatchAudio match)
    {
        if (Match != match) return false;
        Match = null;
        return true;
    }

    /// <summary>
    /// <c>Sound_PauseAll</c> S 00569ff0.
    /// </summary>
    public void PauseAll()
    {
        if (Trace) GD.Print("audio: pause (effects, emitters, voice)");
        System.PauseAll();
    }

    /// <summary>
    /// <c>Sound_ResumeAll</c> S 0056a020.
    /// </summary>
    public void ResumeAll()
    {
        if (Trace) GD.Print("audio: resume");
        System.ResumeAll();
    }
}

/// <summary>
/// The menu's music, <c>nMenu::System::PlayMusic</c> S 005d9f60 / <c>StopMusic</c> S 005d9850 (audio.md §3.6): a track of the music
/// document's <c>&lt;Menu name sound/&gt;</c> list by its name (the original's seven ids of <c>nMenu::System::Initialize</c>
/// S 005dda30: main, briefing, won, lost, credits, lobbyOutside, lobbyInside). While no game screen is open it plays directly
/// (the music before fades out); while one is, it is forced over the match's playlist.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MenuMusic
{
    readonly AudioService audio;

    internal MenuMusic(AudioService audio) => this.audio = audio;

    /// <summary>
    /// <c>+0x84</c>: the track playing, null for none.
    /// </summary>
    public string? Current { get; private set; }

    /// <summary>
    /// A game screen is open (<c>nMenu::Game</c>): menu music goes over its playlist; a match sets it.
    /// </summary>
    public bool GameScreenOpen { get; set; }

    internal void Reset() => Current = null;

    /// <summary>
    /// The record id of a menu track, −1 when the document has none of that name or names an unknown sound.
    /// </summary>
    public int IdOf(string name)
    {
        var sound = audio.Music?.Root?.Elements("Menu").FirstOrDefault(e => (string?)e.Attribute("name") == name)?.Attribute("sound")?.Value;
        return sound is null ? -1 : audio.IdOfSound(sound);
    }

    /// <summary>
    /// <c>nMenu::System::PlayMusic</c> S 005d9f60: nothing when the track already plays; else, with no game screen open, the music
    /// stops, the playlist is reset (<see cref="Stop"/>) and the track plays (<c>PlayMusicGroup</c>), with one open it is forced
    /// over the playlist.
    /// </summary>
    public void Play(string name)
    {
        if (name == Current) return;
        int id = IdOf(name);
        if (GameScreenOpen)
        {
            if (id != -1) audio.Playlist.SetForcedGroup(id);
            Current = name;
            return;
        }
        // nMenu::System::StopMusic: the music stopped and the playlist reset, then the track
        Stop();
        if (id != -1) audio.System.PlayMusicGroup(id);
        Current = name;
    }

    /// <summary>
    /// <c>nMenu::System::StopMusic</c> S 005d9850: with no game screen open the music stops and the playlist is reset; with one,
    /// the forced track is released.
    /// </summary>
    public void Stop()
    {
        if (GameScreenOpen) audio.Playlist.ClearForcedGroup();
        else
        {
            audio.System.StopMusic();
            audio.Playlist.Reset();
        }
        Current = null;
    }
}

/// <summary>
/// The interface's sounds for widgets (<c>UiResourceManager::PlaySoundByName</c> S 00494180), so a widget of any mod sounds as the
/// original's do: the constants are roles, whose sounds the set's <c>audio/ui.xml</c> names (<see cref="AudioService.UiDocument"/>;
/// a mod patches a role there instead of changing code).
/// </summary>
[ModApi(Since = "0.4")]
public static class UiSounds
{
    /// <summary>
    /// <c>nUi::Button::OnClicked</c> S 004b12d0 and <c>nUi::Item::WasClicked</c> S 004c6da0: a click.
    /// </summary>
    public const string Click = "click";

    /// <summary>
    /// <c>nUi::Icon::PlayClickSound</c> S 004cf3a0: the click of an icon.
    /// </summary>
    public const string IconClick = "iconClick";

    /// <summary>
    /// <c>nMenu::Overlapped::OnShow</c> S 0062e750: a dialog opens.
    /// </summary>
    public const string Dialog = "dialog";

    /// <summary>
    /// <c>MenuSelection::Cancel</c> S 006162e0, <c>IngameSettingsPanel::CancelSlotDrag</c> S 00620c90.
    /// </summary>
    public const string Cancel = "cancel";

    /// <summary>
    /// The message list's right click (<c>nMenu::Messages::Update</c> S 005f86a0).
    /// </summary>
    public const string Remove = "remove";

    /// <summary>
    /// A key typed into a text input (<c>nUi_TextInput_InsertChar</c> S 004c07e0, <c>nUi_TextInput_HandleKey</c> S 004c0a40).
    /// </summary>
    public const string Key = "key";

    /// <summary>
    /// A new message of type 1 (S 005f73e0).
    /// </summary>
    public const string Message1 = "message1";

    /// <summary>
    /// A new message of any other type (S 005f73e0).
    /// </summary>
    public const string Message0 = "message0";

    /// <summary>
    /// Plays an interface sound by role (one of the constants, or a role a mod's <c>audio/ui.xml</c> adds) or by a sound's name
    /// (nothing without audio; <see cref="AudioService.PlayUi(string)"/>).
    /// </summary>
    public static void Play(string roleOrName) => AudioService.Current?.PlayUi(roleOrName);

    /// <summary>
    /// A layout button's hotkey (<c>nUi::Object::HandleHotkey</c> S 0049ffc0 → the button's slot 20 S 004af9a0 →
    /// <c>Button::OnClicked</c> S 004b12d0): the button clicks as if pressed, but only while it is shown and enabled, as the
    /// original's hotkey reaches only such a button. True when it clicked.
    /// </summary>
    public static bool HotkeyClick(BaseButton? button)
    {
        if (button is null || button.Disabled || !button.IsVisibleInTree()) return false;
        Play(Click);
        return true;
    }

    /// <summary>
    /// The button clicks as the original's buttons do (<see cref="Click"/> on every press).
    /// </summary>
    public static T Clicks<T>(T button) where T : BaseButton
    {
        button.Pressed += () => Play(Click);
        return button;
    }
}
