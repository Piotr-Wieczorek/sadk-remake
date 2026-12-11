using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Presentation.Audio;

/// <summary>
/// The music of a match, <c>GameMusicState</c> (<c>nGame::System +0x61c</c>, 0x14; sadk-resurrected <c>docs/sim/audio.md</c> §3.6):
/// the playlist gets the local player's tribe's tracks at the start, and another tribe's when the local player first sees one
/// of its players; while the local player is involved in a fight the battle loop is forced over the playlist, and released 20
/// seconds of simulation time after the last involvement. It reads the simulation only through the engine's views
/// (<see cref="IPlayerContactsView"/>, <see cref="IFightListView"/>) and runs in the presentation's frame (<see cref="MatchAudio"/>);
/// the battle loop and its hold are data (the music document's <c>&lt;Battle&gt;</c>).
/// </summary>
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
    /// <param name="hold">the seconds of simulation time the battle loop holds after the last involvement (20.0, S 0078c0e0)</param>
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
    /// The battle loop's hold in simulation seconds.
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
    /// <param name="players">the player table's view</param>
    /// <param name="local">the local player's slot, −1 for none</param>
    /// <param name="fights">the fight list's view (null: no fights)</param>
    /// <param name="now">the simulation time (<c>g_pGameSystem.nextTickTime</c>)</param>
    public void Init(IPlayerContactsView players, int local, IFightListView? fights, float now)
    {
        if (TribeTracksAdded.Length < players.Slots) TribeTracksAdded = new bool[players.Slots];
        if (HasLocal(players, local))
        {
            AddTribeTracks(TribeOf(players, local));
            TribeTracksAdded[local] = true;
        }
        BattleMusicUntil = 0f;
        Initialized = true;
        BattleMusicActive = false;
        Update(players, local, fights, now);
    }

    /// <summary>
    /// <c>GameMusic_Update</c> S 0078c220, each frame of a running match: the tribe of each player the local player has spotted
    /// joins the rotation once, in slot order; then the battle loop.
    /// </summary>
    public void Update(IPlayerContactsView players, int local, IFightListView? fights, float now)
    {
        if (!HasLocal(players, local)) return;
        for (int i = 0; i < Math.Min(players.Slots, TribeTracksAdded.Length); i++)
        {
            if (!players.HasSpotted(local, i) || TribeTracksAdded[i]) continue;
            AddTribeTracks(TribeOf(players, i));
            TribeTracksAdded[i] = true;
        }
        UpdateBattleMusic(local, fights, now);
    }

    /// <summary>
    /// <c>GameMusicState::UpdateBattleMusic</c> S 0078c0e0: involved, the battle loop is forced when the hold has run out and no
    /// other group is forced, and the hold is renewed in any case; not involved, an active battle loop is released (only if
    /// it is still the forced group) once the hold has run out.
    /// </summary>
    public void UpdateBattleMusic(int local, IFightListView? fights, float now)
    {
        if (!sound.Enabled) return;
        if (fights?.IsPlayerInvolved(local) == true)
        {
            if (BattleMusicUntil < now && sound.Playlist.ForcedGroup == -1)
            {
                sound.Playlist.SetForcedGroup(BattleSound);
                BattleMusicActive = true;
            }
            BattleMusicUntil = now + Hold;
            return;
        }
        if (BattleMusicActive && BattleMusicUntil < now)
        {
            if (sound.Playlist.ForcedGroup == BattleSound) sound.Playlist.ClearForcedGroup();
            BattleMusicActive = false;
        }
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
    bool HasLocal(IPlayerContactsView players, int local) => local >= 0 && local < Math.Min(players.Slots, TribeTracksAdded.Length) && players.IsActive(local);

    // Player +0x44 tribeId: the tribe's original id, as SoundRecord.MusicTribe holds it
    static int TribeOf(IPlayerContactsView players, int slot) => players.TribeOf(slot)?.Id ?? -1;
}
