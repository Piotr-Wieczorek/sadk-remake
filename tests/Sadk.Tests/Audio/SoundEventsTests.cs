using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Presentation.Audio;

namespace Sadk.Tests.Audio;

/// <summary>
/// The typed <see cref="SoundStarted"/> (docs/remake/mods.md §14.5): what each player hands its consumers, the consumers of
/// the current scope only, a consumer that throws left out, and the sound system's own subscription.
/// </summary>
public sealed class SoundEventsTests
{
    static SoundRecord Rec(int id, string name, SoundType type, bool is3D = true, int tribe = -1) => new()
    {
        Id = id, Key = name, Name = name, Type = type, Volume = 200, MinDistance3D = 1f, AudibleDistanceSq = 1e6f, Distance2D = 10f,
        MusicTribe = tribe, Is3D = is3D, Files = new[] { $"{name}.wav" },
    };

    // a click in a frame of its own: the clicks asked in one frame collapse to one (UiSoundPlayer::Play S 0056f700)
    static void Click(SoundSystem system, AudioTests.FakeOutput output)
    {
        system.PlayUiSound(1);
        output.Frame();
    }

    static (SoundSystem System, AudioTests.FakeOutput Output) System()
    {
        var output = new AudioTests.FakeOutput();
        var library = new SoundLibrary(new[]
        {
            Rec(1, "uiClick0", SoundType.Gui, is3D: false),
            Rec(2, "opening Door", SoundType.Sound),
            Rec(3, "theme", SoundType.Music, is3D: false, tribe: 0),
        }, reference => "game/sound/" + reference);
        output.Durations[2] = 60f;
        return (new SoundSystem(library, output, AudioKit.Rules, new Random(1)), output);
    }

    [Fact]
    public void EachPlayerHandsItsConsumersWhatStarted()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        var heard = new List<SoundStarted>();
        using var consumer = scope.Register(SoundEvents.Started, "test.log", e => heard.Add(e), "test");
        var (system, _) = System();
        system.PlayUiSound(1);
        system.Play3D(2, new Vector3(1, 2, 3));
        system.PlayMusicGroup(3);
        system.Voice.Play("voice/briefing.ogg");
        for (int frame = 0; frame < 50 && heard.Count < 4; frame++) system.Update(0.1f);
        Assert.Equal(new[] { SoundPlayerKind.Interface, SoundPlayerKind.Effect, SoundPlayerKind.Music, SoundPlayerKind.Voice },
            heard.Select(e => e.Player));
        Assert.Equal(new SoundStarted(SoundPlayerKind.Interface, 1, 0, "uiClick0", "game/sound/uiClick0.wav", null), heard[0]);
        Assert.Equal(new SoundStarted(SoundPlayerKind.Effect, 2, 1, "opening Door", "game/sound/opening Door.wav", new Vector3(1, 2, 3)), heard[1]);
        Assert.Equal(("theme", 3, 2), (heard[2].Name, heard[2].Record, heard[2].Sound));
        Assert.Equal(new SoundStarted(SoundPlayerKind.Voice, -1, -1, "", "voice/briefing.ogg", null), heard[3]);
    }

    [Fact]
    public void AConsumerHearsWhileItsScopeIsCurrentAndUntilItGoes()
    {
        using var set = new RegistrySet("test");
        using var used = RegistrySet.Use(set);
        var inSet = new List<int>();
        var inMatch = new List<int>();
        var registration = set.Register(SoundEvents.Started, "test.set", e => inSet.Add(e.Record), "test");
        var (system, output) = System();
        using (var match = set.OpenScope("match"))
        {
            match.Register(SoundEvents.Started, "test.match", e => inMatch.Add(e.Record), "test");
            using (RegistrySet.Use(match)) Click(system, output);
            // the set's scope is current again: the match's consumer is not asked
            Click(system, output);
        }
        registration.Dispose();
        Click(system, output);
        Assert.Equal(new[] { 1, 1 }, inSet);
        Assert.Equal(new[] { 1 }, inMatch);
    }

    [Fact]
    public void AConsumerThatThrowsIsReportedAndLeftOut()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        int calls = 0, after = 0;
        scope.Register(SoundEvents.Started, "test.broken", _ => { calls++; throw new InvalidOperationException("broken"); }, "test", order: 1);
        scope.Register(SoundEvents.Started, "test.after", _ => after++, "test", order: 2);
        var (system, output) = System();
        var problems = new List<string>();
        system.Problem = problems.Add;
        Click(system, output);
        Click(system, output);
        Assert.Equal(1, calls);
        Assert.Equal(2, after);
        Assert.Equal("the sound consumer test.broken of test failed and is left out: broken", Assert.Single(problems));
    }

    [Fact]
    public void TheSystemsOwnSubscriptionComesFirstAndEndsWithItsDisposal()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        var order = new List<string>();
        scope.Register(SoundEvents.Started, "test.consumer", _ => order.Add("consumer"), "test");
        var (system, output) = System();
        var subscription = system.OnStarted(_ => order.Add("system"));
        Click(system, output);
        subscription.Dispose();
        subscription.Dispose();
        Click(system, output);
        Assert.Equal(new[] { "system", "consumer", "consumer" }, order);
    }
}
