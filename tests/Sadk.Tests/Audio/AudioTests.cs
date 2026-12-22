using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Settings;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;
using Sadk.Presentation.Settings;
using Sadk.Tests.Lua;

namespace Sadk.Tests.Audio;

/// <summary>
/// The audio foundation against the original's numbers (sadk-resurrected docs/sim/audio.md): the volume defaults, the bus of each
/// category, the cut-off and attenuation of <c>Play3D</c>, the emitter formula and the nearest four, the interface sounds'
/// priority rule, the music's cross-fade, the playlist's order and the battle music of a match.
/// </summary>
public sealed class AudioTests
{
    // ── a mixer that records ──

    internal sealed class FakeOutput : ISoundOutput
    {
        public sealed class Ch
        {
            public int Entry;
            public string Bus = "";
            public float Gain = -1;
            public bool Paused = true, Ended, Fresh = true, LoopOff;
            public Vector3 Position;
        }

        public readonly Dictionary<int, Ch> Channels = new();
        public readonly List<int> Stopped = new();
        public readonly Dictionary<int, float> Durations = new();
        int next = 1;

        public int PlayEntry(int entry, string bus)
        {
            if (entry < 0) return -1;
            int id = next++;
            Channels[id] = new Ch { Entry = entry, Bus = bus };
            return id;
        }

        public int PlayFile(string path, string bus) => PlayEntry(1000, bus);
        public void SetGain(int channel, float gain) => Channels[channel].Gain = gain;
        public void SetPaused(int channel, bool paused) { if (Channels.TryGetValue(channel, out var c)) c.Paused = paused; }
        public void SetLoopOff(int channel) => Channels[channel].LoopOff = true;
        public void SetPosition(int channel, Vector3 position) => Channels[channel].Position = position;
        public bool IsPlaying(int channel) => Channels.TryGetValue(channel, out var c) && !c.Ended;
        public bool IsFresh(int channel) => Channels.TryGetValue(channel, out var c) && c.Fresh && !c.Ended;
        public void Stop(int channel) { if (Channels.Remove(channel)) Stopped.Add(channel); }
        public float Duration(int entry) => Durations.GetValueOrDefault(entry, 60f);
        public Vector3 ListenerPosition { get; set; }
        public void SetListener(Vector3 position, Vector3 forward, Vector3 up) => ListenerPosition = position;

        // the next frame: every channel has been mixed
        public void Frame() { foreach (var c in Channels.Values) c.Fresh = false; }
    }

    static SoundRecord Rec(int id, string name, SoundType type = SoundType.Sound, int volume = 255, int priority = 0, bool looping = false,
        float min = 1f, float audibleSq = 1f, float r = 10f, int tribe = -1, bool percussion = false, int files = 1, bool is3D = true) => new()
    {
        Id = id, Key = name, Name = name, Type = type, Volume = volume, Priority = priority, Looping = looping, MinDistance3D = min,
        AudibleDistanceSq = audibleSq, Distance2D = r, MusicTribe = tribe, Percussion = percussion, Is3D = is3D,
        Files = Enumerable.Range(0, files).Select(i => $"{name}_{i}.wav").ToArray(),
    };

    static (SoundSystem System, FakeOutput Output) System(params SoundRecord[] records)
    {
        var output = new FakeOutput();
        var library = new SoundLibrary(records.OrderBy(r => r.Id), reference => reference);
        return (new SoundSystem(library, output, AudioKit.Rules, new Random(1)), output);
    }

    [Fact]
    public void PlayingMusicAndAmbienceMakeNoGarbageBetweenChannelChanges()
    {
        var (sys, _) = System(Rec(1, "theme", SoundType.Music), Rec(2, "wind", SoundType.Ambient));
        sys.PlayMusicGroup(1);
        sys.Emitters.Add(2, Vector3.Zero);
        var mixer = new MixerChannels<object>(32, _ => { });
        mixer.Open(new object());
        void Frame()
        {
            sys.Update(0.01f);
            mixer.FreeEnded();
        }
        for (int i = 0; i < 20; i++) Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Frame();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Single(sys.Music.Channels);
        Assert.Single(sys.Emitters.Channels);
        Assert.Equal(0, bytes);
    }

    // ── settings and buses ──

    [Fact]
    public void TheVolumesDefaultToTheOriginals()
    {
        // Sound_ResetVolumesToDefaults S 0056a110: master 255 (1.0), music 0.3, the other categories 1.0
        var s = new AudioSettings();
        Assert.Equal((1f, 0.3f, 1f, 1f, 1f, 1f, true), (s.Master, s.Music, s.Effects, s.Ambience, s.Interface, s.Voice, s.MuteInBackground));
        var schema = SettingsSchema.Of<AudioSettings>();
        Assert.All(schema.Settings.Where(x => x.Type == typeof(float)), x => Assert.Equal((0d, 1d), (x.Min, x.Max)));
    }

    [Fact]
    public void AModsRouteTakesATypeToItsBusWhileItIsRegistered()
    {
        using var scope = new Sadk.Engine.Mods.RegistrySet("test");
        using var used = Sadk.Engine.Mods.RegistrySet.Use(scope);
        var mod = scope.For("mymod");
        using (mod.Register(AudioBuses.Routes, nameof(SoundType.Gui), "MyMod.Interface"))
        {
            Assert.Equal("MyMod.Interface", AudioBuses.OfType(SoundType.Gui));
            Assert.Equal(AudioBuses.Effects, AudioBuses.OfType(SoundType.Sound));
        }
        Assert.Equal(AudioBuses.Interface, AudioBuses.OfType(SoundType.Gui));
    }

    [Fact]
    public void EachCategoryHasItsBus()
    {
        // Play3D applies categoryVolume[prop.type] (S 0056d8d0); the original's indices 0..3
        Assert.Equal(AudioBuses.Ambience, AudioBuses.OfType(SoundType.Ambient));
        Assert.Equal(AudioBuses.Music, AudioBuses.OfType(SoundType.Music));
        Assert.Equal(AudioBuses.Interface, AudioBuses.OfType(SoundType.Gui));
        Assert.Equal(AudioBuses.Effects, AudioBuses.OfType(SoundType.Sound));
        // the players use their own category whatever the record's type: emitters 0, music 1, interface 2
        var (sys, output) = System(Rec(1, "steps"), Rec(2, "click", SoundType.Gui), Rec(3, "theme", SoundType.Music),
            Rec(4, "beach", SoundType.Ambient, volume: 64, r: 50), Rec(5, "uiMessage0", SoundType.Gui, volume: 200, priority: 200));
        sys.Play3D(1, Vector3.Zero);
        sys.PlayUiSound(5);
        sys.PlayMusicGroup(3);
        sys.Emitters.Add(4, Vector3.Zero);
        sys.Update(0.1f);
        sys.Voice.Play("game/language/de/voices/B1_1_2.ogg");
        sys.Update(0.25f);
        sys.Update(0.01f);
        var buses = output.Channels.Values.Select(c => c.Bus).Order().ToArray();
        Assert.Equal(new[] { AudioBuses.Ambience, AudioBuses.Effects, AudioBuses.Interface, AudioBuses.Music, AudioBuses.Voice }, buses);
        // the message list's notification is an interface sound at its record's volume (S 005f73e0 → S 0056f700)
        Assert.Equal(200 / 255f, output.Channels.Values.Single(c => c.Bus == AudioBuses.Interface).Gain, 5);
    }

    [Fact]
    public void TheMasterVolumeHas255Steps()
    {
        // SetSfxVolume S 0056a050: trunc(v × 255)
        Assert.Equal(127 / 255f, AudioMath.MasterGain(0.5f), 6);
        Assert.Equal(1f, AudioMath.MasterGain(1f));
        Assert.Equal(0f, AudioMath.MasterGain(-1f));
    }

    // ── Play3D ──

    [Fact]
    public void AnEffectStartsOnlyWithinThirtyTimesItsMinimumDistance()
    {
        // sn_set3DMinDistance(15) stores (15 × 30)² = 202500 (S 00555a40): heard below 450 units, on all three axes
        var r = Rec(1, "scythe", min: 15, audibleSq: 202500f);
        Assert.True(AudioMath.Audible(r, Vector3.Zero, new Vector3(449.9f, 0, 0), 1f));
        Assert.False(AudioMath.Audible(r, Vector3.Zero, new Vector3(450f, 0, 0), 1f));
        Assert.False(AudioMath.Audible(r, Vector3.Zero, new Vector3(300, 300, 200), 1f));
        // without sn_set3DMinDistance the cut-off stays 1.0 (S 00555a80): within one unit only
        var plain = Rec(2, "plain");
        Assert.True(AudioMath.Audible(plain, Vector3.Zero, new Vector3(0.99f, 0, 0), 1f));
        Assert.False(AudioMath.Audible(plain, Vector3.Zero, new Vector3(1, 0, 0), 1f));
        // faster than 3.0 only looping records start (UserProfile +0x24, S 0056a2f0)
        Assert.True(AudioMath.Audible(r, Vector3.Zero, Vector3.Zero, 3f));
        Assert.False(AudioMath.Audible(r, Vector3.Zero, Vector3.Zero, 3.01f));
        Assert.True(AudioMath.Audible(r with { Looping = true }, Vector3.Zero, Vector3.Zero, 5f));
    }

    [Fact]
    public void TheDistanceAttenuationIsFmodsRolloffOfFour()
    {
        // min / (min + 4 (d − min)); full up to the minimum distance
        Assert.Equal(1f, AudioMath.Attenuation(15, 1e9f, 10));
        Assert.Equal(1f, AudioMath.Attenuation(15, 1e9f, 15));
        Assert.Equal(0.2f, AudioMath.Attenuation(15, 1e9f, 30), 6);
        Assert.Equal(15f / (15 + 4 * 435), AudioMath.Attenuation(15, 1e9f, 450), 6);
    }

    [Fact]
    public void Play3DPlaysAVariantAtTheRecordsVolumeAndQuartersSoundsWhileDucked()
    {
        var (sys, output) = System(Rec(1, "steps", volume: 200, audibleSq: 1e6f, files: 10), Rec(2, "fire", SoundType.Ambient, volume: 200, audibleSq: 1e6f));
        sys.Play3D(1, new Vector3(5, 0, 0));
        var c = output.Channels.Values.Single();
        Assert.Equal((200 / 255f, false, new Vector3(5, 0, 0)), (c.Gain, c.Paused, c.Position));
        Assert.InRange(c.Entry, 0, 9);
        // SoundChannelEntry_ApplyVolume S 0056d8d0: × 0.25 for a Sound record while ducked, not for other types
        sys.SetDucking(true);
        sys.Play3D(1, Vector3.Zero);
        sys.Play3D(2, Vector3.Zero);
        var gains = output.Channels.Values.Skip(1).Select(x => x.Gain).ToArray();
        Assert.Equal(new[] { 50 / 255f, 200 / 255f }, gains);
        // out of reach: nothing
        int before = output.Channels.Count;
        sys.Play3D(1, new Vector3(2000, 0, 0));
        Assert.Equal(before, output.Channels.Count);
    }

    sealed class Source : ISoundSource
    {
        public Vector3 SoundPosition { get; set; }
    }

    [Fact]
    public void ATrackedEffectFollowsItsSourceAndALoopStopsWithIt()
    {
        var (sys, output) = System(Rec(1, "saw", looping: true, audibleSq: 1e6f), Rec(2, "hammer", audibleSq: 1e6f));
        var src = new Source { SoundPosition = new Vector3(1, 0, 0) };
        sys.Play3D(1, Vector3.Zero, src);
        sys.Play3D(2, Vector3.Zero, src);
        src.SoundPosition = new Vector3(4, 0, 2);
        sys.Update(0.016f);
        Assert.All(output.Channels.Values, c => Assert.Equal(new Vector3(4, 0, 2), c.Position));
        // RemoveSource S 0056dad0: the loop stops, the one-shot plays on where it was
        sys.RemoveSource(src);
        Assert.Single(output.Channels);
        Assert.Equal(2, sys.Effects.Entries.Single().Record.Id);
        Assert.Null(sys.Effects.Entries.Single().Source);
        // an ended channel leaves the list (ActiveChannels::Update S 0056d9b0)
        output.Channels.Values.Single().Ended = true;
        sys.Update(0.016f);
        Assert.Empty(sys.Effects.Entries);
    }

    [Fact]
    public void ThePausePausesEffectsEmittersAndVoiceButNotMusicOrInterface()
    {
        var (sys, output) = System(Rec(1, "steps", audibleSq: 1e6f), Rec(2, "theme", SoundType.Music), Rec(3, "click", SoundType.Gui),
            Rec(4, "beach", SoundType.Ambient, volume: 64, r: 50));
        sys.Play3D(1, Vector3.Zero);
        sys.PlayMusicGroup(2);
        sys.PlayUiSound(3);
        sys.Emitters.Add(4, Vector3.Zero);
        sys.Update(0.1f);
        sys.PauseAll();
        var paused = output.Channels.Values.Where(c => c.Paused).Select(c => c.Bus).Order().ToArray();
        Assert.Equal(new[] { AudioBuses.Ambience, AudioBuses.Effects }, paused);
        sys.ResumeAll();
        Assert.DoesNotContain(output.Channels.Values, c => c.Paused);
    }

    /// <summary>
    /// The map editor's hold of the world's ambient sounds (<see cref="SoundEmitterManager.Held"/>, while its object list plays one
    /// sound alone): the ambient channels pause, those started meanwhile start paused, the effects play on; the hold and the game's
    /// pause do not end each other.
    /// </summary>
    [Fact]
    public void AHoldSilencesTheAmbientSoundsApartFromThePause()
    {
        var (sys, output) = System(Rec(1, "steps", audibleSq: 1e6f), Rec(4, "beach", SoundType.Ambient, volume: 64, r: 50),
            Rec(5, "birds", SoundType.Ambient, volume: 64, r: 50));
        sys.Emitters.Add(4, Vector3.Zero);
        sys.Update(0.1f);
        sys.Emitters.Held = true;
        sys.Play3D(1, Vector3.Zero);
        sys.Emitters.Add(5, Vector3.Zero);
        sys.Update(0.1f);
        Assert.All(output.Channels.Values.Where(c => c.Bus == AudioBuses.Ambience), c => Assert.True(c.Paused));
        Assert.Equal(2, output.Channels.Values.Count(c => c.Bus == AudioBuses.Ambience));
        Assert.DoesNotContain(output.Channels.Values, c => c.Bus == AudioBuses.Effects && c.Paused);
        // the pause ends while held: still silent; the hold ends while paused: still paused
        sys.PauseAll();
        sys.ResumeAll();
        Assert.All(output.Channels.Values.Where(c => c.Bus == AudioBuses.Ambience), c => Assert.True(c.Paused));
        sys.PauseAll();
        sys.Emitters.Held = false;
        Assert.All(output.Channels.Values.Where(c => c.Bus == AudioBuses.Ambience), c => Assert.True(c.Paused));
        sys.ResumeAll();
        Assert.DoesNotContain(output.Channels.Values, c => c.Paused);
    }

    // ── emitters ──

    [Fact]
    public void TheEmitterVolumeIsFullWithinItsRadiusAndFadesToTwice()
    {
        // S 0056bab0 with distance2D 50 and volume 64 (the terrain ambients)
        Assert.Equal(64f, AudioMath.EmitterTarget(50, 64, new Vector3(30, 0, 40), Vector3.Zero));
        Assert.Equal(32f, AudioMath.EmitterTarget(50, 64, new Vector3(75, 0, 0), Vector3.Zero));
        Assert.Equal(0f, AudioMath.EmitterTarget(50, 64, new Vector3(100, 0, 0), Vector3.Zero));
        // no lower clamp beyond twice the radius
        Assert.Equal(-32f, AudioMath.EmitterTarget(50, 64, new Vector3(125, 0, 0), Vector3.Zero));
        // the height fades over 80 units
        Assert.Equal(32f, AudioMath.EmitterTarget(50, 64, new Vector3(0, 40, 0), Vector3.Zero));
        Assert.Equal(0f, AudioMath.EmitterTarget(50, 64, new Vector3(0, 90, 0), Vector3.Zero));
        // the listener at −FLT_MAX (a channel fading out): a NaN, taken as 0 (the branch without SSE2 of __ftol2 S 006f2af0)
        var far = new Vector3(-float.MaxValue, -float.MaxValue, -float.MaxValue);
        Assert.Equal(0f, AudioMath.EmitterTarget(50, 64, far, Vector3.Zero));
        // RampTowardTarget S 0056f8f0 at 255 per second
        Assert.Equal(25.5f, AudioMath.Ramp(0, 64, 255, 0.1f), 4);
        Assert.Equal(64f, AudioMath.Ramp(60, 64, 255, 0.1f));
        Assert.Equal(38.5f, AudioMath.Ramp(64, 0, 255, 0.1f), 4);
    }

    [Fact]
    public void TheNearestFourDistinctSoundsPlay()
    {
        var records = Enumerable.Range(1, 6).Select(i => Rec(i, $"amb{i}", SoundType.Ambient, volume: 64, r: 50)).ToArray();
        var (sys, output) = System(records);
        // six sounds at 10, 20, ..., 60 units, and a second emitter of sound 1 farther away
        for (int i = 1; i <= 6; i++) sys.Emitters.Add(i, new Vector3(i * 10, 0, 0));
        sys.Emitters.Add(1, new Vector3(500, 0, 0));
        sys.Update(1f);
        Assert.Equal(4, output.Channels.Count);
        var playing = sys.Emitters.Emitters.Where(e => e.Channel != -1).Select(e => (e.Record.Id, (int)e.Position.X)).Order().ToArray();
        Assert.Equal(new[] { (1, 10), (2, 20), (3, 30), (4, 40) }, playing);
        // a full second ramps to the target (64 within the radius)
        Assert.All(sys.Emitters.Channels, c => Assert.Equal(64f, c.Current));

        // the listener moves next to sounds 5 and 6: 1 and 2 fall out of the nearest four and fade; the four channels counted
        // before the start step keep 5 and 6 waiting (S 0056d2e0 reads the count once)
        output.ListenerPosition = new Vector3(60, 0, 0);
        sys.Update(0.1f);
        Assert.Equal(4, output.Channels.Count);
        Assert.Equal(2, sys.Emitters.Channels.Count(c => c.Target == 0f && c.Current > 0f));
        // freed once silent (64 at 255 per second), then both start in one frame
        for (int i = 0; i < 12; i++) sys.Update(0.1f);
        Assert.Equal(4, output.Channels.Count);
        var now = sys.Emitters.Emitters.Where(e => e.Channel != -1).Select(e => e.Record.Id).Order().ToArray();
        Assert.Equal(new[] { 3, 4, 5, 6 }, now);
    }

    [Fact]
    public void AnEmitterTakesOverTheChannelOfItsSound()
    {
        var (sys, output) = System(Rec(1, "water", SoundType.Ambient, volume: 64, r: 50));
        sys.Emitters.Add(1, new Vector3(10, 0, 0));
        sys.Emitters.Add(1, new Vector3(-30, 0, 0));
        sys.Update(1f);
        int channel = output.Channels.Keys.Single();
        Assert.Equal(10f, sys.Emitters.Emitters.Single(e => e.Channel == channel).Position.X);
        // the other one becomes the nearest: it claims the channel without a restart
        output.ListenerPosition = new Vector3(-30, 0, 0);
        sys.Update(0.1f);
        Assert.Equal(channel, output.Channels.Keys.Single());
        Assert.Equal(-30f, sys.Emitters.Emitters.Single(e => e.Channel == channel).Position.X);
        // removed with its channel (RemoveEmitter S 0056d270)
        sys.Emitters.Remove(1, new Vector3(-30, 0, 0.1f));
        Assert.Empty(output.Channels);
        Assert.Single(sys.Emitters.Emitters);
    }

    // ── interface sounds ──

    [Fact]
    public void OfTheInterfaceSoundsOfOneFrameTheHighestPriorityPlays()
    {
        // UiSoundPlayer::Play S 0056f700: clicks 100, messages 200 (sounds.lua)
        var (sys, output) = System(Rec(1, "uiClick0", SoundType.Gui, 190, 100, is3D: false), Rec(2, "uiMessage0", SoundType.Gui, 200, 200, is3D: false));
        sys.PlayUiSound(1);
        sys.PlayUiSound(2);
        Assert.Equal(2, output.Channels.Values.Single().Entry + 1);
        Assert.True(output.Channels.Values.Single().LoopOff);
        // the message first: the click of the same frame is dropped
        output.Channels.Clear();
        sys.Ui.StopAll();
        sys.PlayUiSound(2);
        sys.PlayUiSound(1);
        Assert.Single(output.Channels);
        // in the next frame both play
        output.Frame();
        sys.PlayUiSound(1);
        Assert.Equal(2, output.Channels.Count);
        // equal priorities: the first stays
        sys.Ui.StopAll();
        output.Channels.Clear();
        sys.PlayUiSound(1);
        sys.PlayUiSound(1);
        Assert.Single(output.Channels);
    }

    // ── music ──

    /// <summary>
    /// <paramref name="seconds"/> of frames at 64 a second, a frame rate whose fade steps are whole volume steps (4 a frame);
    /// a fade's step is at most a thirtieth of a second (<see cref="AudioMath.FadeStep"/>), so a test that means a time of
    /// running steps it in frames.
    /// </summary>
    static void Run(SoundSystem sys, float seconds)
    {
        for (int i = 0, n = (int)MathF.Ceiling(seconds * 64); i < n; i++) sys.Update(1f / 64);
    }

    [Fact]
    public void AFadeStepIsTheFramesTimeUpToAThirtiethOfASecond()
    {
        Assert.Equal(1f / 60, AudioMath.FadeStep(1f / 60));
        Assert.Equal(AudioMath.MaxFadeStep, AudioMath.FadeStep(1f / 30));
        // a long frame, and every frame of a load at 3 or 4 a second: a thirtieth of a second, not its whole length
        Assert.Equal(AudioMath.MaxFadeStep, AudioMath.FadeStep(0.3f));
        Assert.Equal(AudioMath.MaxFadeStep, AudioMath.FadeStep(1.5f));
        Assert.Equal(0f, AudioMath.FadeStep(-0.1f));
    }

    [Fact]
    public void ACrossFadeAtTheStartOfALoadedMatchIsNoCut()
    {
        // the match's first frames come after a load of long frames (2026-12-18: a frame of 1.5 s): the original turns the
        // cross-fade into one step; here every frame moves it by at most 8 of 255
        var (sys, output) = System(Rec(1, "menu", SoundType.Music, 255), Rec(2, "match", SoundType.Music, 255));
        sys.PlayMusicGroup(1);
        Run(sys, 1f);
        var menu = output.Channels.Keys.Single();
        for (int i = 0; i < 3; i++) sys.Update(1f);
        sys.PlayMusicGroup(2);
        var match = output.Channels.Keys.Single(k => k != menu);
        sys.Update(1.5f);
        Assert.Equal((246 / 255f, 8 / 255f), (output.Channels[menu].Gain, output.Channels[match].Gain));
        for (int i = 0; i < 29; i++) sys.Update(1.5f);
        Assert.Equal(255 / 255f, output.Channels[match].Gain, 5);
        Assert.False(output.Channels.ContainsKey(menu));
    }

    [Fact]
    public void AStallOfTheMainThreadDuringACrossFadeMakesNoStep()
    {
        var (sys, output) = System(Rec(1, "a", SoundType.Music, 255), Rec(2, "b", SoundType.Music, 255));
        sys.PlayMusicGroup(1);
        Run(sys, 1f);
        var a = output.Channels.Keys.Single();
        sys.PlayMusicGroup(2);
        var b = output.Channels.Keys.Single(k => k != a);
        Run(sys, 0.25f);
        Assert.Equal((191 / 255f, 64 / 255f), (output.Channels[a].Gain, output.Channels[b].Gain));
        // a frame of 300 ms: the original's step would be 76 of 255 at once (256 a second); here 8, as at 30 frames a second
        sys.Update(0.3f);
        Assert.Equal((182 / 255f, 72 / 255f), (output.Channels[a].Gain, output.Channels[b].Gain));
        // and the fade goes on from there at the frame rate
        sys.Update(1f / 64);
        Assert.Equal((178 / 255f, 76 / 255f), (output.Channels[a].Gain, output.Channels[b].Gain));
    }

    [Fact]
    public void AChangeOfTrackCrossFadesInAboutASecond()
    {
        var (sys, output) = System(Rec(1, "a", SoundType.Music, 255), Rec(2, "b", SoundType.Music, 200));
        sys.PlayMusicGroup(1);
        var a = output.Channels.Keys.Single();
        Assert.Equal(0f, output.Channels[a].Gain);
        Run(sys, 0.5f);
        // 256 per second: 128 after half a second (MusicPlayer::UpdateChannelVolume S 0056ec40)
        Assert.Equal(128 / 255f, output.Channels[a].Gain, 5);
        sys.PlayMusicGroup(2);
        var b = output.Channels.Keys.Single(k => k != a);
        Run(sys, 0.25f);
        Assert.Equal((64 / 255f, 64 / 255f), (output.Channels[a].Gain, output.Channels[b].Gain));
        Run(sys, 0.3f);
        // a silent channel stops (S 0056f1f0)
        Assert.False(output.Channels.ContainsKey(a));
        Run(sys, 1f);
        Assert.Equal(200 / 255f, output.Channels[b].Gain, 5);
        // the same track again: no restart
        sys.PlayMusicGroup(2);
        Assert.Single(output.Channels);
        // ducked: a quarter of the volume, integer-divided (S 0056ec40)
        sys.SetDucking(true);
        Run(sys, 1f);
        Assert.Equal(50 / 255f, output.Channels[b].Gain, 5);
        // StopMusic: every channel fades out
        sys.StopMusic();
        Run(sys, 1f);
        Assert.Empty(output.Channels);
    }

    [Fact]
    public void TheMusicFadesOutAcrossAChangeOfModSet()
    {
        // issue #3: a mode change that loads another mod set (AudioService.Replace) stopped every channel at once; now the
        // effects stop and the music's channels play on, fading out in the next set's system, while its music cross-fades in
        var (old, output) = System(Rec(1, "theme", SoundType.Music, 255), Rec(2, "steps", audibleSq: 1e6f));
        old.PlayMusicGroup(1);
        old.Play3D(2, Vector3.Zero);
        Run(old, 1f);
        int music = output.Channels.Single(c => c.Value.Bus == AudioBuses.Music).Key;
        int effect = output.Channels.Single(c => c.Value.Bus != AudioBuses.Music).Key;
        Assert.Equal(1f, output.Channels[music].Gain, 5);

        var leaving = old.StopAllButMusic();
        Assert.Equal(new[] { effect }, output.Stopped);
        Assert.True(output.IsPlaying(music));
        Assert.Empty(old.Music.Channels);
        Assert.Equal(-1, old.Music.CurrentSoundId);

        // the next set: another table on the same mixer, whose entry 0 is a different file
        var next = new SoundSystem(new SoundLibrary(new[] { Rec(5, "menu", SoundType.Music, 200) }, reference => reference), output, AudioKit.Rules, new Random(1));
        next.Music.FadeOut(leaving);
        next.PlayMusicGroup(5);
        int fresh = output.Channels.Keys.Single(k => k != music);
        Run(next, 0.25f);
        // the old track falls from where it was, the new one rises: the usual cross-fade, 256 steps per second
        Assert.Equal((191 / 255f, 64 / 255f), (output.Channels[music].Gain, output.Channels[fresh].Gain));
        Assert.Equal(2, next.Music.Channels.Count);
        // the handed-over channel names no entry of this set's table, so it never becomes the current track
        Assert.Equal(-1, next.Music.Channels.Single(c => c.Channel == music).SoundId);
        Run(next, 0.8f);
        // silent: the old channel is stopped and freed, the new one plays on
        Assert.False(output.Channels.ContainsKey(music));
        Assert.Contains(music, output.Stopped);
        Run(next, 1f);
        Assert.Equal(200 / 255f, output.Channels[fresh].Gain, 5);
    }

    [Fact]
    public void AnUnloadWithoutMusicHandsNothingOver()
    {
        var (sys, output) = System(Rec(2, "steps", audibleSq: 1e6f));
        sys.Play3D(2, Vector3.Zero);
        Assert.Empty(sys.StopAllButMusic());
        Assert.Empty(output.Channels);
    }

    [Fact]
    public void ThePlaylistAlternatesMelodyAndPercussionOfOneTribe()
    {
        var (sys, output) = System(Rec(10, "bav", SoundType.Music, tribe: 7), Rec(11, "bavPer", SoundType.Music, tribe: 7, percussion: true),
            Rec(20, "egy", SoundType.Music, tribe: 9));
        var p = sys.Playlist;
        p.Reset();
        p.AddTrack(10);
        p.AddTrack(11);
        p.AddTrack(20);
        output.Durations[0] = 100f;
        output.Durations[1] = 50f;
        output.Durations[2] = 80f;
        var started = new List<int>();
        sys.OnStarted(e => { if (e.Player == SoundPlayerKind.Music) started.Add(e.Record); });
        // the first update picks a melody of a random tribe; its successor starts 2 s before it ends (S 0056e190)
        sys.Update(0.1f);
        int first = started.Single();
        Assert.Contains(first, new[] { 10, 20 });
        Assert.Equal(first == 10 ? 7 : 9, p.CurrentGroup);
        float expected = (first == 10 ? 100f : 80f) + 0.1f - 2f;
        Assert.Equal(expected, p.NextStartTime, 4);
        Assert.False(p.PickNewGroup);
        // at the next pick: the tribe's percussion (or, for a tribe without one, nothing and a melody next)
        while (p.Elapsed <= expected) sys.Update(0.5f);
        if (first == 10) Assert.Equal(new[] { 10, 11 }, started);
        else Assert.Single(started);
        Assert.True(p.PickNewGroup);
    }

    [Fact]
    public void AForcedGroupStopsTheRotationUntilItIsReleased()
    {
        var (sys, output) = System(Rec(10, "bav", SoundType.Music, tribe: 7), Rec(30, "battle", SoundType.Music, looping: true));
        var p = sys.Playlist;
        p.AddTrack(10);
        p.SetForcedGroup(30);
        Assert.Equal(30, p.ForcedGroup);
        for (int i = 0; i < 10; i++) Run(sys, 0.5f);
        Assert.Single(output.Channels);
        Assert.Equal(1, output.Channels.Values.Single().Entry);
        p.ClearForcedGroup();
        Assert.Equal(p.Elapsed, p.NextStartTime);
        Run(sys, 0.1f);
        // the melody comes in, the forced loop fades out
        Assert.Equal(2, output.Channels.Count);
        Run(sys, 1.5f);
        Assert.Equal(0, output.Channels.Values.Single().Entry);
    }

    // ── the mixer's channels ──

    /// <summary>
    /// A mixer with the game's channel table (<see cref="MixerChannels{T}"/>, as <see cref="GodotSoundOutput"/> keeps it): 32
    /// channels, a channel whose sound ended is free again. <see cref="Frame"/> ends the one-shots that ran out and frees them,
    /// as the Godot mixer does each frame.
    /// </summary>
    sealed class PoolOutput : ISoundOutput
    {
        public readonly MixerChannels<FakeOutput.Ch> Table = new(GodotSoundOutput.MaxChannels, _ => { });
        public readonly Dictionary<int, float> Left = new();
        public readonly Dictionary<int, float> Durations = new();
        public int Refused;

        public int PlayEntry(int entry, string bus)
        {
            if (entry < 0) return -1;
            int id = Table.Open(new FakeOutput.Ch { Entry = entry, Bus = bus }, _ => Refused++);
            if (id != -1) Left[id] = Duration(entry);
            return id;
        }

        public int PlayFile(string path, string bus) => PlayEntry(1000, bus);
        public void SetGain(int channel, float gain) { if (Table.TryGet(channel, out var c)) c.Gain = gain; }
        public void SetPaused(int channel, bool paused) { if (Table.TryGet(channel, out var c)) c.Paused = paused; }
        public void SetLoopOff(int channel) { if (Table.TryGet(channel, out var c)) c.LoopOff = true; }
        public void SetPosition(int channel, Vector3 position) { if (Table.TryGet(channel, out var c)) c.Position = position; }
        public bool IsPlaying(int channel) => Table.IsPlaying(channel);
        public bool IsFresh(int channel) => Table.IsPlaying(channel) && Table.TryGet(channel, out var c) && c.Fresh;
        public void Stop(int channel) => Table.Stop(channel);
        public float Duration(int entry) => Durations.GetValueOrDefault(entry, 0.5f);
        public Vector3 ListenerPosition { get; set; }
        public void SetListener(Vector3 position, Vector3 forward, Vector3 up) => ListenerPosition = position;

        public void Frame(float dt)
        {
            foreach (var (id, c) in Table.All.ToList())
            {
                c.Fresh = false;
                if (c.Paused || !Left.ContainsKey(id)) continue;
                Left[id] -= dt;
                if (Left[id] <= 0) Table.MarkEnded(id);
            }
            Table.FreeEnded();
        }
    }

    [Fact]
    public void AChannelWhoseSoundEndedIsFreeAgain()
    {
        // FMOD frees a channel when its sound ends; the players never stop an ended interface sound (S 0056f550)
        var freed = new List<string>();
        var table = new MixerChannels<string>(32, freed.Add);
        for (int i = 0; i < 40; i++)
        {
            int id = table.Open($"click {i}");
            Assert.NotEqual(-1, id);
            table.MarkEnded(id);
            Assert.False(table.IsPlaying(id));
        }
        // the 33rd freed the 32 ended ones
        Assert.Equal(32, freed.Count);
        Assert.Equal(8, table.FreeEnded());
        Assert.Equal(0, table.Count);
        // 32 playing channels: the 33rd is refused until one ends or stops
        var playing = Enumerable.Range(0, 32).Select(i => table.Open($"loop {i}")).ToList();
        int refusedAt = -1;
        Assert.Equal(-1, table.Open("one more", held => refusedAt = held));
        Assert.Equal(32, refusedAt);
        table.Stop(playing[5]);
        Assert.NotEqual(-1, table.Open("one more"));
        Assert.False(table.Stop(playing[5]));
    }

    [Fact]
    public void ManyClicksLeaveTheMusicAndTheClicksTheirChannels()
    {
        // the maintainer's flow: clicks in the menus and the match, then the playlist's next track and more clicks
        var output = new PoolOutput();
        var library = new SoundLibrary(new[]
        {
            Rec(1, "uiClick0", SoundType.Gui, 190, 100, is3D: false),
            Rec(2, "melody", SoundType.Music, 255, tribe: 7, is3D: false),
            Rec(3, "beat", SoundType.Music, 255, tribe: 7, percussion: true, is3D: false),
        }, reference => reference);
        var sys = new SoundSystem(library, output, AudioKit.Rules, new Random(1));
        var started = new List<(SoundPlayerKind Player, int Id)>();
        sys.OnStarted(e => started.Add((e.Player, e.Record)));
        output.Durations[library.Variants(2)[0]] = 30f;
        output.Durations[library.Variants(3)[0]] = 30f;
        sys.Playlist.AddTrack(2);
        sys.Playlist.AddTrack(3);
        for (int frame = 0; frame < 3000; frame++)
        {
            if (frame % 20 == 0) sys.PlayUiSound(1);
            sys.Update(0.05f);
            output.Frame(0.05f);
        }
        // 150 clicks in 150 s, and the rotation melody, beat, melody, ... without a gap
        Assert.Equal(150, started.Count(s => s.Id == 1));
        Assert.Equal(new[] { 2, 3, 2, 3, 2, 3 }, started.Where(s => s.Player == SoundPlayerKind.Music).Select(s => s.Id).Take(6));
        Assert.Equal(0, output.Refused);
    }

    // ── a match's music ──

    sealed class Fights : IFightListView
    {
        public bool Involved;
        public bool IsPlayerInvolved(int player) => Involved && player == 0;
    }

    sealed class Player
    {
        public int Index { get; init; }
        public RegistryEntry? Tribe { get; init; }
        public HashSet<int> Spotted { get; } = new();
    }

    sealed class Players : IPlayerContactsView
    {
        public readonly Player[] All;
        public Players(params Player[] all) => All = all;
        public int Slots => 8;
        public bool IsActive(int index) => index < All.Length;
        public RegistryEntry? TribeOf(int slot) => slot < All.Length ? All[slot].Tribe : null;
        public bool HasSpotted(int slot, int other) => slot < All.Length && All[slot].Spotted.Contains(other);
    }

    [Fact]
    public void AMatchHearsItsTribeThenEachTribeItSeesAndTheBattleLoopWhileFighting()
    {
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        var bav = registry.Define(BaseKinds.Tribe, "bavarians", new TribeDef(), "test", unchecked((int)0xb0d378a3));
        var egy = registry.Define(BaseKinds.Tribe, "egyptians", new TribeDef(), "test", 0x1234);
        SoundDef Music(RegistryEntry tribe, bool percussion, string file)
        {
            var d = new SoundDef { Type = SoundType.Music, MusicTribe = Ref<TribeDef>.To(tribe), Percussion = percussion };
            d.FileNames.Add(file);
            return d;
        }
        registry.Define(BaseKinds.Sound, "music_bavarians", Music(bav, false, "b.ogg"), "test", 0x4f997f53);
        registry.Define(BaseKinds.Sound, "music_bavariansPer", Music(bav, true, "bp.ogg"), "test", 0x24247db3);
        registry.Define(BaseKinds.Sound, "music_egyptians", Music(egy, false, "e.ogg"), "test", 0x6504d463);
        var battle = new SoundDef { Type = SoundType.Music, Looping = true };
        battle.FileNames.Add("battle.ogg");
        registry.Define(BaseKinds.Sound, "music_battle", battle, "test", 0x41ed5533);
        var output = new FakeOutput();
        var sys = new SoundSystem(SoundLibrary.FromRegistry(registry, r => r), output, AudioKit.Rules, new Random(3));
        Assert.Equal(0x41ed5533, sys.Library.FindIdByKey("music_battle"));

        var me = new Player { Index = 0, Tribe = bav };
        var other = new Player { Index = 1, Tribe = egy };
        var players = new Players(me, other);
        var fights = new Fights();
        var state = new GameMusicState(sys, 0x41ed5533, 20f);
        // GameMusic_Init S 0078c2b0: the own tribe's melody and percussion
        state.Init(players, 0, fights, 0f);
        Assert.Equal(new[] { unchecked((int)0xb0d378a3) }, sys.Playlist.Melodies.Keys);
        Assert.Single(sys.Playlist.Percussion);
        Assert.Equal(new[] { true, false }, state.TribeTracksAdded.Take(2));
        // the Egyptian is spotted: his tribe joins, once (GameMusic_Update S 0078c220)
        me.Spotted.Add(1);
        state.Update(players, 0, fights, 1f);
        state.Update(players, 0, fights, 2f);
        Assert.Equal(2, sys.Playlist.Melodies.Count);
        Assert.Single(sys.Playlist.Melodies[0x1234]);

        // a fight: the battle loop is forced and held 20 s after the last involvement (S 0078c0e0)
        fights.Involved = true;
        state.Update(players, 0, fights, 10f);
        Assert.Equal((0x41ed5533, true, 30f), (sys.Playlist.ForcedGroup, state.BattleMusicActive, state.BattleMusicUntil));
        state.Update(players, 0, fights, 15f);
        Assert.Equal(35f, state.BattleMusicUntil);
        fights.Involved = false;
        state.Update(players, 0, fights, 34.9f);
        Assert.Equal(0x41ed5533, sys.Playlist.ForcedGroup);
        state.Update(players, 0, fights, 35.1f);
        Assert.Equal((-1, false), (sys.Playlist.ForcedGroup, state.BattleMusicActive));

        // another forced group (a briefing) is not replaced; the hold is armed all the same
        sys.Playlist.SetForcedGroup(0x6504d463);
        fights.Involved = true;
        state.Update(players, 0, fights, 40f);
        Assert.Equal((0x6504d463, false, 60f), (sys.Playlist.ForcedGroup, state.BattleMusicActive, state.BattleMusicUntil));
    }

    // ── the listener ──

    [Fact]
    public void TheListenerStandsDownTheViewLineAtFourFifthsOfTheEyesHeight()
    {
        // Scene::GetListenerTransform S 00681c10: eye + d × (eye.y − h) × 0.8 / |d|²
        var (pos, forward, up) = AudioMath.Listener(new Vector3(10, 50, 20), new Vector3(0, -0.6f, -0.8f), 10f);
        Assert.True(pos.IsEqualApprox(new Vector3(10, 50 - 0.6f * 32, 20 - 0.8f * 32)), pos.ToString());
        Assert.True(forward.IsEqualApprox(new Vector3(0, -0.6f, -0.8f)), forward.ToString());
        Assert.Equal(0f, up.Dot(forward), 5);
        // a horizontal view takes the world's z as up, as coded
        var (_, _, flatUp) = AudioMath.Listener(new Vector3(0, 10, 0), new Vector3(1, 0, 0), 0f);
        Assert.Equal(new Vector3(0, 0, 1), flatUp);
    }

    // ── the table ──

    [Fact]
    public void TheTableSharesFilesAndFindsSoundsByName()
    {
        var library = new SoundLibrary(new[]
        {
            Rec(-5, "uiClick0", SoundType.Gui) with { Files = new[] { "[data]\\sound\\uiClick0.wav" } },
            Rec(3, "uiClick0", SoundType.Gui) with { Files = new[] { "[data]\\sound\\uiClick0.wav", "[data]\\sound\\missing.wav" } },
            Rec(4, "theme", SoundType.Music, looping: true, is3D: false) with { Files = new[] { "[data]\\sound\\uiClick0.wav" } },
        }, r => r.Contains("missing") ? null : r);
        // FindEntry S 005c6d00: same file, stream flag and 3D flag share an entry; music is a stream of its own
        Assert.Equal(new[] { 0 }, library.Variants(-5));
        Assert.Equal(new[] { 0, -1 }, library.Variants(3));
        Assert.Equal(new[] { 1 }, library.Variants(4));
        Assert.True(library.Entries[1].Stream);
        Assert.Single(library.Problems);
        // the first in id order (signed)
        Assert.Equal(-5, library.FindIdByName("uiClick0"));
        Assert.Equal(-5, library.RecordOfEntry(0)!.Id);
    }

    [InstallationFact]
    public void TheShippedTableHasTheOriginalsSounds()
    {
        var registry = ShippedRegistry.Value;
        var library = SoundLibrary.FromRegistry(registry, r => r);
        // audio.md §6: 156 records, 22 ambient, 14 music, 32 GUI, 88 sound
        Assert.Equal(156, library.Records.Count);
        Assert.Equal((22, 14, 32, 88), (library.Records.Count(r => r.Type == SoundType.Ambient), library.Records.Count(r => r.Type == SoundType.Music),
            library.Records.Count(r => r.Type == SoundType.Gui), library.Records.Count(r => r.Type == SoundType.Sound)));
        Assert.Equal(unchecked((int)0x8778db83), library.FindIdByName("uiClick0"));
        var message = library.Get(library.FindIdByName("uiMessage0"))!;
        Assert.Equal((SoundType.Gui, 200, 200, false), (message.Type, message.Volume, message.Priority, message.Is3D));
        Assert.Equal(unchecked((int)0x88795c63), library.FindIdByKey("music_main"));
        Assert.Equal(10, library.Variants(unchecked((int)0x80d14ee3)).Count);   // the footsteps
        // the six tribe tracks of the playlist: three melodies, three percussions
        var tribe = library.Records.Where(r => r.Type == SoundType.Music && r.MusicTribe != -1).ToList();
        Assert.Equal((3, 3), (tribe.Count(r => !r.Percussion), tribe.Count(r => r.Percussion)));
    }

    static readonly Lazy<Sadk.Engine.Registry.Registry> ShippedRegistry = new(Base.ShippedPropertyScriptsTests.FrozenRegistry);
}
