using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Presentation.Audio;
using Sadk.Tests.Audio;

namespace Sadk.Tests.Mods;

/// <summary>
/// A mod over the audio's presentation rules, loaded as a player's mod with its client code (<c>tests/TestMods/AudioMod</c>,
/// over the stand-in base <c>tests/TestMods/AudioBaseMod</c>: core.game's client code needs Godot's servers to load): its
/// replacement of <c>audio.pickTrack</c> plays the lowest tribe's first tracks, its layer of <c>audio.audible</c> silences the
/// smiths over the base, its consumer of <see cref="SoundEvents.Started"/> hears what starts; unloaded, nothing of it stays.
/// The registries are process-wide, so the test runs alone (the harmony collection).
/// </summary>
[Collection("harmony")]
public sealed class AudioModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    static SoundRecord Rec(int id, string name, SoundType type, int tribe = -1, bool percussion = false) => new()
    {
        Id = id, Key = name, Name = name, Type = type, Volume = 200, MinDistance3D = 1f, AudibleDistanceSq = 1e6f, Distance2D = 10f,
        MusicTribe = tribe, Percussion = percussion, Is3D = type != SoundType.Music, Files = new[] { $"{name}.wav" },
    };

    [Fact]
    public void AModReplacesThePickWrapsTheAudibilityHearsTheSoundsAndUnloadsClean()
    {
        CopyClient("audiobase", "AudioBaseMod", "");
        CopyClient("audiomod", "AudioMod", "<Dependencies><Requires id=\"audiobase\"/></Dependencies>");
        using var scope = new RegistrySet("test");
        var set = Load(scope);
        Play(set, scope);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Assert.Empty(scope.Get(SoundEvents.Started).Entries);
    }

    sealed class HostAudio;

    [Fact]
    public void TheHostsServicesAreTheSetsBeforeAnyModLoads()
    {
        var audio = new HostAudio();
        CopyClient("audiobase", "AudioBaseMod", "");
        using var scope = new RegistrySet("test");
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "audiobase" });
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = ModSet.Load(new ModHost
        {
            Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = true, Registries = scope,
            ProvideServices = services => services.Provide(audio),
        }, order);
        Assert.Same(audio, set.Services.Get<HostAudio>());
        Assert.Same(audio, set.Mods.Single().Context.Services.Get<HostAudio>());
        set.Unload();
    }

    void CopyClient(string id, string assembly, string extra)
    {
        var dir = kit.Mod(id, extra: $"<Assemblies><Client>bin/{assembly}.dll</Client></Assemblies>{extra}");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "testmods", assembly, "bin", assembly + ".dll"), Path.Combine(dir, "bin", assembly + ".dll"));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet Load(RegistrySet scope)
    {
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "audiobase", "audiomod" });
        Assert.Empty(errors);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var set = ModSet.Load(new ModHost
        {
            Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = kit.Log.Add, LoadClientCode = true, Registries = scope,
        }, order);
        Assert.Equal(new[] { "audiobase", "audiomod" }, set.Mods.Select(m => m.Source.Manifest.Id));
        return set;
    }

    // the set's rules in a sound system, in a frame of its own, so nothing of the mod stays referenced by the test's frame
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Play(ModSet set, RegistrySet scope)
    {
        var problems = new List<string>();
        var rules = AudioRules.From(set.PresentationRules, problems.Add);
        Assert.Equal("AudioMod.NoSmiths", rules.Audible.GetType().FullName);
        Assert.Equal("AudioMod.LowestTribeFirst", rules.PickTrack.GetType().FullName);
        // the pick replaced, the audibility a layer of the mod over the base
        Assert.Equal(new[] { "audiomod:AudioMod.LowestTribeFirst" }, set.PresentationRules.Find("audio.pickTrack")!.Layers.Select(l => l.ToString()));
        Assert.Equal(new[] { "audiobase:AudioBaseMod.EveryEffect", "audiomod:AudioMod.NoSmiths" },
            set.PresentationRules.Find("audio.audible")!.Layers.Select(l => l.ToString()));
        // the base game's other rules are not in this set: they stand silent, each named once
        Assert.Equal(3, problems.Count);
        var output = new AudioTests.FakeOutput();
        var library = new SoundLibrary(new[]
        {
            Rec(1, "smith hammering", SoundType.Sound),
            Rec(2, "opening Door", SoundType.Sound),
            Rec(10, "melody5", SoundType.Music, tribe: 5),
            Rec(11, "melody2", SoundType.Music, tribe: 2),
            Rec(12, "melody2b", SoundType.Music, tribe: 2),
            Rec(13, "beat2", SoundType.Music, tribe: 2, percussion: true),
        }, reference => reference);
        using var used = RegistrySet.Use(scope);
        var system = new SoundSystem(library, output, rules, new Random(1));
        system.Play3D(1, Vector3.Zero);
        system.Play3D(2, Vector3.Zero);
        foreach (int id in new[] { 10, 11, 12, 13 }) system.Playlist.AddTrack(id);
        // tracks of 2.5 s: the next one is due half a second after the last began (2 s before its end, S 0056e190)
        for (int entry = 0; entry < library.Entries.Count; entry++) output.Durations[entry] = 2.5f;
        for (int frame = 0; frame < 3; frame++)
        {
            system.Update(0.6f);
            output.Frame();
        }
        var heard = (List<string>)set.Mods.Single(m => m.Source.Manifest.Id == "audiomod").Code
            .Select(a => a.GetType("AudioMod.ClientEntry")).Single(t => t is not null)!.GetField("Heard")!.GetValue(null)!;
        Assert.Equal(new[] { "Effect opening Door", "Music melody2", "Music beat2", "Music melody2" }, heard);
    }
}
