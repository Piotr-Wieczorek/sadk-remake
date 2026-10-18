using Godot;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;
using Sadk.Session;

namespace Core.Game.Rendering.Audio;

/// <summary>
/// A match's audio (sadk-resurrected <c>docs/sim/audio.md</c> §3.2, §3.6, §3.7, §4): the listener placed every frame from the
/// match's camera as <c>Scene::GetListenerTransform</c> S 00681c10 places it, the game speed the effects compare with, the pause
/// of the effects, emitters and voice with the game (<c>nMenu::Game::SetPaused</c> S 005ea9b0), the menu's music handed over to
/// the playlist when the game screen opens (<c>nMenu::Game::OnEnter</c> S 005eed00 → <c>nMenu::System::StopMusic</c>
/// S 005d9850), the match's music (<see cref="GameMusicState"/>) and the reset of the playlist when the match ends
/// (<c>nGame::System::Shutdown</c> S 007834e0 → S 0078c0c0).
/// <para>
/// It processes while the game is paused (the camera can still move; the music plays on) and before the engine's audio node,
/// which runs the sound system after it in the same frame, as the original runs <c>GameMusic_Update</c> inside
/// <c>nGame::System::Update</c> before <c>SoundSystem::Update</c>.
/// </para>
/// </summary>
public sealed partial class MatchAudio : Node
{
    readonly AudioService? audio;
    readonly ISimHost host = null!;
    readonly CurrentMatch match = null!;
    readonly Camera3D camera = null!;
    readonly Func<float, float, float> ground = null!;
    readonly int local;
    readonly GameMusicState? music;
    bool closed;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MatchAudio() { }

    /// <param name="audio">the engine's audio; null: silent</param>
    /// <param name="host">the match's tick driver</param>
    /// <param name="match">the game screen's state (the pause)</param>
    /// <param name="camera">the match's camera</param>
    /// <param name="ground">the terrain height at a world x and z</param>
    /// <param name="local">the local player's slot</param>
    public MatchAudio(AudioService? audio, ISimHost host, CurrentMatch match, Camera3D camera, Func<float, float, float> ground, int local)
    {
        Name = "MatchAudio";
        ProcessMode = ProcessModeEnum.Always;
        this.audio = audio;
        this.host = host;
        this.match = match;
        this.camera = camera;
        this.ground = ground;
        this.local = local;
        if (audio is null) return;
        // nMenu::Game::OnEnter: the game screen is open, then the menu's music is stopped (its forced group released; the
        // menu theme plays on until the playlist's first track fades it out)
        audio.MenuMusic.GameScreenOpen = true;
        audio.MenuMusic.Stop();
        audio.GameSpeed = () => match.Paused ? 0f : (float)host.Clock.TimeScale;
        match.PauseChanged += Paused;
        // GameMusic_Init at the end of BuildWorld: the battle loop and its hold from the music document
        var battle = audio.Music?.Root?.Element("Battle");
        int battleSound = battle?.Attribute("sound")?.Value is { } name ? audio.IdOfSound(name) : -1;
        float hold = float.TryParse(battle?.Attribute("hold")?.Value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out float h) ? h : 0f;
        music = new GameMusicState(audio.System, battleSound, hold);
        if (host.World.View<IPlayersView>() is { } players)
            music.Init(players, local, host.World.View<IFightListView>(), (float)host.Clock.NextTickTime);
    }

    /// <summary>
    /// The match's music state.
    /// </summary>
    public GameMusicState? Music => music;

    /// <summary>
    /// The ambient emitters of the map's <c>Logic Ambients</c> records (audio.md §3.10): <c>Ambients::PostLoad</c> S 005366f0 hands
    /// every record to the <c>nGame::Sound</c> observer, whose <c>Sound_AddEmitterAtCell</c> S 0078c320 adds an emitter of the
    /// record's sound at the cell's centre (<c>TerrainGrid::CellToWorldPos</c>) with <c>y = 0</c>, in record order.
    /// </summary>
    /// <param name="ambients">the records <c>{sound property id, cell}</c></param>
    /// <param name="cellCentre">a cell's centre in the world (its height is dropped)</param>
    public static IEnumerable<(int Sound, Vector3 At)> AmbientEmitters(IEnumerable<Sadk.Formats.Map.Ambient> ambients,
        Func<Sadk.Formats.Map.Cell, Vector3> cellCentre) =>
        ambients.Select(a => (a.Type, cellCentre(a.Cell) with { Y = 0f }));

    /// <summary>
    /// The map's ambient emitters join the engine's audio once the match's world is shown (<see cref="AmbientEmitters"/>). The
    /// remake keeps no ambient list of its own in the simulation or its saves: a match and a loaded save both take the map's
    /// records [inferred: the original saves the list, but nothing in a match changes it; <c>Ambients::Add</c> S 00536f40 is
    /// called by the map editor and a debug tool only]. <see cref="Close"/> removes them (<c>Ambients::Clear</c> S 00536a70).
    /// </summary>
    public void PlaceAmbients(IEnumerable<Sadk.Formats.Map.Ambient> ambients, Func<Sadk.Formats.Map.Cell, Vector3> cellCentre)
    {
        if (audio is null || closed) return;
        foreach (var (sound, at) in AmbientEmitters(ambients, cellCentre))
        {
            audio.AddEmitter(sound, at);
            Ambients++;
        }
    }

    /// <summary>
    /// The ambient emitters placed.
    /// </summary>
    public int Ambients { get; private set; }

    void Paused(bool paused)
    {
        if (paused) audio?.PauseAll();
        else audio?.ResumeAll();
    }

    public override void _Process(double delta)
    {
        if (audio is null || closed) return;
        // Scene::GetListenerTransform S 00681c10: eye and look direction of the camera, the ground under the eye
        if (camera.IsInsideTree())
        {
            var eye = camera.GlobalPosition;
            var look = -camera.GlobalBasis.Z;
            var (position, forward, up) = AudioMath.Listener(eye, look, ground(eye.X, eye.Z));
            audio.SetListener(position, forward, up);
        }
        // GameMusic_Update S 0078c220: while the tick counter is not −1
        var world = host.World;
        if (music is not null && world.Tick != -1 && world.View<IPlayersView>() is { } players)
            music.Update(players, local, world.View<IFightListView>(), (float)host.Clock.NextTickTime);
    }

    /// <summary>
    /// The match ends: the playlist is reset (the music fades out), the game screen is closed for the menu's music, the
    /// world's emitters go (<c>Ambients::Clear</c> S 00536a70 through the observer's slot 1), the listener and the game speed
    /// go back. Effects still playing end by themselves.
    /// </summary>
    public void Close()
    {
        if (closed || audio is null) return;
        closed = true;
        match.PauseChanged -= Paused;
        audio.Playlist.Reset();
        audio.MenuMusic.GameScreenOpen = false;
        audio.System.Emitters.Clear();
        audio.ClearListener();
        audio.GameSpeed = () => 1f;
    }
}
