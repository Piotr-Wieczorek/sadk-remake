using Godot;
using Core.Game.Rendering.Audio;
using Sadk.Engine.Content;
using Sadk.Presentation.Audio;

namespace Sadk.Tests.Audio;

/// <summary>
/// The audio's opened decisions (docs/remake/mod-api.md api-37): each base implementation of core.game answers as the code did
/// before the decision became a presentation rule, over recorded inputs (the boundaries the original's code tests, and a
/// seeded spread around them). The old code is kept here, as it stood, as the oracle.
/// </summary>
public sealed class AudioRuleEquivalenceTests
{
    // ── the old code, as it stood before the rules ──

    // AudioMath.Audible (Play3D S 0056a2f0 steps 2 and 3)
    static bool OldAudible(SoundRecord record, Vector3 listener, Vector3 position, float gameSpeed)
    {
        if (!(gameSpeed <= 3f) && !record.Looping) return false;
        float dx = listener.X - position.X, dy = listener.Y - position.Y, dz = listener.Z - position.Z;
        return dz * dz + dy * dy + dx * dx < record.AudibleDistanceSq;
    }

    // AudioMath.EmitterTarget (SoundEmitterManager::UpdateChannelVolume S 0056bab0)
    static float OldEmitterTarget(float distance2D, int volume, Vector3 listener, Vector3 emitter)
    {
        float dx = listener.X - emitter.X, dy = listener.Y - emitter.Y, dz = listener.Z - emitter.Z;
        float r = distance2D;
        float sq = dz * dz + dx * dx + 0f;
        float near = (r + r - MathF.Sqrt(sq)) / r;
        if (!(near <= 1f)) near = 1f;
        float height = 1f - MathF.Abs(dy) / 80f;
        if (!(0f <= height)) height = 0f;
        return AudioMath.Trunc(near * height * volume);
    }

    // AudioMath.EffectGain (S 0056d8d0), AudioMath.EmitterGain (S 0056bab0), AudioMath.MusicTarget (S 0056ec40)
    static float OldEffectGain(SoundRecord record, bool ducked) =>
        AudioMath.Trunc(record.Volume * (ducked && record.Type == SoundType.Sound ? 0.25f : 1f)) / AudioMath.VolumeSteps;

    static float OldEmitterGain(float current, bool ducked) => AudioMath.Trunc(AudioMath.Trunc(current) * (ducked ? 0.25f : 1f)) / AudioMath.VolumeSteps;

    static float OldMusicTarget(bool current, int volume, bool ducked) => current ? (ducked ? volume / 4 : volume) : 0f;

    // SoundPlaylist::Update S 0056e190: the records it starts in turn, from its maps and draws
    static List<int> OldPicks(SortedDictionary<int, List<int>> melodies, SortedDictionary<int, List<int>> percussion, Random random, int updates)
    {
        var played = new List<int>();
        bool pickNewGroup = true;
        int currentGroup = -1;
        for (int u = 0; u < updates; u++)
        {
            if (pickNewGroup)
            {
                if (melodies.Count == 0) continue;
                var (tribe, group) = melodies.ElementAt(random.Next(melodies.Count));
                played.Add(group[random.Next(group.Count)]);
                currentGroup = tribe;
                pickNewGroup = false;
                continue;
            }
            if (percussion.TryGetValue(currentGroup, out var beat)) played.Add(beat[random.Next(beat.Count)]);
            pickNewGroup = true;
        }
        return played;
    }

    // GameMusicState::UpdateBattleMusic S 0078c0e0 over a forced group of the playlist's
    sealed class OldBattle(int battleSound, float hold)
    {
        public float Until;
        public bool Active;
        public int Forced = -1;

        public void Update(bool involved, float now)
        {
            if (involved)
            {
                if (Until < now && Forced == -1)
                {
                    if (Forced != battleSound) Forced = battleSound;
                    Active = true;
                }
                Until = now + hold;
                return;
            }
            if (Active && Until < now)
            {
                if (Forced == battleSound) Forced = -1;
                Active = false;
            }
        }
    }

    // ── recorded inputs ──

    static readonly float[] Speeds = { 0f, 1f, 2f, 2.999f, 3f, 3.0001f, 5f, 20f, float.NaN };

    static IEnumerable<SoundRecord> Records()
    {
        foreach (bool looping in new[] { false, true })
            foreach (float min in new[] { 0f, 0.1f, 1f, 3f, 15f })
                yield return new SoundRecord { Id = 1, Name = "r", Looping = looping, MinDistance3D = min, AudibleDistanceSq = 30 * min * 30 * min };
        yield return new SoundRecord { Id = 2, Name = "never set" };
    }

    static IEnumerable<(Vector3 Listener, Vector3 At)> Places()
    {
        var random = new Random(37);
        yield return (Vector3.Zero, Vector3.Zero);
        yield return (Vector3.Zero, new Vector3(450f, 0, 0));
        yield return (Vector3.Zero, new Vector3(449.99f, 0, 0));
        yield return (new Vector3(10, 20, 30), new Vector3(10, 20, 30.99f));
        yield return (new Vector3(-float.MaxValue, -float.MaxValue, -float.MaxValue), Vector3.Zero);
        for (int i = 0; i < 400; i++)
            yield return (new Vector3(R(random, 600), R(random, 120), R(random, 600)), new Vector3(R(random, 600), R(random, 40), R(random, 600)));
    }

    static float R(Random random, float range) => (float)(random.NextDouble() * 2 - 1) * range;

    [Fact]
    public void TheBaseAudibilityAnswersAsTheOldCode()
    {
        var rule = new CoreGameAudible();
        var resolved = AudioKit.Rules.Audible;
        int cases = 0, audible = 0;
        foreach (var record in Records())
            foreach (var (listener, at) in Places())
                foreach (float speed in Speeds)
                {
                    bool old = OldAudible(record, listener, at, speed);
                    var query = new AudibleQuery(record, listener, at, speed);
                    Assert.Equal(old, rule.Audible(query));
                    Assert.Equal(old, resolved.Audible(query));
                    cases++;
                    if (old) audible++;
                }
        // the inputs reach both answers
        Assert.True(audible > 100 && cases - audible > 100, $"{audible} of {cases} audible");
    }

    [Fact]
    public void TheBaseEmitterTargetAnswersAsTheOldCode()
    {
        var rule = new CoreGameEmitterTarget();
        int cases = 0, heard = 0;
        foreach (float distance in new[] { 0.5f, 10f, 25f, 50f, 140f })
            foreach (int volume in new[] { 0, 1, 64, 200, 255 })
                foreach (var (listener, at) in Places())
                {
                    var record = new SoundRecord { Id = 3, Name = "wind", Type = SoundType.Ambient, Volume = volume, Distance2D = distance };
                    float old = OldEmitterTarget(distance, volume, listener, at);
                    float now = rule.Target(new EmitterTargetQuery(record, listener, at));
                    Assert.True(old.Equals(now), $"{old} != {now} at {listener} {at} r={distance} v={volume}");
                    Assert.Equal(old, AudioKit.Rules.EmitterTarget.Target(new EmitterTargetQuery(record, listener, at)));
                    cases++;
                    if (old > 0) heard++;
                }
        Assert.True(heard > 50 && cases - heard > 50, $"{heard} of {cases} above 0");
    }

    [Fact]
    public void TheBaseDuckingGivesTheOldGains()
    {
        var rule = new CoreGameDucking();
        foreach (var type in new[] { SoundType.Ambient, SoundType.Music, SoundType.Gui, SoundType.Sound })
            foreach (int volume in Enumerable.Range(0, 256))
            {
                var record = new SoundRecord { Id = 4, Name = "v", Type = type, Volume = volume };
                // an effect as it starts while ducked
                Assert.Equal(OldEffectGain(record, true), rule.Volume(new DuckingQuery(SoundPlayerKind.Effect, record, volume)) / AudioMath.VolumeSteps);
                // the current track's target while ducked
                Assert.Equal(OldMusicTarget(true, volume, true), rule.Volume(new DuckingQuery(SoundPlayerKind.Music, record, volume)));
            }
        // an emitter channel's faded volume while ducked, between whole steps too
        var random = new Random(5);
        for (int i = 0; i < 2000; i++)
        {
            float current = i < 256 ? i : (float)(random.NextDouble() * 255);
            float volume = AudioMath.Trunc(current);
            Assert.Equal(OldEmitterGain(current, true), rule.Volume(new DuckingQuery(SoundPlayerKind.Emitter, null, volume)) / AudioMath.VolumeSteps);
        }
        // the players the original never ducks are left as they are
        foreach (var player in new[] { SoundPlayerKind.Interface, SoundPlayerKind.Voice, SoundPlayerKind.Loop })
            Assert.Equal(200f, rule.Volume(new DuckingQuery(player, null, 200f)));
    }

    [Fact]
    public void TheBaseTrackPickDrawsAsTheOldPlaylist()
    {
        var rule = new CoreGameTrackPick();
        var shapes = new (int Tribe, int[] Melodies, int[] Beats)[][]
        {
            new[] { (3, new[] { 30 }, new[] { 31 }) },
            new[] { (1, new[] { 10, 11 }, new[] { 12 }), (2, new[] { 20 }, Array.Empty<int>()), (5, new[] { 50, 51, 52 }, new[] { 53, 54 }) },
            new[] { (0, new[] { 1, 1, 2 }, new[] { 3, 3 }), (7, new[] { 70 }, new[] { 71, 72, 73 }) },
            // ids and tribes as the registry makes them: hashes, negative as often as not
            new[] { (1233124771, new[] { unchecked((int)0xf3451a43), unchecked((int)0x88795c63) }, new[] { unchecked((int)0x9c700243) }),
                    (-5, new[] { -7 }, new[] { -9, -11 }) },
            Array.Empty<(int, int[], int[])>(),
        };
        foreach (var shape in shapes)
            foreach (int seed in new[] { 1, 2, 3, 17, 4242 })
            {
                var melodies = new SortedDictionary<int, List<int>>();
                var percussion = new SortedDictionary<int, List<int>>();
                foreach (var (tribe, m, b) in shape)
                {
                    if (m.Length > 0) melodies[tribe] = m.ToList();
                    if (b.Length > 0) percussion[tribe] = b.ToList();
                }
                var old = OldPicks(melodies, percussion, new Random(seed), 60);
                // the rule asked as the playlist asks it, from one draw stream
                var random = new Random(seed);
                var played = new List<int>();
                bool melody = true;
                int group = -1;
                for (int u = 0; u < 60; u++)
                {
                    var pick = rule.Pick(new TrackPickQuery(melody, group, melodies, percussion, random));
                    if (melody)
                    {
                        if (pick.Record == -1) continue;
                        played.Add(pick.Record);
                        group = pick.Tribe;
                        melody = false;
                        continue;
                    }
                    if (pick.Record != -1) played.Add(pick.Record);
                    melody = true;
                }
                Assert.Equal(old, played);
            }
    }

    [Fact]
    public void ThePlaylistPlaysRecordsWhoseIdsAreNegative()
    {
        // the registry's ids are hashes of the keys (Scots Music 0xf3451a43 under the tribe key 1233124771): the playlist's
        // rotation runs over them as over any other
        int melody = unchecked((int)0xf3451a43), beat = unchecked((int)0x9c700243);
        var library = new SoundLibrary(new[]
        {
            new SoundRecord { Id = melody, Key = "music_scots", Name = "Scots Music", Type = SoundType.Music, Volume = 255, MusicTribe = 1233124771, Files = new[] { "scots.ogg" } },
            new SoundRecord { Id = beat, Key = "music_scots_beat", Name = "Scots Beat", Type = SoundType.Music, Volume = 255, MusicTribe = 1233124771, Percussion = true, Files = new[] { "beat.ogg" } },
        }.OrderBy(r => r.Id), r => r);
        var output = new AudioTests.FakeOutput();
        var system = new SoundSystem(library, output, AudioKit.Rules, new Random(1));
        var started = new List<int>();
        system.OnStarted(e => { if (e.Player == SoundPlayerKind.Music) started.Add(e.Record); });
        system.Playlist.AddTrack(melody);
        system.Playlist.AddTrack(beat);
        for (int entry = 0; entry < library.Entries.Count; entry++) output.Durations[entry] = 2.5f;
        for (int frame = 0; frame < 4; frame++)
        {
            system.Update(0.6f);
            output.Frame();
        }
        Assert.Equal(new[] { melody, beat, melody, beat }, started);
    }

    [Fact]
    public void TheBaseBattleMusicStepsAsTheOldState()
    {
        var rule = new CoreGameBattleMusic();
        foreach (int seed in new[] { 1, 9, 23 })
            foreach (int battle in new[] { 0x41ed5533, -1 })
            {
                var random = new Random(seed);
                var old = new OldBattle(battle, 20f);
                float until = 0f;
                bool active = false;
                int forced = -1;
                float now = 0f;
                for (int frame = 0; frame < 4000; frame++)
                {
                    now += (float)random.NextDouble() * 0.5f;
                    // stretches of fighting and of peace, and now and then another group forced over the playlist (a briefing)
                    bool involved = (frame / 37) % 3 == 1 || random.Next(50) == 0;
                    if (random.Next(400) == 0) { int other = forced == -1 ? 77 : -1; forced = other; old.Forced = other; }
                    old.Update(involved, now);
                    var step = rule.Step(new BattleMusicQuery(involved, now, until, active, forced, battle, 20f));
                    if (step.Force && forced != battle) forced = battle;
                    if (step.Release && forced != -1) forced = -1;
                    until = step.Until;
                    active = step.Active;
                    Assert.Equal(old.Forced, forced);
                    Assert.Equal(old.Active, active);
                    Assert.Equal(old.Until, until);
                }
            }
    }

    [Fact]
    public void ASoundSystemAsksTheRuleBeforeItDrawsAVariant()
    {
        var output = new AudioTests.FakeOutput();
        var library = new SoundLibrary(new[] { new SoundRecord { Id = 7, Name = "far", Type = SoundType.Sound, Files = new[] { "a.wav", "b.wav" }, AudibleDistanceSq = 100f } }, r => r);
        var b = AudioKit.Rules;
        var refusing = new SoundSystem(library, output, new AudioRules(new Never(), b.EmitterTarget, b.Ducking, b.PickTrack, b.BattleMusic), new Random(1));
        refusing.Play3D(7, Vector3.Zero);
        Assert.Empty(output.Channels);
        var base_ = new SoundSystem(library, output, AudioKit.Rules, new Random(1));
        base_.Play3D(7, Vector3.Zero);
        Assert.Single(output.Channels);
    }

    sealed class Never : IAudibleRule
    {
        public bool Audible(in AudibleQuery query) => false;
    }
}
