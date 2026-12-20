using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Settings;

/// <summary>
/// The slot scope (docs/remake/mods.md §6.2; mod-surface.md P18): a setting with a value per player slot, declared by
/// <see cref="SlotSettingAttribute"/>, its values the match set-up's (<see cref="MatchSlot.Values"/>), taken by a system's and a
/// rule's property when the world is made, recorded in the set-up (form 8), the identity and the checksum only where a slot
/// holds a value that is not the default, carried through a save, a command log and the session description to a room's guests,
/// and agreed on by a lockstep pair.
/// </summary>
public sealed class SlotSettingTests
{
    const string Handicap = "slots.handicap";

    static ModSettings Declared()
    {
        var settings = new ModSettings();
        settings.DeclareMod("slots", new[] { typeof(SlotHandicap), typeof(AnswerPlusSlotBonus) });
        return settings;
    }

    static SimulationCatalog Catalog(bool withCoreGame = true)
    {
        var sources = new List<SimulationSource>();
        if (withCoreGame) sources.Add(SimKit.CoreGame);
        sources.Add(SimulationSource.Of("test", typeof(Note), typeof(AnswerIdentity)));
        sources.Add(SimulationSource.Of("slots", typeof(SlotHandicap), typeof(AnswerPlusSlotBonus)));
        var catalog = SimKit.Build(sources, Declared());
        Assert.Empty(catalog.Diagnostics.Errors);
        return catalog;
    }

    // two players without a map, slot 0 at 50, slot 1 at 200
    static MatchSetup Setup(params (int Slot, string Name, string Value)[] values)
    {
        var slots = MatchSetup.DefaultSlots.ToArray();
        foreach (var (slot, name, value) in values) slots[slot] = slots[slot].WithValue(name, value);
        return new MatchSetup { Players = new[] { 0, 1 }, Slots = slots };
    }

    static readonly (int, string, string)[] Two = { (0, Handicap, "50"), (1, Handicap, "200") };

    [Fact]
    public void TheAttributeDeclaresASlotSettingThatNoOptionsSectionShows()
    {
        var s = Declared();
        var d = s.Find(Handicap)!;
        Assert.Equal((SettingScope.Slot, (object)100, 0.0, 500.0), (d.Scope, d.Default, d.Min, d.Max));
        Assert.DoesNotContain(s.Sections, x => x.Settings.Contains(Handicap));
        Assert.Throws<InvalidOperationException>(() => s.Get<int>(Handicap));
        Assert.Throws<InvalidOperationException>(() => s.Set(Handicap, 3));
        // a value in the profile is no slot's
        s.SetValues(new[] { (Handicap, "7") });
        Assert.Equal(100, MatchSettings.From(s).SlotValue(Handicap, 0));
    }

    [Fact]
    public void ASlotSettingsPropertyIsAListOfItsType()
    {
        var e = Assert.Throws<ArgumentException>(() => new ModSettings().DeclareMod("slots", new[] { typeof(Wrong) }));
        Assert.Contains("the slot setting wrong's property takes an IReadOnlyList<Int32>, not a Int32", e.Message);
    }

    sealed class Wrong
    {
        [SlotSetting("wrong", Default = 1)] public int Value { get; set; }
    }

    [Fact]
    public void ASetupWithSlotValuesIsForm8AndReadsBack()
    {
        var setup = Setup(Two);
        Assert.Equal(8, setup.Form);
        var w = new SimBinaryWriter();
        setup.Write(w);
        var back = MatchSetup.Read(new SimBinaryReader(w.ToArray()), setup.Form);
        Assert.Equal(setup, back);
        Assert.Equal("200", back.Slots[1].Values[Handicap]);
        // without a value the slot is as before, and so is the form
        var none = setup with { Slots = setup.Slots.Select(s => s.WithValue(Handicap, null)).ToArray() };
        Assert.Equal(5, none.Form);
        Assert.NotEqual(setup, none);
        Assert.Equal(new MatchSetup { Players = new[] { 0, 1 } }, none);
    }

    [Fact]
    public void ASystemAndARuleTakeEverySlotsValue()
    {
        var catalog = Catalog();
        var world = new World(catalog, Setup((0, Handicap, "50"), (1, Handicap, "200"), (3, "slots.bonus", "-4")), new WorldInputs());
        Assert.Empty(world.BuildWarnings);
        Assert.Equal(new[] { 50, 200, 100, 100, 100, 100, 100, 100 }, world.System<SlotHandicap>().Handicap);
        var answer = world.Rules.Get<IAnswerRule>();
        Assert.Equal((1, 7), (answer.Answer(1), answer.Answer(11)));
        Assert.Equal(new[] { (0, Handicap, "50"), (1, Handicap, "200"), (3, "slots.bonus", "-4") }, world.Identity.SlotSettings);
        // the rule's record names no slot values: the match records them once
        Assert.DoesNotContain(world.Identity.Rules!.SelectMany(r => r.Layers), l => l.Implementation.Contains('['));
        // a world of defaults records none, whether a slot names its default or not
        var plain = new World(catalog, Setup(), new WorldInputs());
        var named = new World(catalog, Setup((2, Handicap, "100")), new WorldInputs());
        Assert.Null(plain.Identity.SlotSettings);
        Assert.Null(named.Identity.SlotSettings);
        Assert.Equal(plain.ComputeStateHash(), named.ComputeStateHash());
        Assert.NotEqual(plain.ComputeStateHash(), world.ComputeStateHash());
    }

    [Fact]
    public void ValuesNoModDeclaresOrThatDoNotFitAreWarnedAndTheSlotKeepsTheDefault()
    {
        var world = new World(Catalog(), Setup((0, "other.thing", "1"), (1, Handicap, "900"), (2, Handicap, "x")), new WorldInputs());
        Assert.Equal(3, world.BuildWarnings.Count(w => w.Contains("slot setting")));
        Assert.All(world.System<SlotHandicap>().Handicap, v => Assert.Equal(100, v));
        Assert.Null(world.Identity.SlotSettings);
    }

    [Fact]
    public void TheIdentityWritesItsSlotPartAsForm6AndReadsItBack()
    {
        var world = new World(Catalog(), Setup(Two), new WorldInputs());
        var w = new SimBinaryWriter();
        world.Identity.Write(w);
        var bytes = w.ToArray();
        Assert.Equal(6, bytes[0]);
        var back = MatchIdentity.Read(new SimBinaryReader(bytes));
        Assert.Equal(world.Identity.SlotSettings, back.SlotSettings);
        Assert.Empty(back.Compare(world.Identity, "the log"));
        Assert.Single(back.Compare(world.Identity with { SlotSettings = new[] { (0, Handicap, "51") } }, "the log"));
    }

    [Fact]
    public void ACommandLogKeepsTheSlotValuesAndItsReplayIsTheSession()
    {
        var catalog = Catalog();
        var world = new World(catalog, Setup(Two), new WorldInputs());
        var host = new SimHost(world, new OfflineTransport(catalog.Commands), SimKit.Options());
        host.Step(30);
        var log = host.FinishLog();
        using var stream = new MemoryStream();
        log.Write(stream, catalog.Commands);
        var read = CommandLog.Read(stream.ToArray(), catalog.Commands);
        Assert.Equal(world.Setup, read.Setup);
        Assert.Equal(world.Identity.SlotSettings, read.Identity.SlotSettings);
        var replayed = new World(catalog, read.Setup, new WorldInputs { MatchSettings = read.Identity.MatchSettings });
        new SimHost(replayed, new OfflineTransport(catalog.Commands), SimKit.Options()).Step(30);
        Assert.Equal(world.ComputeStateHash(), replayed.ComputeStateHash());
        Assert.Equal(world.System<SlotHandicap>().Totals, replayed.System<SlotHandicap>().Totals);
        Assert.Equal(30 * 200, replayed.System<SlotHandicap>().Totals[1]);
    }

    [Fact]
    public void TheSlotListOfAMatchCarriesSlotValues()
    {
        var slots = MatchSetups.ParseSlots("human,computer::1:2;slots.handicap=80;slots.bonus=-2", new Sadk.Engine.Registry.Registry(), MatchSetup.DefaultSlots);
        Assert.Empty(slots[0].Values);
        Assert.Equal((SlotKind.Computer, 1, 2), (slots[1].Kind, slots[1].Team, slots[1].AiLevel));
        Assert.Equal(new[] { ("slots.bonus", "-2"), ("slots.handicap", "80") }, slots[1].Values.Select(v => (v.Key, v.Value)).OrderBy(v => v.Key));
        Assert.Throws<FormatException>(() => MatchSetups.ParseSlots("human;handicap", new Sadk.Engine.Registry.Registry(), MatchSetup.DefaultSlots));
    }

    [Fact, Heavy]
    public void ASaveKeepsTheSlotValuesAndTheLoadedWorldIsTheSavedOne()
    {
        if (!MatchKit.Available) return;
        var catalog = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("slots", typeof(SlotHandicap)) }, Declared());
        Assert.Empty(catalog.Diagnostics.Errors);
        var map = MatchKit.Map(MatchKit.FreeGameMaps[0]);
        var setup = MatchKit.Setup(map, (i, s) => i == 1 ? s.WithValue(Handicap, "250") : s);
        var world = MatchKit.Build(map, setup, catalog);
        var host = MatchKit.Host(world);
        host.Step(20);
        var bytes = world.Save(world.CurrentClock);
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Equal("250", loaded.Setup.Slots[1].Values[Handicap]);
        Assert.Equal(250, loaded.System<SlotHandicap>().Handicap[1]);
        Assert.Equal(world.Identity.SlotSettings, loaded.Identity.SlotSettings);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        host.Step(10);
        MatchKit.Host(loaded).Step(10);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.Equal(30 * 250, loaded.System<SlotHandicap>().Totals[1]);
    }

    [Fact]
    public void TheSessionDescriptionCarriesTheSlotValuesToAGuest()
    {
        var catalog = Catalog();
        var codec = new NetCodec(catalog.Commands);
        var d = new SessionDescription { GameName = "game", MapName = "maps/x", MaxPlayers = 2, Setup = Setup(Two) };
        var info = Assert.IsType<GameInformationEvent>(codec.Decode(codec.Encode(new GameInformationEvent(NetEventIds.GameInformation, d))));
        Assert.Equal(d.Setup, info.Description.Setup);
        Assert.Equal("50", info.Description.Setup!.Slots[0].Values[Handicap]);
    }

    static void PumpUntil(NetSession[] sessions, Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++)
            foreach (var s in sessions) s.Pump();
        Assert.True(done(), "the session did not reach the expected state");
    }

    [Fact]
    public void ALockstepPairTakesTheHostsSlotValuesAndAgreesOnEveryCheck()
    {
        var catalog = Catalog();
        var hub = new LoopbackHub();
        NetSessionOptions Options(string name) => new() { Name = name, PingSeconds = null, ReconnectSeconds = 0, Resyncs = 0 };
        var slots = MatchSetup.DefaultSlots.ToArray();
        slots[0] = new MatchSlot(SlotKind.LocalHuman, Colour: 0, Team: 0, Name: "p0").WithValue(Handicap, "50");
        slots[1] = new MatchSlot(SlotKind.RemoteHuman, Colour: 1, Team: 1, Name: "p1").WithValue(Handicap, "200").WithValue("slots.bonus", "3");
        var setup = new MatchSetup { Players = new[] { 0, 1 }, Slots = slots };
        using var host = NetSession.Host(hub.Host(), catalog.Commands, Options("host"), setup, Array.Empty<(string, string)>());
        using var guest = NetSession.Join(hub.Join(), catalog.Commands, Options("guest"));
        var sessions = new[] { host, guest };
        PumpUntil(sessions, () => guest.LocalSlot >= 0 && host.Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human) == 2);
        Assert.True(host.StartLoading());
        PumpUntil(sessions, () => sessions.All(s => s.LoadingRequested));
        // the guest builds its world from the host's set-up, with the host's slot values
        Assert.Equal("200", guest.LocalSetup.Slots[1].Values[Handicap]);
        Assert.Equal("3", guest.LocalSetup.Slots[1].Values["slots.bonus"]);
        var worlds = new World[2];
        var drivers = new SimHost[2];
        for (int i = 0; i < 2; i++)
        {
            worlds[i] = new World(catalog, sessions[i].LocalSetup, new WorldInputs { MatchSettings = sessions[i].MatchSettings });
            drivers[i] = new SimHost(worlds[i], sessions[i], SimKit.Options() with { LocalPlayer = sessions[i].LocalPlayer, LongestSleepMilliseconds = 50 });
            sessions[i].StateHashes = worlds[i].ComputeStateHashes;
            sessions[i].CheckParts = worlds[i].CheckParts;
        }
        PumpUntil(sessions, () => sessions.All(s => s.State == NetSessionState.GameRunning));
        for (int round = 0; round < 100_000 && worlds.Any(w => w.Tick < 200); round++)
            for (int i = 0; i < 2; i++)
                if (worlds[i].Tick < 200) drivers[i].Step(1);
        Assert.All(worlds, w => Assert.Equal(200, w.Tick));
        Assert.DoesNotContain(host.Notices.Concat(guest.Notices), n => n.Kind is SessionNoticeKind.Desync or SessionNoticeKind.Error);
        Assert.Equal(worlds[0].Identity.SlotSettings, worlds[1].Identity.SlotSettings);
        Assert.Equal(worlds[0].ComputeStateHash(), worlds[1].ComputeStateHash());
        Assert.Equal(worlds[0].System<SlotHandicap>().Totals, worlds[1].System<SlotHandicap>().Totals);
        Assert.Equal(new[] { 50, 200 }, worlds[1].System<SlotHandicap>().Handicap.Take(2));
        // the checks of every net tick agree on both sides
        Assert.Equal(drivers[0].Log.Checksums.Select(c => c.Value), drivers[1].Log.Checksums.Select(c => c.Value));
    }
}
