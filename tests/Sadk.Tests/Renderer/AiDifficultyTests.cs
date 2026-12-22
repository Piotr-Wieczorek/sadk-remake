using System.Text;
using System.Xml.Linq;
using Core.Game.AI;
using Core.Game.Rendering;
using Core.Game.Rendering.FreeGame;
using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A computer seat's difficulty in the free game's and a room's rows (<see cref="AiDifficulties"/>, the maintainer's decision of
/// 2026-12-21): the type combo says who sits there, a computer's row holds one list of the levels and then every offered AI
/// profile that is no level, a human's row none. The campaign's three profiles are not offered (core.game's
/// <c>defs/ai-levels.xml</c>) and a map script still starts them; a mod's profile is listed without anything else and a mod
/// withdraws its own; each choice sets the seat's level and its chosen profile; an older set-up, room or save shows its entry and
/// plays as stored; a room's host refuses a level or a profile the list does not offer, and its choice reaches the guest.
/// </summary>
public sealed class AiDifficultyTests
{
    const string Setting = AiDifficulties.Setting;

    // a mod's three profiles, no level each (LevelText empty: a copy of a level's profile is a level of its own otherwise): one
    // with a title and Hard's level, one of a level the set-ups do not offer, one it withdraws
    const string Tough = """
        <Defs>
          <AiProfile key="tough.tough" parent="ai_strong" Name="Tough" Level="2" LevelText="" Title="!tough.title"/>
          <AiProfile key="tough.odd" parent="ai_normal" Name="Odd" Level="7" LevelText=""/>
          <AiProfile key="tough.helper" parent="ai_weak" Name="Helper" LevelText=""/>
          <Update kind="aiProfile" key="tough.helper" Offered="false"/>
        </Defs>
        """;

    static readonly string[] Campaign = ["ai_c2_catapult", "ai_c5_pirates", "ai_c6_severin"];

    static Sadk.Engine.Registry.Registry? WithTough() => MatchKit.RegistryWith(r =>
    {
        foreach (var stage in new[] { DataSubStage.Definitions, DataSubStage.Updates })
            Assert.Empty(XmlDefinitions.Apply(r, "tough", stage, new[] { ("defs/tough.xml", Encoding.UTF8.GetBytes(Tough)) }));
    });

    static FreeGameSetup OnMap(Sadk.Engine.Registry.Registry registry, string name = "MP_2P_steinfjord")
    {
        var declared = new ModSettings();
        declared.DeclareMod("core.game", new[] { typeof(Core.Game.PlayerTable).Assembly });
        var setup = new FreeGameSetup(registry) { SlotSetting = declared.Find };
        var map = MatchKit.Map(name);
        setup.SetMap(map.Ref.Path, map.Map);
        return setup;
    }

    [Fact]
    public void TheListIsTheLevelsThenTheOfferedProfilesThatAreNoLevel()
    {
        if (!MatchKit.Available) return;
        // without a mod: the three levels alone, by core.game's own texts (the original's tables have no plain Easy .. Hard)
        var plain = AiDifficulties.Of(MatchKit.Registry);
        Assert.Equal([("!core.game.ai.easy", (int?)0, ""), ("!core.game.ai.medium", 1, ""), ("!core.game.ai.hard", 2, "")], plain.Select(d => (d.Text, d.Level, d.Profile)));
        Assert.All(plain, d => Assert.True(d.IsLevel));
        // the type combo chooses who sits there, no level among its entries
        var setup = OnMap(MatchKit.Registry);
        Assert.Equal(["!Closed", FreeGameSetup.AiEntry], setup.TypeEntries);
        Assert.Equal([FreeGameSetup.AiEntry], setup.WatchEntries);
        Assert.Equal(plain, setup.Difficulties);

        // a mod's offered profiles follow the levels by their titles (else their names); the one it withdraws is not listed
        if (WithTough() is not { } tough) return;
        var list = AiDifficulties.Of(tough);
        Assert.Equal([("!core.game.ai.easy", (int?)0, ""), ("!core.game.ai.medium", 1, ""), ("!core.game.ai.hard", 2, ""), ("!tough.title", 2, "tough.tough"), ("Odd", null, "tough.odd")],
            list.Select(d => (d.Text, d.Level, d.Profile)));
        Assert.False(tough.Get<AiProfileDef>(BaseKinds.AiProfile, "tough.helper").Offered);
        Assert.Equal(list, new FreeGameSetup(tough).Difficulties);
    }

    /// <summary>
    /// The rows' words (the maintainer's, 2026-12-21): the computer "AI" beside the original's "Player", its levels "Easy",
    /// "Medium", "Hard", as core.game's own texts in every language it ships; the original's tables have none of them.
    /// </summary>
    [Theory]
    [InlineData("en", "AI", "Easy", "Medium", "Hard")]
    [InlineData("de", "KI", "Leicht", "Mittel", "Schwierig")]
    public void TheRowsSayAiAndItsLevelsInCoreGamesWords(string language, string ai, string easy, string medium, string hard)
    {
        var table = File.ReadLines(Path.Combine(Repo(), "src", "Base", "core.game", "assets", "game", "language", language, "core.game.txt"))
            .Select(l => l.Split('\t')).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
        Assert.Equal([ai, easy, medium, hard],
            new[] { FreeGameSetup.AiEntry, "!core.game.ai.easy", "!core.game.ai.medium", "!core.game.ai.hard" }.Select(k => table[k]));
    }

    [Fact]
    public void TheCampaignsProfilesAreNotOfferedAndAMapScriptStillStartsThem()
    {
        if (!MatchKit.Available) return;
        var list = AiDifficulties.Of(MatchKit.Registry);
        var check = AiDifficulties.ProfileCheck(MatchKit.Registry);
        var setup = OnMap(MatchKit.Registry);
        setup.SetType(1, 1);
        foreach (var key in Campaign)
        {
            // the data defines it, core.game's own data withdraws it from the set-ups
            Assert.False(MatchKit.Registry.Get<AiProfileDef>(BaseKinds.AiProfile, key).Offered);
            Assert.DoesNotContain(list, d => d.Profile == key);
            Assert.False(check(Setting, key));
            setup.SetValue(1, Setting, key);
            Assert.Empty(setup.Slot(1).Values);
        }
        // another setting is not the list's
        Assert.True(check("slots.handicap", "ai_c5_pirates"));

        // C05's call: logic.ai_enable with the pirates' profile on a computer slot
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var script = new MapScriptFile("script/test.lua", Encoding.Latin1.GetBytes("""
            function onLogicTick(t)
              if t ~= 0 then return end
              logic.ai_disable(1)
              logic.ai_enable(1, ai_c5_pirates)
            end
            """));
        var world = new World(MatchKit.Catalog(), MatchKit.Setup(loaded),
            new WorldInputs(MatchKit.Registry, loaded.Map, new MapScriptSource(script, MatchKit.Vfs, MatchKit.ScriptSupport)));
        MatchKit.Host(world).Step(3);
        var ai = world.System<ComputerPlayerSystem>().AiPlayers[1];
        Assert.True(ai.Active);
        Assert.Equal(MatchKit.Registry.Get(BaseKinds.AiProfile, "ai_c5_pirates").OriginalId!.Value, ai.ProfileId);
    }

    [Fact]
    public void EachChoiceSetsTheSeatsLevelAndItsProfile()
    {
        if (WithTough() is not { } tough) return;
        var setup = OnMap(tough);
        // the player's row has no list and takes no difficulty
        Assert.False(setup.ShowsDifficulty(0));
        Assert.Equal(-1, setup.DifficultyEntry(0));
        var human = setup.Slot(0);
        setup.SetDifficulty(0, 2);
        Assert.Equal(human, setup.Slot(0));

        // a computer: a level sets the level and no profile, a profile sets it and its level where the set-ups offer that,
        // else the seat keeps its level
        setup.SetType(1, 0);
        Assert.False(setup.ShowsDifficulty(1));
        setup.SetType(1, 1);
        Assert.True(setup.ShowsDifficulty(1));
        (int, string?, int) Seat() => (setup.Slot(1).AiLevel, setup.Slot(1).Values.GetValueOrDefault(Setting), setup.DifficultyEntry(1));
        setup.SetDifficulty(1, 1);
        Assert.Equal((1, null, 1), Seat());
        setup.SetDifficulty(1, 3);
        Assert.Equal((2, "tough.tough", 3), Seat());
        setup.SetDifficulty(1, 4);
        Assert.Equal((2, "tough.odd", 4), Seat());
        setup.SetDifficulty(1, 0);
        Assert.Equal((0, null, 0), Seat());
        setup.SetDifficulty(1, 4);
        Assert.Equal((0, "tough.odd", 4), Seat());
        setup.SetDifficulty(1, 99);
        Assert.Equal((0, "tough.odd", 4), Seat());
        // a computer stays one with its difficulty; a closed row holds none, a computer again starts at its level
        setup.SetType(1, 1);
        Assert.Equal((0, "tough.odd", 4), Seat());
        setup.SetDifficulty(1, 3);
        var spec = setup.SlotSpec(activeOnly: true);
        setup.SetType(1, 0);
        Assert.Empty(setup.Slot(1).Values);
        Assert.Equal(-1, setup.DifficultyEntry(1));
        setup.SetType(1, 1);
        Assert.Equal((2, null, 2), Seat());

        // the start's slot list carries the choice, and the world plays the chosen profile with the level
        var map = MatchKit.Map("MP_2P_steinfjord");
        var slots = MatchSetups.ParseSlots(spec, tough, MatchSetup.DefaultSlots);
        Assert.Equal((2, "tough.tough"), (slots[1].AiLevel, slots[1].Values[Setting]));
        var world = new World(MatchKit.Catalog(), MatchKit.Setup(map, (i, s) => i == 1 ? slots[1] with { Kind = SlotKind.Computer } : s),
            new WorldInputs(tough, map.Map));
        Assert.Equal(tough.Get(BaseKinds.AiProfile, "tough.tough").Id, world.System<ComputerPlayerSystem>().AiPlayers[1].ProfileId);
        Assert.Matches("_AI_2_1$", world.System<Core.Game.PlayerTable>()[1].Name);
    }

    /// <summary>
    /// A set-up, room or save from before the list (the slot column offered every profile, the levels' too) shows its entry: a
    /// chosen level's profile its level's, a profile the list does not offer (the campaign's, one no mod defines) its level's, said
    /// to be hidden; no choice its level's. The world plays what the set-up stores (AiProfileRuleTests): the list is the set-ups'.
    /// </summary>
    [Fact]
    public void AnOlderSetUpShowsItsEntry()
    {
        if (!MatchKit.Available) return;
        var list = AiDifficulties.Of(MatchKit.Registry);
        int Entry(int level, string? profile, out bool hidden) => AiDifficulties.EntryOf(list, MatchKit.Registry, level, profile, out hidden);
        Assert.Equal((1, false), (Entry(1, null, out bool h0), h0));
        Assert.Equal((1, false), (Entry(1, "", out bool h1), h1));
        Assert.Equal((2, false), (Entry(0, "ai_strong", out bool h2), h2));
        Assert.Equal((0, false), (Entry(2, "ai_weak", out bool h3), h3));
        Assert.Equal((1, true), (Entry(1, "ai_c5_pirates", out bool h4), h4));
        Assert.Equal((2, true), (Entry(2, "test.nope", out bool h5), h5));
        Assert.Equal((-1, false), (Entry(7, null, out bool h6), h6));
        // the host's checks: a level's profile is a choice (as its level), a level the list lacks is not
        var level = AiDifficulties.LevelCheck(MatchKit.Registry);
        Assert.Equal([true, true, true, false, false], new[] { 0, 1, 2, 3, -1 }.Select(level));
        var profile = AiDifficulties.ProfileCheck(MatchKit.Registry);
        Assert.Equal([true, true, false, false], new[] { "", "ai_strong", "ai_c6_severin", "test.nope" }.Select(v => profile(Setting, v)));
        // a seat that becomes a computer keeps an offered level, else takes the lowest
        Assert.Equal((2, 0), (AiDifficulties.StartLevel(list, 2), AiDifficulties.StartLevel(list, 5)));
    }

    /// <summary>
    /// A save of a seat with a profile the list no longer offers (a campaign's, chosen in the former slot column) loads and plays
    /// it: the world keeps the stored value; the set-ups would show its level.
    /// </summary>
    [Fact, Heavy]
    public void AnOlderSaveWithAHiddenProfileLoadsAndPlaysIt()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.Setup(map, (i, s) => i == 1 ? (s with { AiLevel = 1 }).WithValue(Setting, "ai_c5_pirates") : s));
        var host = MatchKit.Host(world);
        host.Step(10);
        var loaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(world.Save(world.CurrentClock), MatchKit.Registry));
        Assert.Equal("ai_c5_pirates", loaded.Setup.Slots[1].Values[Setting]);
        Assert.Equal(MatchKit.Registry.Get(BaseKinds.AiProfile, "ai_c5_pirates").Id, loaded.System<ComputerPlayerSystem>().AiPlayers[1].ProfileId);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        AiDifficulties.EntryOf(AiDifficulties.Of(MatchKit.Registry), MatchKit.Registry, 1, loaded.Setup.Slots[1].Values[Setting], out bool hidden);
        Assert.True(hidden);
    }

    static void PumpUntil(Func<bool> condition, params NetSession[] sessions)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            foreach (var s in sessions) s.Pump();
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("the sessions did not get there");
            Thread.Sleep(2);
        }
        foreach (var s in sessions) s.Pump();
    }

    /// <summary>
    /// A room's host chooses a computer seat's difficulty with the overlays' checks (<see cref="NetSessionOptions.AcceptAiLevel"/>,
    /// <see cref="NetSessionOptions.AcceptComputerValue"/> from <see cref="AiDifficulties"/>): the guest sees the level and the
    /// profile, both start from them; a level the list lacks, a campaign's profile and one no mod defines are refused and leave the
    /// seat as it was; a human seat's level is no seat's to set. No message changes (SetupBytesTests).
    /// </summary>
    [Fact]
    public void ARoomsHostChoosesADifficultyTheGuestSeesAndRefusesOneNotOffered()
    {
        if (WithTough() is not { } tough) return;
        var settings = new ModSettings();
        settings.DeclareMod("core.game", new[] { typeof(ComputerPlayerSystem) });
        var hub = new LoopbackHub();
        var commands = new CommandRegistry();
        using var host = NetSession.HostRoom(hub.Host(), commands, new NetSessionOptions
        {
            Name = "Host", PingSeconds = null, AcceptSlotValue = SlotColumn.Accepts(settings, tough), SlotSetting = settings.Find,
            AcceptAiLevel = AiDifficulties.LevelCheck(tough), AcceptComputerValue = AiDifficulties.ProfileCheck(tough),
        }, "map", NetGuid.Empty, 3);
        using var guest = NetSession.Join(hub.Join(), commands, new NetSessionOptions { Name = "Ada", PingSeconds = null, SlotSetting = settings.Find });
        PumpUntil(() => guest.LocalSlot == 1, host, guest);
        Assert.True(host.SetSlotSetup(2, SlotKindNet.Ai, 0, 2, 2, 2));
        var list = AiDifficulties.Of(tough);

        // the host's choice of the mod's profile: its level and the profile, as the dialog sends them
        var (level, profile) = AiDifficulties.Choose(list[3], host.Description.Slots[2].AiLevel);
        Assert.True(host.SetSlotValues(2, new[] { (Setting, profile!) }));
        Assert.True(host.SetSlotAiLevel(2, (sbyte)level));
        PumpUntil(() => guest.Description.Slots[2].AiLevel == 2 && guest.Description.Slots[2].Values.Count == 1, host, guest);
        Assert.Equal(new[] { (Setting, "tough.tough") }, guest.Description.Slots[2].Values);
        Assert.Equal(3, AiDifficulties.EntryOf(list, tough, guest.Description.Slots[2].AiLevel, guest.Description.Slots[2].Values[0].Value));

        // refused: a level the list lacks, a campaign's profile, a profile no mod defines, the withdrawn one; the seat as it was
        Assert.False(host.SetSlotAiLevel(2, 3));
        Assert.False(host.SetSlotAiLevel(2, -1));
        foreach (var refused in new[] { "ai_c5_pirates", "test.nope", "tough.helper" })
            Assert.False(host.SetSlotValues(2, new[] { (Setting, refused) }));
        Assert.Equal((2, "tough.tough"), (host.Description.Slots[2].AiLevel, host.Description.Slots[2].Values.Single().Value));
        // a level: the level and no profile
        Assert.True(host.SetSlotValues(2, Array.Empty<(string, string)>()));
        Assert.True(host.SetSlotAiLevel(2, 0));
        PumpUntil(() => guest.Description.Slots[2].AiLevel == 0 && guest.Description.Slots[2].Values.Count == 0, host, guest);
        Assert.Equal(0, AiDifficulties.EntryOf(list, tough, 0, null));
        // a human's seat has no level to set
        Assert.False(host.SetSlotAiLevel(1, 1));

        // both start with the host's choice
        Assert.True(host.SetSlotValues(2, new[] { (Setting, "tough.odd") }));
        Assert.True(guest.SendPlayerReady(true));
        PumpUntil(() => host.Description.Slots[1].ReadyState == 1, host, guest);
        Assert.True(host.StartLoading());
        PumpUntil(() => host.LoadingRequested && guest.LoadingRequested, host, guest);
        var setups = new[] { host, guest }.Select(s => s.BuildRoomSetup(new MapRef("maps/room", "h"))).ToArray();
        Assert.All(setups, s => Assert.Equal((SlotKind.Computer, 0, "tough.odd"), (s.Slots[2].Kind, s.Slots[2].AiLevel, s.Slots[2].Values[Setting])));
    }

    /// <summary>
    /// The set-ups' layouts after core.game's patches: each row holds the difficulty list where the original draws its avatar,
    /// the slot column below it with two places, and the free game's team button a text for a team's number; the free game's
    /// emblems come from the table (<see cref="FreeGamePanel.TeamChildren"/>), the original's six the layout's own, a team a mod
    /// gives one an emblem more.
    /// </summary>
    [Fact]
    public void TheRowsHoldTheDifficultyListAndTheTeamsNumber()
    {
        if (TestPaths.Conversion() is not { } conversion) return;
        using var vfs = new Sadk.Engine.Assets.VirtualFileSystem();
        vfs.Mount(new Sadk.Engine.Assets.DirectoryLayer("install", Path.Combine(conversion, "data")));
        var mod = new Sadk.Engine.Assets.DirectoryLayer("mod:core.game", Path.Combine(Repo(), "src", "Base", "core.game"));
        var docs = new PresentationDocuments(vfs, new[] { ("core.game", (Sadk.Engine.Assets.VfsLayer)mod) }, _ => { });
        foreach (var file in new[] { FreeGamePanel.LayoutFile, "lobby/ui/layout/lobbySetupGameDialog.xml" })
        {
            var root = docs.Get(file)!.Root!;
            Assert.False(docs.Problems.HasErrors, string.Join("\n", docs.Problems.Select(p => p.Message)));
            var difficulty = root.Element(SlotColumn.RowTemplate)!.Element(FreeGamePanel.DifficultyName)!;
            Assert.Equal("0 41", (string?)difficulty.Element("deployment")!.Attribute("offset"));
            Assert.Equal("!AI Difficulty", (string?)difficulty.Descendants("tip").Single().Attribute("description"));
            var column = root.Element(SlotColumn.Template)!.Element("deployment")!;
            Assert.Equal(("0 60", "106 38"), ((string?)column.Attribute("offset"), (string?)column.Attribute("size")));
            Assert.Equal(2, SlotColumn.Places(38, 19));
        }
        var team = docs.Get(FreeGamePanel.LayoutFile)!.Root!.Element(SlotColumn.RowTemplate)!.Element("PlayerTeam")!;
        Assert.Equal("Mini_Silk", (string?)team.Element("text")!.Attribute("font"));
        string?[] Children(XElement t) => t.Elements().Where(e => e.Name.LocalName.StartsWith("team")).Select(e => (string?)e.Attribute("template")).ToArray();
        var original = Children(team);
        var copy = new XElement(team);
        FreeGamePanel.TeamChildren(copy, TeamEmblems.Base);
        Assert.Equal(original, Children(copy));
        Assert.Equal(7, original.Length);
        // a mod's emblem for the eighth team: team8 after the six, the seventh team its number
        var more = TeamEmblems.Build(XDocument.Parse("""<TeamEmblems><Team id="7" template="t_mod_emblem"/></TeamEmblems>"""));
        FreeGamePanel.TeamChildren(copy, more);
        Assert.Equal(original.Append("t_mod_emblem"), Children(copy));
        Assert.Equal("team8", copy.Elements().Last(e => e.Name.LocalName.StartsWith("team")).Name.LocalName);
        Assert.Equal((null, "7"), more.Look(6));
        Assert.Equal(("t_mod_emblem", ""), more.Look(7));
        Assert.Equal("text", copy.Elements().Last().Name.LocalName);
    }

    static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
}
