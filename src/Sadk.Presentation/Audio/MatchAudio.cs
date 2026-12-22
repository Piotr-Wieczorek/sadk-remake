using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Engine;

namespace Sadk.Presentation.Audio;

/// <summary>
/// A match's audio, the engine's part of the game screen (sadk-resurrected <c>docs/sim/audio.md</c> §3.2, §3.6, §3.7, §4): the
/// listener placed every frame from the match's camera as <c>Scene::GetListenerTransform</c> S 00681c10 places it, the game
/// speed the effects compare with, the pause of the effects, emitters and voice with the game
/// (<c>nMenu::Game::SetPaused</c> S 005ea9b0, <see cref="SetPaused"/>), the menu's music handed over to the playlist when the
/// game screen opens (<c>nMenu::Game::OnEnter</c> S 005eed00 → <c>nMenu::System::StopMusic</c> S 005d9850), the match's music
/// (<see cref="GameMusicState"/>, from the engine's views and the music document's <c>&lt;Battle&gt;</c>) and, when it closes,
/// what <c>nMenu::Game::OnLeave</c> S 005eb030 and <c>nGame::System::Shutdown</c> S 007834e0 do to the sound (<see cref="Close"/>).
/// <para>
/// A mode that shows a match makes one after its world is built (as <c>GameMusic_Init</c> runs at the end of
/// <c>nGame::System::BuildWorld</c> S 00784d40), adds it to its node, forwards its pause to <see cref="SetPaused"/> and calls
/// <see cref="Close"/> when it is left; the game's own rules stay in the game's data. It processes while the game is paused
/// (the camera can still move; the music plays on) and before the engine's audio node runs the sound system in the same frame,
/// as the original runs <c>GameMusic_Update</c> inside <c>nGame::System::Update</c> before <c>SoundSystem::Update</c>.
/// </para>
/// <code><![CDATA[
/// var audio = new MatchAudio(AudioService.Current, host, camera, (x, z) => heightAt(x, z), localSlot);
/// AddChild(audio);
/// match.PauseChanged += audio.SetPaused;
/// // when the mode is left:
/// audio.Close();
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed partial class MatchAudio : Node
{
    readonly AudioService? audio;
    readonly IWorldView world = null!;
    readonly Func<SimClock> clock = null!;
    readonly Camera3D camera = null!;
    readonly Func<float, float, float> ground = null!;
    readonly int local;
    readonly GameMusicState? music;
    bool paused;
    bool closed;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MatchAudio() { }

    /// <param name="audio">the engine's audio; null: silent</param>
    /// <param name="host">the match's tick driver</param>
    /// <param name="camera">the match's camera</param>
    /// <param name="ground">the terrain height at a world x and z</param>
    /// <param name="local">the local player's slot</param>
    public MatchAudio(AudioService? audio, IMatchHost host, Camera3D camera, Func<float, float, float> ground, int local)
        : this(audio, host.World, () => host.Clock, camera, ground, local, host) { }

    /// <summary>
    /// A match's audio over a world that no tick driver runs (the map editor's, which stands still): the same music, listener
    /// and emitters, its time and game speed from <paramref name="clock"/>.
    /// </summary>
    /// <param name="audio">the engine's audio; null: silent</param>
    /// <param name="world">the shown world</param>
    /// <param name="clock">the presentation's clock (its time scale: the game speed the sounds follow)</param>
    /// <param name="camera">the camera</param>
    /// <param name="ground">the terrain height at a world x and z</param>
    /// <param name="local">the player slot whose tribe's music plays</param>
    public MatchAudio(AudioService? audio, IWorldView world, Func<SimClock> clock, Camera3D camera, Func<float, float, float> ground, int local)
        : this(audio, world, clock, camera, ground, local, null) { }

    // the music's question of the world (whom the local player has spotted, the tribes, a fight): watched on the host, or
    // answered at once from a world no tick driver runs
    readonly IMatchHost? host;
    readonly WatchedAnswer<MusicQuestion, MusicFacts> musicFacts = new();
    readonly MusicQuestion musicQuestion = new(-1);

    MatchAudio(AudioService? audio, IWorldView world, Func<SimClock> clock, Camera3D camera, Func<float, float, float> ground, int local,
               IMatchHost? host)
    {
        this.host = host;
        musicQuestion = new MusicQuestion(local);
        Name = "MatchAudio";
        ProcessMode = ProcessModeEnum.Always;
        this.audio = audio;
        this.world = world;
        this.clock = clock;
        this.camera = camera;
        this.ground = ground;
        this.local = local;
        if (audio is null) return;
        audio.Opened(this);
        // nMenu::Game::OnEnter: the game screen is open, then the menu's music is stopped (its forced group released; the
        // menu theme plays on until the playlist's first track fades it out); Game +0xfff9 paused = 0
        audio.MenuMusic.GameScreenOpen = true;
        audio.MenuMusic.Stop();
        audio.GameSpeed = () => paused ? 0f : (float)clock().TimeScale;
        // GameMusic_Init at the end of BuildWorld: the battle loop and its hold from the music document
        var battle = audio.Music?.Root?.Element("Battle");
        int battleSound = battle?.Attribute("sound")?.Value is { } name ? audio.IdOfSound(name) : -1;
        float hold = float.TryParse(battle?.Attribute("hold")?.Value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out float h) ? h : 0f;
        music = new GameMusicState(audio.System, battleSound, hold);
        if (musicFacts.TryAnswer(host, world, musicQuestion, out var facts) && facts.Known)
            music.Init(facts, local, MusicNow);
    }

    /// <summary>
    /// The match's music state.
    /// </summary>
    public GameMusicState? Music => music;

    /// <summary>
    /// No music while the world is shown (the map editor, which plays only its world's ambient sounds): the music playing stops
    /// (the menu's theme, which a match's first track would fade out) and the playlist is left empty, as
    /// <c>nMenu::System::StopMusic</c> S 005d9850 does with no game screen open. A world whose local slot has a tribe adds its
    /// tracks again as it updates (<see cref="GameMusicState.Update(MusicFacts, int, float)"/>); the editor's world has none.
    /// </summary>
    public void StopMusic()
    {
        if (Closed) return;
        audio!.System.StopMusic();
        audio.Playlist.Reset();
    }

    /// <summary>
    /// The world's ambient emitters join the engine's audio once the match's world is shown (<c>Ambients::PostLoad</c>
    /// S 005366f0 hands every record to the <c>nGame::Sound</c> observer, whose <c>Sound_AddEmitterAtCell</c> S 0078c320 adds
    /// an emitter of the record's sound at the place, in record order). The game hands them over as data (in core.game the
    /// map's <c>Logic Ambients</c> records); <see cref="Close"/> removes them (<c>Ambients::Clear</c> S 00536a70).
    /// </summary>
    /// <param name="emitters">each emitter's sound record id and place</param>
    public void PlaceEmitters(IEnumerable<(int Sound, Vector3 At)> emitters)
    {
        foreach (var (sound, at) in emitters) AddEmitter(sound, at);
    }

    /// <summary>
    /// An ambient source put on the map while it is shown (the map editor): <c>Ambients::Add</c> S 00536f40 calls the
    /// <c>nGame::Sound</c> observer's slot 0, <c>Sound_AddEmitterAtCell</c> S 0078c320 (audio.md, the observer of the ambient list).
    /// </summary>
    public void AddEmitter(int sound, Vector3 at)
    {
        if (Closed) return;
        audio!.AddEmitter(sound, at);
        Emitters++;
    }

    /// <summary>
    /// An ambient source taken off the map while it is shown: <c>Ambients::RemoveAt</c> S 00536970 calls the observer's slot 1,
    /// <c>Sound_RemoveEmitterAtCell</c> S 0078c370, the emitter of the sound at the same place (<c>RemoveEmitter</c> S 0056d270).
    /// </summary>
    public void RemoveEmitter(int sound, Vector3 at)
    {
        if (Closed) return;
        int before = audio!.System.Emitters.Emitters.Count;
        audio.RemoveEmitter(sound, at);
        if (audio.System.Emitters.Emitters.Count < before) Emitters--;
    }

    /// <summary>
    /// The ambient emitters placed.
    /// </summary>
    public int Emitters { get; private set; }

    /// <summary>
    /// The match's audio is closed (<see cref="Close"/>), or there is none.
    /// </summary>
    public bool Closed => closed || audio is null;

    /// <summary>
    /// <c>nMenu::Game::SetPaused</c> S 005ea9b0: the game paused or resumed; effects, emitters and the voice pause with it
    /// (<c>Sound_PauseAll</c> S 00569ff0 / <c>Sound_ResumeAll</c> S 0056a020), music and interface sounds play on, and no new
    /// non-looping effect starts while paused (game speed 0).
    /// </summary>
    public void SetPaused(bool on)
    {
        if (Closed || on == paused) return;
        paused = on;
        if (on) audio!.PauseAll();
        else audio!.ResumeAll();
    }

    /// <summary>
    /// The clock of the battle loop's hold (<see cref="GameMusicState.UpdateBattleMusic(bool, float)"/>): real seconds, whatever the
    /// game speed and also while paused, as the playlist and the fades run (<see cref="AudioService"/>).
    /// <para>
    /// [original-bug] S 0078c0e0: the original counts the hold in simulation seconds (<c>g_pGameSystem.nextTickTime</c>), so at a
    /// high game speed the 20 seconds are over in one (speed 20): in a stretch of fighting the battle loop lets go after every
    /// skirmish, the playlist starts a new track, and the next skirmish cuts it off again. Fixed here: the hold is real time.
    /// </para>
    /// </summary>
    static float MusicNow => (float)Sadk.Presentation.Rendering.PresentationClock.Current.Real;

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (Closed) return;
        // Scene::GetListenerTransform S 00681c10: eye and look direction of the camera, the ground under the eye
        if (camera.IsInsideTree())
        {
            var eye = camera.GlobalPosition;
            var look = -camera.GlobalBasis.Z;
            var (position, forward, up) = AudioMath.Listener(eye, look, ground(eye.X, eye.Z));
            audio!.SetListener(position, forward, up);
        }
        // GameMusic_Update S 0078c220: while the tick counter is not −1
        if (music is not null && world.Tick != -1 && musicFacts.TryAnswer(host, world, musicQuestion, out var facts) && facts.Known)
            music.Update(facts, local, MusicNow);
    }

    public override void _ExitTree()
    {
        // a match taken away without its mode's Close (its node freed) leaves the sound as the original's OnLeave does
        Close();
        musicFacts.Dispose();
    }

    /// <summary>
    /// The match ends (<c>nMenu::Game::OnLeave</c> S 005eb030, <c>nGame::System::Shutdown</c> S 007834e0 → S 0078c0c0): the
    /// effects resume if the game was paused (OnLeave's <c>Game +0xfff9</c> test → <c>Sound_ResumeAll</c>), the playlist is
    /// reset (the music fades out), the game screen is closed for the menu's music, the world's emitters go
    /// (<c>Ambients::Clear</c> S 00536a70 through the observer's slot 1), the listener and the game speed go back. Effects
    /// still playing end by themselves. Only the match that holds the audio changes it: a match closed after a newer one
    /// opened leaves the newer one's audio as it is.
    /// </summary>
    public void Close()
    {
        if (Closed) return;
        if (paused) SetPaused(false);
        closed = true;
        if (!audio!.Closing(this)) return;
        audio.Playlist.Reset();
        audio.MenuMusic.GameScreenOpen = false;
        audio.System.Emitters.Clear();
        audio.ClearListener();
        audio.GameSpeed = () => 1f;
    }
}
