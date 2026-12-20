using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The music of a match, <c>GameMusicState</c> (<c>nGame::System +0x61c</c>, 0x14; sadk-resurrected <c>docs/sim/audio.md</c> §3.6):
/// the playlist gets the local player's tribe's tracks at the start, and another tribe's when the local player first sees one
/// of its players; while the local player is involved in a fight the battle loop is forced over the playlist, and released 20
/// seconds after the last involvement (<c>audio.battleMusic</c>, <see cref="IBattleMusicRule"/>). It reads the simulation only through the engine's views
/// (<see cref="IPlayerContactsView"/>, <see cref="IFightListView"/>) and runs in the presentation's frame (<see cref="MatchAudio"/>);
/// the battle loop and its hold are data (the music document's <c>&lt;Battle&gt;</c>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class GameMusicState
{
    /// <summary>
    /// The player slots the original keeps flags for (<c>tribeTracksAdded[8]</c>); a player table of more slots is read up to
    /// its own count.
    /// </summary>
    public const int Slots = 8;

    readonly SoundSystem sound;

    /// <param name="sound">the sound system whose playlist it fills</param>
    /// <param name="battleSound">the record forced while fighting (the music document's <c>&lt;Battle sound&gt;</c>; 0x41ed5533 in
    /// S 0078c0e0), −1 for none</param>
    /// <param name="hold">the seconds the battle loop holds after the last involvement (20.0, S 0078c0e0), on the clock the caller
    /// gives as <c>now</c>: real time in the game (<see cref="MatchAudio"/>; the original counts simulation seconds)</param>
    public GameMusicState(SoundSystem sound, int battleSound, float hold)
    {
        this.sound = sound;
        BattleSound = battleSound;
        Hold = hold;
    }

    /// <summary>
    /// The battle loop's record.
    /// </summary>
    public int BattleSound { get; }

    /// <summary>
    /// The battle loop's hold in seconds of the clock given as <c>now</c> (real time in the game).
    /// </summary>
    public float Hold { get; }

    /// <summary>
    /// <c>+0x00</c>.
    /// </summary>
    public bool Initialized { get; private set; }

    /// <summary>
    /// <c>+0x01</c>: the tribe of the player in this slot has its tracks in the playlist. Per match here: the original zeroes it
    /// only in its constructor (S 0078c0a0), so from a second match of one run on a slot seen before would keep its tribe out
    /// of the rotation (audio.md §7) [inferred: whether that object lives per run is open].
    /// </summary>
    public bool[] TribeTracksAdded { get; private set; } = new bool[Slots];

    /// <summary>
    /// <c>+0x0c</c>: simulation seconds until which the battle loop holds.
    /// </summary>
    public float BattleMusicUntil { get; private set; }

    /// <summary>
    /// <c>+0x10</c>.
    /// </summary>
    public bool BattleMusicActive { get; private set; }

    /// <summary>
    /// <c>GameMusic_Init</c> S 0078c2b0 (the end of <c>nGame::System::BuildWorld</c>): with a local player, its tribe's tracks
    /// and its slot marked; the battle state cleared; one update.
    /// </summary>
    /// <param name="facts">what the music needs of the world (<see cref="MusicFacts"/>)</param>
    /// <param name="local">the local player's slot, −1 for none</param>
    /// <param name="now">the time of the battle loop's hold in seconds: real time in the game (<see cref="MatchAudio"/>); the original
    /// gives the simulation time (<c>g_pGameSystem.nextTickTime</c>)</param>
    public void Init(MusicFacts facts, int local, float now)
    {
        if (TribeTracksAdded.Length < facts.Slots) TribeTracksAdded = new bool[facts.Slots];
        if (HasLocal(facts, local))
        {
            AddTribeTracks(facts.Tribes[local]);
            TribeTracksAdded[local] = true;
        }
        BattleMusicUntil = 0f;
        Initialized = true;
        BattleMusicActive = false;
        Update(facts, local, now);
    }

    /// <summary>
    /// <see cref="Init(MusicFacts, int, float)"/> with the facts read at once from views the caller holds.
    /// </summary>
    /// <param name="players">the player table's view</param>
    /// <param name="local">the local player's slot, −1 for none</param>
    /// <param name="fights">the fight list's view (null: no fights)</param>
    /// <param name="now">the time of the battle loop's hold in seconds: real time in the game (<see cref="MatchAudio"/>); the original
    /// gives the simulation time (<c>g_pGameSystem.nextTickTime</c>)</param>
    [ReadsWorld]
    public void Init(IPlayerContactsView players, int local, IFightListView? fights, float now) =>
        Init(MusicFacts.Read(players, local, fights, null), local, now);

    /// <summary>
    /// <c>GameMusic_Update</c> S 0078c220, each frame of a running match: the tribe of each player the local player has spotted
    /// joins the rotation once, in slot order; then the battle loop.
    /// </summary>
    public void Update(MusicFacts facts, int local, float now)
    {
        if (!HasLocal(facts, local)) return;
        for (int i = 0; i < Math.Min(facts.Slots, TribeTracksAdded.Length); i++)
        {
            if (!facts.Spotted[i] || TribeTracksAdded[i]) continue;
            AddTribeTracks(facts.Tribes[i]);
            TribeTracksAdded[i] = true;
        }
        UpdateBattleMusic(facts.Fighting, now);
    }

    /// <summary>
    /// <see cref="Update(MusicFacts, int, float)"/> with the facts read at once from views the caller holds.
    /// </summary>
    [ReadsWorld]
    public void Update(IPlayerContactsView players, int local, IFightListView? fights, float now) =>
        Update(MusicFacts.Read(players, local, fights, null), local, now);

    /// <summary>
    /// <c>GameMusicState::UpdateBattleMusic</c> S 0078c0e0: involved, the battle loop is forced when the hold has run out and no
    /// other group is forced, and the hold is renewed in any case; not involved, an active battle loop is released (only if
    /// it is still the forced group) once the hold has run out.
    /// </summary>
    [ReadsWorld]
    public void UpdateBattleMusic(int local, IFightListView? fights, float now) => UpdateBattleMusic(fights?.IsPlayerInvolved(local) == true, now);

    /// <summary>
    /// <see cref="UpdateBattleMusic(int, IFightListView, float)"/> from whether the local player is involved in a fight: the
    /// frame's step is <c>audio.battleMusic</c>'s (<see cref="IBattleMusicRule"/>), the forced group set or released and the
    /// state kept as it says.
    /// </summary>
    public void UpdateBattleMusic(bool involved, float now)
    {
        if (!sound.Enabled) return;
        var step = sound.Rules.BattleMusic.Step(new BattleMusicQuery(involved, now, BattleMusicUntil, BattleMusicActive,
            sound.Playlist.ForcedGroup, BattleSound, Hold));
        if (step.Force) sound.Playlist.SetForcedGroup(BattleSound);
        if (step.Release) sound.Playlist.ClearForcedGroup();
        BattleMusicActive = step.Active;
        BattleMusicUntil = step.Until;
    }

    /// <summary>
    /// <c>GameMusic_AddTribeTracks</c> S 0078c180: every music record of the tribe, in id order, into the playlist.
    /// </summary>
    void AddTribeTracks(int tribe)
    {
        if (!sound.Enabled) return;
        foreach (var r in sound.Library.Records)
            if (r.Type == SoundType.Music && r.MusicTribe == tribe) sound.Playlist.AddTrack(r.Id);
    }

    /// <summary>
    /// Every tribe's music (the records of type Music with a tribe, in id order) into the playlist, for a screen that shows a
    /// world with no local player but plays the game's music: the map editor, whose world sets no player up (the maintainer,
    /// 2026-12-10: the game's music in the editor, not the menu's). The playlist's first track fades the menu's theme out. The
    /// original has no such screen (its editor runs inside a match).
    /// </summary>
    public void AddEveryTribe()
    {
        if (!sound.Enabled) return;
        foreach (var r in sound.Library.Records)
            if (r.Type == SoundType.Music && r.MusicTribe >= 0) sound.Playlist.AddTrack(r.Id);
    }

    // PlayerTable_HasActiveType2 and FindLocalPlayer: a local human player exists
    bool HasLocal(MusicFacts facts, int local) => local >= 0 && local < Math.Min(facts.Slots, TribeTracksAdded.Length) && facts.LocalActive;
}

/// <summary>
/// What the match's music needs of the world (<see cref="MusicQuestion"/>): plain values, filled again with every answer.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MusicFacts
{
    /// <summary>
    /// The player table is there (<see cref="IPlayerContactsView"/>); without it the music is not updated.
    /// </summary>
    public bool Known;

    /// <summary>
    /// The player table's slots.
    /// </summary>
    public int Slots;

    /// <summary>
    /// The local player's slot is in the table and active.
    /// </summary>
    public bool LocalActive;

    /// <summary>
    /// Per slot: the local player has spotted its player.
    /// </summary>
    public bool[] Spotted = Array.Empty<bool>();

    /// <summary>
    /// Per slot: its tribe's id as <c>SoundRecord.MusicTribe</c> holds it (<c>Player +0x44</c>), −1 for none.
    /// </summary>
    public int[] Tribes = Array.Empty<int>();

    /// <summary>
    /// The local player is involved in a fight (<see cref="IFightListView.IsPlayerInvolved"/>).
    /// </summary>
    public bool Fighting;

    /// <summary>
    /// The facts as the views answer now, filled into <paramref name="into"/> or a new object.
    /// </summary>
    [ReadsWorld]
    public static MusicFacts Read(IPlayerContactsView players, int local, IFightListView? fights, MusicFacts? into)
    {
        var f = into ?? new MusicFacts();
        f.Known = true;
        f.Slots = players.Slots;
        if (f.Spotted.Length != f.Slots)
        {
            f.Spotted = new bool[f.Slots];
            f.Tribes = new int[f.Slots];
        }
        bool inTable = local >= 0 && local < f.Slots;
        f.LocalActive = inTable && players.IsActive(local);
        for (int i = 0; i < f.Slots; i++)
        {
            f.Spotted[i] = inTable && players.HasSpotted(local, i);
            f.Tribes[i] = players.TribeOf(i)?.Id ?? -1;
        }
        f.Fighting = fights?.IsPlayerInvolved(local) == true;
        return f;
    }
}

/// <summary>
/// The match's music question, watched for as long as the match's audio stands (docs/remake/sim-boundary.md §4.4): whom the
/// local player has spotted, the slots' tribes and whether he is in a fight.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MusicQuestion(int Local) : IWorldRefill<MusicFacts>
{
    /// <inheritdoc/>
    public MusicFacts Answer(IWorldView live, MusicFacts? into)
    {
        if (live.View<IPlayerContactsView>() is { } players) return MusicFacts.Read(players, Local, live.View<IFightListView>(), into);
        var none = into ?? new MusicFacts();
        none.Known = false;
        return none;
    }
}
