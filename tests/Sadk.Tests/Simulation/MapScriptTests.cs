using System.Text;
using Core.Game;
using Core.Game.AI;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The map script host (lua-runtime.md; docs/remake/lua.md §4, §5) on the converted data: the binding conventions on a
/// small script of our own, and the campaign maps' own scripts (C01..C11) running headless, their cinematics finished at once
/// as a presentation that skips them would.
/// </summary>
public sealed class MapScriptTests
{
    /// <summary>
    /// A world with its host, stepped tick by tick; every cinematic a script starts is finished by the command before the
    /// next tick (unless <see cref="FinishCinematics"/> is off).
    /// </summary>
    sealed class Run
    {
        public Run(World world, Func<World, SimHost>? host = null)
        {
            World = world;
            Host = (host ?? (w => MatchKit.Host(w)))(world);
            Events.AddRange(Host.Flush().Records.SelectMany(r => r.Events.ToArray()).Select(e => (-1, e)));
        }

        public World World { get; }
        public SimHost Host { get; }
        public List<(int Tick, SimEvent Event)> Events { get; } = new();
        public List<uint> Checksums { get; } = new();
        public bool FinishCinematics { get; set; } = true;
        public int Cinematics { get; private set; }
        public MapScriptSystem Script => World.System<MapScriptSystem>();

        public void Step(int ticks)
        {
            for (int i = 0; i < ticks; i++)
                foreach (var r in Host.Step(1).Records)
                {
                    var events = r.Events.ToArray();
                    Events.AddRange(events.Select(e => (r.Tick, e)));
                    // the records of the original's checksum: a loaded campaign's sacrifices differ in what their save leaves out
                    // (docs/known-bugs.md, "A load does not keep two values the state hash holds")
                    Checksums.Add(SimKit.Records(World));
                    if (FinishCinematics && events.Any(e => e is ScriptUi { Function: "menu.startCinematic" }))
                    {
                        Assert.True(Host.Submit(new CinematicFinished(), force: true).Queued);
                        Cinematics++;
                    }
                }
        }

        public IEnumerable<T> Of<T>() => Events.Select(e => e.Event).OfType<T>();
    }

    static World ScriptedWorld(string source, string map = "MP_2P_steinfjord", List<string>? log = null)
    {
        var loaded = MatchKit.Map(map);
        var script = new MapScriptFile("script/test.lua", Encoding.Latin1.GetBytes(source));
        return new World(MatchKit.Catalog(), MatchKit.Setup(loaded),
            new WorldInputs(MatchKit.Registry, loaded.Map, new MapScriptSource(script, MatchKit.Vfs, MatchKit.ScriptSupport) { Log = log is null ? null : log.Add }));
    }

    /// <summary>
    /// The functions of the original's <c>logic</c>, <c>gfx</c>, <c>menu</c>, <c>ui</c> and <c>txt</c> tables (lua-surface.md §3.4 to
    /// §3.6): 168 names.
    /// </summary>
    static readonly string[] OriginalFunctions =
    {
        "gfx.createParticel", "logic.ai_allowAttack", "logic.ai_allowAttackingPlayer", "logic.ai_allowHarborPosition", "logic.ai_disable",
        "logic.ai_enable", "logic.ai_enableCatapultsLocal", "logic.ai_enableCoinProduction", "logic.ai_enableExpansion", "logic.ai_enableForesting",
        "logic.ai_enableNeeds", "logic.ai_enableSacrifices", "logic.ai_enableShipConstruction", "logic.ai_forbidAttackingPlayer", "logic.ai_forbidHarborPosition",
        "logic.ai_isEnabled", "logic.ai_setAllowedAttackCount", "logic.ai_setAttackEnable", "logic.getRandom", "logic.getSpeed",
        "logic.getTick", "logic.map_createChest", "logic.map_createDeposit", "logic.map_createDoodad", "logic.map_exchangePatternType",
        "logic.map_exploreArea", "logic.map_forEachDoodad", "logic.map_getTerritoryPlayerId", "logic.map_killDeposits", "logic.map_removeDoodads",
        "logic.map_searchConstructionPlace", "logic.na_createShip", "logic.na_destroyShip", "logic.na_getShipCount", "logic.na_isShipAtPosition",
        "logic.na_isShipAtRoutePosition", "logic.na_isShipOnRoute", "logic.na_sendShip", "logic.na_sinkShipOnRoute", "logic.pl_changePlayer",
        "logic.pl_changeTeam", "logic.pl_clearResource", "logic.pl_getBuildingCount", "logic.pl_getBuildingProductivity", "logic.pl_getConstructionCount",
        "logic.pl_getGoodAmount", "logic.pl_getMilitaryStrength", "logic.pl_getMobileGoodAmount", "logic.pl_getPositionUnderAttack", "logic.pl_getProducedGoodCount",
        "logic.pl_getReachedPlayerPosition", "logic.pl_getRegionSize", "logic.pl_getSacrificeState", "logic.pl_getStreetCount", "logic.pl_getTribe",
        "logic.pl_getUser", "logic.pl_halfResources", "logic.pl_hasCastle", "logic.pl_hasReachedPlayer", "logic.pl_isAttacking",
        "logic.pl_isPlayerSpotted", "logic.pl_isUnderAttack", "logic.pl_removeResource", "logic.pl_sacrificeStarted", "logic.pl_sacrificeStartedOnContinent",
        "logic.pl_sendOrderSacrificeMessage", "logic.pl_setName", "logic.q_add", "logic.q_failed", "logic.q_finish",
        "logic.q_hide", "logic.q_isFailed", "logic.q_isFinished", "logic.q_isValid", "logic.q_isVisible",
        "logic.q_remove", "logic.q_reset", "logic.q_updateInfo", "logic.sd_getValue", "logic.sd_setValue",
        "logic.se_activateNPC", "logic.se_createSettler", "logic.se_deactivateNPC", "logic.se_isSettlerOnPosition", "logic.se_moveNPCTo",
        "logic.se_moveNPCToFine", "logic.se_NPCLookAt", "logic.vi_addGoodsToDepot", "logic.vi_allBuildingsDestroyed", "logic.vi_changePlayerOfBuilding",
        "logic.vi_countMilitaryBuildings", "logic.victory_setupQuests", "logic.vi_destroyBuilding", "logic.vi_destroyBuildingsInArea", "logic.vi_enableProduction",
        "logic.vi_forEachBuilding", "logic.vi_getBuildingPosition", "logic.vi_getFirstBuildingPosition", "logic.vi_isBuildingAtPosition", "logic.vi_isMilitaryBuildingAtContinent",
        "logic.vi_isSacrificeBuildingAtContinent", "logic.vi_orderSacrifice", "logic.vi_startSacrifice", "menu.addCinematicPage", "menu.addCutsceneDebugName",
        "menu.addDebriefing", "menu.addExtro", "menu.addMinimapSymbol", "menu.addPage", "menu.addPicture",
        "menu.addResource", "menu.addSacrifice", "menu.addTutorialPage", "menu.allowActions", "menu.clearResources",
        "menu.createBuilding", "menu.createBuildingWithSettler", "menu.createLetter", "menu.createStreet", "menu.lockBuilding",
        "menu.lockJob", "menu.lockSacrifice", "menu.openBookDialog", "menu.removeMinimapSymbol", "menu.setLanguage",
        "menu.setPlayerColor", "menu.setVideoVoiceStream", "menu.showMinimap", "menu.showSacrificeEffect", "menu.startCinematic",
        "menu.unlockBuilding", "menu.unlockJob", "menu.unlockSacrifice", "menu.updateCinematic", "txt.isValid",
        "ui.bringToFront", "ui.centerCursor", "ui.createCheckedButton", "ui.createIcon", "ui.createLabel",
        "ui.createPicture", "ui.createTextBlock", "ui.enable", "ui.enableAllButtons", "ui.enableClipping",
        "ui.enableObject", "ui.fadeIn", "ui.fadeOut", "ui.infoLabel", "ui.infoLabel2",
        "ui.infoPicture", "ui.infoText", "ui.isDialogCreated", "ui.setAlignX", "ui.setAlignY",
        "ui.setAlpha", "ui.setAnchor", "ui.setContent", "ui.setFocus", "ui.setHeight",
        "ui.setMarkFlag", "ui.setName", "ui.setOpacity", "ui.setVisible", "ui.setWidth",
        "ui.setXpos", "ui.setYpos", "ui.show",
    };

    [Fact]
    public void EveryFunctionOfTheOriginalsTablesExists()
    {
        if (!MatchKit.Available) return;
        Assert.Equal(168, OriginalFunctions.Length);
        var run = new Run(ScriptedWorld("-- no code: the tables only"));
        var lua = run.Script.Lua!;
        var absent = OriginalFunctions.Where(n =>
        {
            var parts = n.Split('.');
            return lua.GetGlobal(parts[0]) is not Sadk.Engine.Lua.ILuaTable t || t.Get(parts[1]) is not Sadk.Engine.Lua.LuaOpaque;
        }).ToList();
        Assert.Empty(absent);
    }

    [Fact]
    public void TheCallbacksRunInTheOriginalsOrderWithTheVocabulary()
    {
        if (!MatchKit.Available) return;
        var log = new List<string>();
        var world = ScriptedWorld("""
            order = "chunk:" .. logic.getTick()
            hasPlayers = logic.pl_getUser()
            function onStarted() order = order .. ",started:" .. logic.getTick() end
            function onLoaded() order = order .. ",loaded:" .. logic.getTick() end
            function onLogicTick(t) logic.sd_setValue("last", t) ; order = order .. ",tick" .. t end
            -- the property scripts' globals and helper functions are there
            vocab = woodCutter .. "/" .. SizeMilitary .. "/" .. type(setPattern)
            """, log: log);
        var run = new Run(world);
        run.Step(3);
        var lua = run.Script.Lua!;
        Assert.Equal("chunk:-1,started:-1,loaded:-1,tick0,tick1,tick2", lua.GetGlobal("order"));
        Assert.Equal($"{(double)world.Registry!.Get(Sadk.Engine.Content.BaseKinds.Building, "woodCutter").OriginalId!.Value}/64/function", lua.GetGlobal("vocab"));
        Assert.Equal(2, run.Script.Data["last"]);
        Assert.Equal(0, run.Script.ErrorCount);
        Assert.Empty(run.Script.Reports);
    }

    [Fact]
    public void TheBindingsKeepTheOriginalsConventions()
    {
        if (!MatchKit.Available) return;
        var world = ScriptedWorld("""
            function onStarted()
              logic.sd_setValue("f", 2.9) ; logic.sd_setValue("n", -2.9) ; logic.sd_setValue("b", true)
              missing = logic.sd_getValue("absent")
              -- a failed guard gives no value: neither false nor 0
              badSlot = logic.q_isValid(40)
              unused = logic.q_isFinished(3)
              notFalse = (logic.q_isFinished(3) == false)
              logic.q_add(3, "Q", 1, 10, 12, 0)          -- 0 is true: visible
              logic.q_add(3, "other", 0, -1, -1, true)   -- the slot is in use: nothing
              logic.q_updateInfo(3, "" .. (60 * 0.34))   -- single precision, %.14g
              valid = logic.q_isValid(3)
              before = logic.getTick()
            end
            """);
        var run = new Run(world);
        var script = run.Script;
        var lua = script.Lua!;
        Assert.Equal((2, -2, 0), (script.Data["f"], script.Data["n"], script.Data["b"]));
        Assert.Null(lua.GetGlobal("missing"));
        Assert.Null(lua.GetGlobal("badSlot"));
        Assert.Null(lua.GetGlobal("unused"));
        Assert.Equal(false, lua.GetGlobal("notFalse"));
        Assert.Equal(true, lua.GetGlobal("valid"));
        var q = script.Quests[3];
        Assert.Equal((1, "Q", new MapPos(10, 12), true, "20.39999961853"), (q.Kind, q.Id, q.Marker, q.Visible, q.Text));
        // before the first tick q_add posts no message
        Assert.DoesNotContain(run.Of<MessagePosted>(), m => m.MessageKey == "!New sub quest");
    }

    [Fact]
    public void GetRandomDrawsOnceFromTheSimulationGenerator()
    {
        if (!MatchKit.Available) return;
        var plain = new Run(ScriptedWorld("function onLoaded() end"));
        var drawing = new Run(ScriptedWorld("function onLoaded() r = logic.getRandom(9) ; z = logic.getRandom(nil) end"));
        Assert.Equal(plain.World.Random.Draws + 2, drawing.World.Random.Draws);
        var r = (double)drawing.Script.Lua!.GetGlobal("r")!;
        Assert.InRange(r, 0, 9);
        Assert.Equal(0.0, drawing.Script.Lua.GetGlobal("z"));
    }

    [Fact]
    public void AnErrorAbortsTheCallbackAtTheStatementAndTheNextTickRunsAgain()
    {
        if (!MatchKit.Available) return;
        var run = new Run(ScriptedWorld("""
            count = 0
            function onLogicTick(t)
              count = count + 1
              local x = logic.sd_getValue("absent") >= 1   -- no value compared with a number
              count = count + 100
            end
            """));
        run.Step(3);
        Assert.Equal(3.0, run.Script.Lua!.GetGlobal("count"));
        Assert.Equal(3, run.Script.ErrorCount);
        Assert.Single(run.Script.Reports);      // reported once
    }

    /// <summary>
    /// The campaign maps C01..C11 build and run 5000 ticks with their scripts: no exception leaves the host, every function a
    /// script calls exists (an unbuilt binding is reported, not a nil call), and the scripts' errors are counted. The
    /// <c>logic.ai_*</c> calls reach the computer players (<see cref="CampaignAi"/>) without an unbuilt report, and offline no
    /// <c>!DEFEAT</c> letter is written, also on the maps that store a kind-3 slot (C01, C04).
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData("C01")]
    [InlineData("C02")]
    [InlineData("C03")]
    [InlineData("C04")]
    [InlineData("C05")]
    [InlineData("C06")]
    [InlineData("C07")]
    [InlineData("C08")]
    [InlineData("C09")]
    [InlineData("C10")]
    [InlineData("C11")]
    public void TheCampaignMapsRunTheirScripts(string name)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(name);
        Assert.True(map.IsCampaign);
        Assert.NotNull(map.Script);
        var log = new List<string>();
        var run = new Run(MatchKit.BuildScripted(map, log));
        Assert.Equal(1, run.World.Setup.MapType);
        Assert.True(run.Script.HasScript);
        var (sample, end) = CampaignAi.TryGetValue(name, out var check) ? check : (null, null);
        for (int i = 0; i < 50; i++)
        {
            run.Step(100);
            sample?.Invoke(run);
        }
        Assert.Equal(4999, run.World.Tick);
        end?.Invoke(run);
        Assert.DoesNotContain(run.Script.Reports, r => r.Contains("attempt to call a nil value", StringComparison.Ordinal));
        Assert.DoesNotContain(run.Script.Reports, r => r.Contains("internal error", StringComparison.Ordinal));
        Assert.DoesNotContain(run.Script.Reports, r => WiredAi.Any(f => r.Contains(f + " is not built", StringComparison.Ordinal)));
        Assert.DoesNotContain(run.Of<MessagePosted>(), m => m.MessageKey == "!DEFEAT");
        // every map sets up its quests: the scenario win condition and at least one main quest
        Assert.Equal(WinConditions.Scenario, run.World.System<VictorySystem>().WinCondition);
        Assert.Contains(run.Script.Quests.All, q => q.Kind == 0);
    }

    /// <summary>
    /// The <c>logic.ai_*</c> bindings on the computer player (lua-runtime.md §3.6, ai-player.md §2.5): the AI guard is the
    /// computer player's <c>bActive</c>, not the slot's kind; the switches take <c>Lua_ToBool</c> (0 is true); the lists append
    /// without a duplicate test and erase the first equal entry; an exclusion sets the game player's ignore-distance flag;
    /// <c>ai_enable</c> needs an active player and an inactive computer player, a human slot too; the AttackSystem's limiter is
    /// reported, once, only behind a passed guard.
    /// </summary>
    [Fact]
    public void TheAiBindingsDriveTheComputerPlayers()
    {
        if (!MatchKit.Available) return;
        var run = new Run(ScriptedWorld("""
            function onStarted()
              e0 = logic.ai_isEnabled(0) ; e1 = logic.ai_isEnabled(1) ; e9 = logic.ai_isEnabled(9)
              logic.ai_enableExpansion(1, false) ; logic.ai_enableNeeds(1, 0) ; logic.ai_allowAttack(1, nil)
              logic.ai_enableExpansion(0, false)
              logic.ai_forbidHarborPosition(1, 5, 6) ; logic.ai_forbidHarborPosition(1, 5, 6) ; logic.ai_forbidHarborPosition(1, 7, 8)
              logic.ai_forbidHarborPosition(1, -1, 6) ; logic.ai_allowHarborPosition(1, 5, 6) ; logic.ai_allowHarborPosition(1, 9, 9)
              logic.ai_forbidAttackingPlayer(1, 0) ; logic.ai_forbidAttackingPlayer(1, 8)
              logic.ai_setAttackEnable(0, true)
              logic.ai_setAllowedAttackCount(1, 3) ; logic.ai_setAllowedAttackCount(1, 4)
            end
            function onLogicTick(t)
              if t ~= 0 then return end
              logic.ai_disable(1)
              d1 = logic.ai_isEnabled(1)
              logic.ai_enable(1, ai_strong) ; logic.ai_enable(1, ai_weak)
              logic.ai_enable(0, ai_weak) ; logic.ai_enable(5, ai_weak)
              r0 = logic.ai_isEnabled(0) ; r1 = logic.ai_isEnabled(1)
            end
            """));
        var lua = run.Script.Lua!;
        Assert.Equal((false, true), (lua.GetGlobal("e0"), lua.GetGlobal("e1")));
        Assert.Null(lua.GetGlobal("e9"));
        var ai = Ai(run, 1);
        Assert.Equal((false, true, false, true), (ai.ExpansionEnabled, ai.NeedsEnabled, ai.AttackAllowed, ai.ShipConstructionEnabled));
        Assert.True(Ai(run, 0) is { Active: false, ExpansionEnabled: false });
        Assert.Equal(new[] { new MapPos(5, 6), new MapPos(7, 8) }, ai.ForbiddenHarborPositions);
        Assert.Equal(new[] { 0 }, ai.EnemyExclusions);
        Assert.True(ai.GamePlayer.Military.IgnoresDistanceTo(0));
        Assert.False(ai.IsEnemy(0));
        // the attack budget of the AI military's AttackSystem (S 005ade50): the last count; slot 0 (a human) fails the guard
        Assert.Equal(4, ai.Military.Attack.Budget);
        Assert.Equal(-1, Ai(run, 0).Military.Attack.Budget);
        Assert.Empty(run.Script.Reports);

        run.Step(1);
        Assert.Equal((false, true, true), (lua.GetGlobal("d1"), lua.GetGlobal("r1"), lua.GetGlobal("r0")));
        // re-activated with the strong profile and all switches on; the human slot 0 is played by a computer player now
        Assert.Equal((true, Profile("ai_strong"), true), (ai.Active, ai.ProfileId, ai.ExpansionEnabled));
        Assert.Equal((true, Profile("ai_weak")), (Ai(run, 0).Active, Ai(run, 0).ProfileId));
        Assert.False(Ai(run, 5).Active);
        Assert.NotEmpty(Ai(run, 0).Buildings);
    }

    /// <summary>
    /// The <c>logic.ai_*</c> bindings that drive the built computer player (all but the AttackSystem's limiter).
    /// </summary>
    static readonly string[] WiredAi =
    {
        "logic.ai_isEnabled", "logic.ai_enable", "logic.ai_disable", "logic.ai_allowAttack", "logic.ai_enableExpansion",
        "logic.ai_enableNeeds", "logic.ai_enableCoinProduction", "logic.ai_enableForesting", "logic.ai_enableCatapultsLocal",
        "logic.ai_enableSacrifices", "logic.ai_enableShipConstruction", "logic.ai_forbidHarborPosition", "logic.ai_allowHarborPosition",
        "logic.ai_forbidAttackingPlayer", "logic.ai_allowAttackingPlayer",
    };

    static AiPlayer Ai(Run run, int slot) => run.World.System<ComputerPlayerSystem>().AiPlayers[slot];

    static int Profile(string key) => MatchKit.Registry.Get(BaseKinds.AiProfile, key).OriginalId!.Value;

    /// <summary>
    /// What each campaign script does to its computer players in the first 5000 ticks (its <c>setupAis</c> /
    /// <c>setupPlayer</c> at the start, C06's <c>enableSeverinSacrifices</c> at tick 602), checked every 100 ticks (sample) and at
    /// the end. C01's and C11's switches come later (<c>templeToPlayer0</c>, <c>stopMcDoyle</c>); C03 calls none.
    /// </summary>
    static readonly Dictionary<string, (Action<Run>? Sample, Action<Run>? End)> CampaignAi = new()
    {
        // severinsBandits: ai_disable, then ai_enable with ai_c2_catapult
        ["C02"] = (null, run => Assert.Equal((true, Profile("ai_c2_catapult")), (Ai(run, 1).Active, Ai(run, 1).ProfileId))),
        // pirates 1 and 2 build no shipyard; pirateScots3 (slot 4, a computer slot of the map) is switched off at the start
        ["C04"] = (run =>
        {
            foreach (int p in new[] { 1, 2 })
                Assert.Equal((false, false), (Ai(run, p).ShipConstructionEnabled, Ai(run, p).Construction.Ships.Order.IsValid));
            Assert.Equal((SlotKind.Computer, true, false),
                (run.World.System<PlayerTable>()[4].Kind, run.World.System<PlayerTable>().IsActive(4), Ai(run, 4).Active));
        }, null),
        // wildScots: the pirates' profile, sacrifices off
        ["C05"] = (null, run => Assert.Equal((Profile("ai_c5_pirates"), false), (Ai(run, 1).ProfileId, Ai(run, 1).SacrificesEnabled))),
        // severin: its own profile, no forester ever; sacrifices off at the start and on again at tick 602
        ["C06"] = (run => Assert.Equal((false, false), (Ai(run, 2).ForestingEnabled, Ai(run, 2).Construction.Forester.Order.IsValid)),
            run => Assert.Equal((Profile("ai_c6_severin"), true), (Ai(run, 2).ProfileId, Ai(run, 2).SacrificesEnabled))),
        ["C07"] = (run => Assert.All(new[] { 1, 2 }, p => Assert.False(Ai(run, p).Construction.Ships.Order.IsValid || Ai(run, p).ShipConstructionEnabled)), null),
        // severin and friend may not attack; friend builds no ships
        ["C08"] = (null, run => Assert.Equal((false, true, false, false),
            (Ai(run, 1).AttackAllowed, Ai(run, 2).AttackAllowed, Ai(run, 3).AttackAllowed, Ai(run, 3).ShipConstructionEnabled))),
        ["C09"] = (run => Assert.All(new[] { 1, 2 }, p => Assert.False(Ai(run, p).Construction.Ships.Order.IsValid || Ai(run, p).ShipConstructionEnabled)), null),
        // the three computer players never count each other as enemies; the game players ignore each other's distance
        ["C10"] = (null, run =>
        {
            Assert.Equal(new[] { 2, 3 }, Ai(run, 1).EnemyExclusions);
            Assert.Equal(new[] { 3, 1 }, Ai(run, 2).EnemyExclusions);
            Assert.Equal(new[] { 2, 1 }, Ai(run, 3).EnemyExclusions);
            foreach (int p in new[] { 1, 2, 3 })
                foreach (int q in new[] { 1, 2, 3 }.Where(q => q != p))
                {
                    Assert.False(Ai(run, p).IsEnemy(q));
                    Assert.True(Ai(run, p).GamePlayer.Military.IgnoresDistanceTo(q));
                }
        }),
    };

    /// <summary>
    /// C01's opening as its script says (<c>setupQuests</c>): the quests <c>Intro</c> (slot 0) and <c>sawmillInfo</c> (slot 18) are
    /// active from the start; <c>Intro</c>'s target is met at once, so its cinematic plays at tick 0 and the quest machine waits
    /// for its end; then <c>Start</c> (slot 1) follows with its own cinematic, and after it the temple quest <c>C01_Q01</c>
    /// (slot 8, a visible main quest at the temple, 76/65), <c>ReachIce</c> (15), <c>EgyptReachPlace</c> (2) and the tutorial's
    /// <c>quests</c> (19).
    /// </summary>
    [Fact]
    public void C01OpensWithItsIntroThenTheTempleQuest()
    {
        if (!MatchKit.Available) return;
        var run = new Run(MatchKit.BuildScripted(MatchKit.Map("C01"))) { FinishCinematics = false };
        var quests = run.Script.Quests;
        Assert.Equal(WinConditions.Scenario, run.World.System<VictorySystem>().WinCondition);
        Assert.Equal(("Intro", 0, false), (quests[0].Id, quests[0].Kind, quests[0].Visible));
        Assert.Equal(("sawmillInfo", 1), (quests[18].Id, quests[18].Kind));
        Assert.Equal(2, quests.All.Count(q => q.InUse));

        // tick 0: Intro's target (questTarget_None) is met, its cinematic starts and the machine waits for its end
        run.Step(20);
        Assert.Single(run.Of<ScriptUi>(), u => u.Function == "menu.startCinematic");
        Assert.True(run.World.System<SacrificeSystem>().CinematicActive);
        // BeginCinematic S 00782b60: the computer players and the chests are stopped while it runs
        var ai = run.World.System<Core.Game.AI.ComputerPlayerSystem>();
        uint aiTick = ai.AiTick;
        Assert.False(ai.Enabled);
        Assert.False(run.World.System<Core.Game.Chests.ChestSystem>().Enabled);
        Assert.False(quests[0].Finished);
        Assert.False(quests[1].InUse);
        run.Step(5);
        Assert.Equal(aiTick, ai.AiTick);

        // the presentation ends it: Intro is finished, Start follows with the cinematic "1intro"
        Assert.True(run.Host.Submit(new CinematicFinished(), force: true).Queued);
        run.FinishCinematics = true;
        run.Step(5);
        Assert.True(quests[0].Finished);
        Assert.Equal("Start", quests[1].Id);
        // EndCinematic S 00782bb0: the players' byte kept at the start is back (true: they ran before), the chests enabled
        Assert.True(ai.Enabled || run.World.System<SacrificeSystem>().CinematicActive);
        Assert.True(run.World.System<Core.Game.Chests.ChestSystem>().Enabled || run.World.System<SacrificeSystem>().CinematicActive);
        Assert.Contains(run.Of<ScriptUi>(), u => u.Function == "menu.addCinematicPage" && u.Text(2) == "1intro");
        run.Step(5);
        Assert.True(quests[1].Finished);
        Assert.Equal(("C01_Q01", 0, true, new MapPos(76, 65)), (quests[8].Id, quests[8].Kind, quests[8].Visible, quests[8].Marker));
        Assert.Equal("ReachIce", quests[15].Id);
        Assert.Equal("EgyptReachPlace", quests[2].Id);
        Assert.Equal("quests", quests[19].Id);
        Assert.Contains(run.Of<MessagePosted>(), m => m is { MessageKey: "!New main quest", Player: 0, Type: 7 } && m.Args.SequenceEqual(new[] { "C01_Q01" }));
        Assert.False(run.World.System<SacrificeSystem>().CinematicActive);
    }

    [Heavy]
    [Fact]
    public void TheSameCampaignRunGivesTheSameChecksums()
    {
        if (!MatchKit.Available) return;
        var a = new Run(MatchKit.BuildScripted(MatchKit.Map("C01")));
        var b = new Run(MatchKit.BuildScripted(MatchKit.Map("C01")));
        a.Step(1500);
        b.Step(1500);
        Assert.Equal(a.Checksums, b.Checksums);
        Assert.Equal(a.World.ComputeStateHash(), b.World.ComputeStateHash());
        Assert.Equal(a.Script.Data, b.Script.Data);
        Assert.True(a.Cinematics > 0);
    }

    /// <summary>
    /// A campaign save loaded as the game loads it (<see cref="MatchMaps.ForSave"/>, <see cref="World.Load(SimulationCatalog, Sadk.Engine.Registry.Registry, SaveGame, MapScriptSource)"/> with the package's
    /// script) runs its map script again: <c>GameFile_LoadMap</c> S 005aa7b0 finds the script of the map the save was started
    /// from, its top-level chunk runs, <c>onLoaded</c> rebuilds the quest machine from the saved slots and replays the tutorial
    /// pages (lua-runtime.md §4.2, §7), and the match goes on as the run that was never saved. A load without the script left
    /// a campaign stuck at its next quest (the maintainer's C01 play-test, 2026-11-27: no McDoyle cutscene, no olympic flame
    /// after a quick load).
    /// </summary>
    [Fact]
    public void ACampaignSaveLoadedAsTheGameDoesRunsItsScript()
    {
        if (!MatchKit.Available) return;
        var (run, loaded) = SavedAndLoaded("C01", 30);
        Assert.True(loaded.World.View<IMapScriptView>()!.HasScript);
        Assert.Equal(run.Script.Quests.All.Select(q => (q.Id, q.Finished)), loaded.Script.Quests.All.Select(q => (q.Id, q.Finished)));
        Assert.Contains(loaded.Of<ScriptUi>(), u => u.Function == "menu.addTutorialPage" && u.Text(0) == "tutorial_02");
        int from = run.Checksums.Count;
        run.Step(100);
        loaded.Step(100);
        Assert.Equal(run.Checksums.Skip(from), loaded.Checksums);
        Assert.Equal(run.Script.Data, loaded.Script.Data);
    }

    /// <summary>
    /// The loaded C01 goes on with its quests: the egyptians reach their place at tick 2169 in both runs, EgyptReachPlace
    /// finishes and its follow-ups (C01_SQ02, ShowDialog2, the npcs tutorial) begin, with the same checksums.
    /// </summary>
    [Heavy]
    [Fact]
    public void ALoadedCampaignGoesOnWithItsQuests()
    {
        if (!MatchKit.Available) return;
        var (run, loaded) = SavedAndLoaded("C01", 2100);
        int from = run.Checksums.Count, fromEvents = run.Events.Count;
        run.Step(200);
        loaded.Step(200);
        Assert.Equal(run.Checksums.Skip(from), loaded.Checksums);
        Assert.Equal(run.Script.Quests.All.Select(q => (q.Id, q.Finished)), loaded.Script.Quests.All.Select(q => (q.Id, q.Finished)));
        static IEnumerable<(int, string, bool)> Quests(IEnumerable<(int Tick, SimEvent Event)> events) =>
            events.Where(e => e.Tick >= 0 && e.Event is QuestChanged).Select(e => (e.Tick, ((QuestChanged)e.Event).Id, ((QuestChanged)e.Event).Finished));
        Assert.Equal(Quests(run.Events.Skip(fromEvents)), Quests(loaded.Events));
        Assert.Contains(Quests(loaded.Events), q => q is (> 2100, "EgyptReachPlace", true));
        Assert.Equal("C01_SQ02", loaded.Script.Quests[5].Id);
    }

    // a campaign map run to a tick, saved, and the save loaded as the game loads it; both on the game's tick interval, so the
    // computer players' clock goes on across the save (MatchKit.GameSpeedHost)
    static (Run Run, Run Loaded) SavedAndLoaded(string mapName, int ticks)
    {
        var run = new Run(MatchKit.BuildScripted(MatchKit.Map(mapName)), MatchKit.GameSpeedHost);
        run.Step(ticks);
        var save = SaveGame.Parse(run.Host.Save(), MatchKit.Registry);
        var map = MatchMaps.ForSave(MatchKit.Vfs, save);
        Assert.Equal($"maps/{mapName}.sadkmap", map.Ref.Path);
        Assert.True(map.HasScript);
        var loaded = new Run(World.Load(MatchKit.Catalog(), MatchKit.Registry, save, map.ScriptSource(MatchKit.Vfs, MatchKit.ScriptSupport)),
            MatchKit.GameSpeedHost);
        return (run, loaded);
    }

    [Fact]
    public void TheSaveSectionRoundTripsAndAddsToTheStore()
    {
        if (!MatchKit.Available) return;
        var run = new Run(MatchKit.BuildScripted(MatchKit.Map("C01")));
        run.Step(30);
        var section = run.Script.CaptureSection();
        Assert.Equal(QuestSlots.Count, section.Quests.Count);
        Assert.Equal(section.Data.Select(d => d.Key).Order(StringComparer.Ordinal), section.Data.Select(d => d.Key));
        var other = new Run(ScriptedWorld("logic.sd_setValue('fromChunk', 7)"));
        other.Script.RestoreSection(section);
        Assert.Equal(7, other.Script.Data["fromChunk"]);
        Assert.Equal(section.Data.Count + 1, other.Script.Data.Count);
        Assert.Equal(section.Quests[8].Id, other.Script.Quests[8].Id);
    }
    /// <summary>
    /// <c>menu.createBuildingWithSettler</c> S 005d9ac0 for a territory building: three soldiers created on the cell and linked to
    /// the garrison, left in state 1 (<c>Settler::ctor</c> S 00656c20 with leaveBuilding 0; nothing in S 005d9ac0 sets a state).
    /// </summary>
    [Fact]
    public void CreateBuildingWithSettlerLeavesTheSoldiersReady()
    {
        if (!MatchKit.Available) return;
        var probe = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var cell = probe.System<StreetNetSystem>().FlagsOf(0)[0].Cell;
        for (int i = 0; i < 6; i++) cell = HexGrid.Step(cell, 0);
        var run = new Run(ScriptedWorld($$"""
            function onStarted() menu.createBuildingWithSettler(0, guardHouseBav, {{cell.X}}, {{cell.Y}}, good_soldierHalberd0) end
            """));
        var b = run.World.System<VillageSystem>().BuildingAt(cell);
        Assert.NotNull(b);
        var settlers = run.World.System<SettlerSystem>();
        var soldiers = b!.Military.Garrison.Select(id => settlers.ById(id)).ToList();
        Assert.Equal(3, soldiers.Count);
        Assert.All(soldiers, s => Assert.Equal(SettlerStates.Ready, Assert.IsType<Soldier>(s).State));
    }
    /// <summary>
    /// <c>menu.lockJob</c> and <c>menu.lockBuilding</c> fill lock maps 3 and 0 of the player entry: the map script view answers
    /// them (the build menu disables a locked type, <c>RebuildBuildingButtons</c> S 00634db0), and the village hands a
    /// building's owner's job locks to its soldier training (S 00569cb0, S 005698a0).
    /// </summary>
    [Fact]
    public void TheScriptsLocksReachTheBuildMenuAndTheTraining()
    {
        if (!MatchKit.Available) return;
        var world = ScriptedWorld("""
            function onStarted() menu.lockJob(0, good_soldierHalberd0) menu.lockBuilding(0, guardHouseBav) end
            """);
        var halberd = MatchKit.Registry.Get(BaseKinds.Good, "good_soldierHalberd0");
        var guardHouse = MatchKit.Registry.Get(BaseKinds.Building, "guardHouseBav");
        var view = world.View<IMapScriptView>()!;
        Assert.True(view.IsLocked(0, PlayerLocks.Jobs, halberd.Id));
        Assert.True(view.IsLocked(0, PlayerLocks.Buildings, guardHouse.Id));
        Assert.False(view.IsLocked(1, PlayerLocks.Jobs, halberd.Id));
        Assert.False(view.IsLocked(0, PlayerLocks.Buildings, halberd.Id));
        var village = world.System<VillageSystem>();
        Assert.True(village.JobLocksOf(village.DepotBuildings.First(b => b.Owner == 0)).IsLocked(halberd));
        Assert.False(village.JobLocksOf(village.DepotBuildings.First(b => b.Owner == 1)).IsLocked(halberd));
    }

    /// <summary>
    /// <c>MapModifier_FlushDirtyRects</c> S 006730e0, cell half, as core.game fixes it: the rectangle grown by 4 on every side
    /// and clamped (the original grows it only towards the minimum, S 006732c4..00673327).
    /// </summary>
    [Theory]
    [InlineData(10, 12, 20, 25, 6, 8, 24, 29)]
    [InlineData(2, 1, 3, 3, 0, 0, 7, 7)]
    [InlineData(70, 70, 79, 79, 66, 66, 79, 79)]
    [InlineData(40, 40, 40, 40, 36, 36, 44, 44)]
    public void ThePatternFlushRectGrowsOnEverySide(int x0, int y0, int x1, int y1, int ex0, int ey0, int ex1, int ey1) =>
        Assert.Equal(new GridRect(ex0, ey0, ex1, ey1), ResourceSystem.PatternFlushRect(new GridRect(x0, y0, x1, y1), 80, 80));

    /// <summary>
    /// <c>logic.map_exchangePatternType</c> S 005b00e0 → S 00674470: the cells set deferred, then one pattern announcement for the
    /// changed cells' rectangle and the construction flags of <see cref="ResourceSystem.PatternFlushRect"/> recomputed at once.
    /// </summary>
    [Fact]
    public void ExchangePatternTypeAnnouncesOnceAndRecomputesTheOriginalsRect()
    {
        if (!MatchKit.Available) return;
        var probe = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var map = probe.System<MapSystem>();
        var centre = probe.System<StreetNetSystem>().FlagsOf(0)[0].Cell;
        int from = map.PatternAt(centre);
        int to = -1;
        for (int x = 0; x < map.Width && to == -1; x++)
            for (int y = 0; y < map.Height; y++)
                if (map.PatternAt(new MapPos(x, y)) != from) { to = map.PatternAt(new MapPos(x, y)); break; }
        Assert.NotEqual(-1, to);
        var area = new GridRect(centre.X - 3, centre.Y - 3, centre.X + 3, centre.Y + 3);
        var changed = GridRect.Empty;
        for (int x = area.X0; x <= area.X1; x++)
            for (int y = area.Y0; y <= area.Y1; y++)
                if (map.PatternAt(new MapPos(x, y)) == from) changed = changed.Include(x, y);
        var run = new Run(ScriptedWorld($$"""
            function onLogicTick(t)
                if t == 0 then logic.map_exchangePatternType({{area.X1}}, {{area.Y1}}, {{area.X0}}, {{area.Y0}}, {{from}}, {{to}}) end
            end
            """));
        run.Step(1);
        var tick0 = run.Events.Where(e => e.Tick == 0).Select(e => e.Event).OfType<MapChanged>().ToList();
        int patterns = tick0.FindIndex(m => m.Layer == MapLayer.Patterns);
        Assert.Equal(changed, tick0[patterns].Rect);
        Assert.Single(tick0, m => m.Layer == MapLayer.Patterns);
        var flags = tick0.Skip(patterns + 1).Where(m => m.Layer == MapLayer.ConstructionFlags).ToList();
        Assert.NotEmpty(flags);
        Assert.Equal(ResourceSystem.PatternFlushRect(changed, map.Width, map.Height), flags[0].Rect);
        var after = run.World.System<MapSystem>();
        for (int x = area.X0; x <= area.X1; x++)
            for (int y = area.Y0; y <= area.Y1; y++)
                Assert.NotEqual(from, after.PatternAt(new MapPos(x, y)));
    }
    /// <summary>
    /// <c>logic.ai_disable</c> → <c>NAI::Player::Deactivate</c> S 005839a0: the expansion modules (S 00599fa0 ranking cleared,
    /// order invalidated, target kind 0; S 00590bf0 kinds 0, no source) and the economy modules (need creation, locksmith with
    /// its need's Unique −1 S 0058d0b0, both arrangements, production control's cursor −1 S 0058b9a0) inactive.
    /// </summary>
    [Fact]
    public void AiDisableResetsTheModulesAsTheOriginal()
    {
        if (!MatchKit.Available) return;
        var run = new Run(ScriptedWorld("""
            function onLogicTick(t) if t == 40 then logic.ai_disable(1) end end
            """));
        var ai = run.World.System<ComputerPlayerSystem>().AiPlayers[1];
        Assert.True(ai.Active);
        Assert.NotEmpty(ai.Military.MilitaryCreation.Ranking.Types);
        Assert.NotEqual(-1, ai.ProductionControl.Cursor);
        run.Step(41);
        Assert.False(ai.Active);
        Assert.Empty(ai.Military.MilitaryCreation.Ranking.Types);
        Assert.False(ai.Military.MilitaryCreation.Order.IsValid);
        Assert.Equal(0, ai.Military.MilitaryCreation.Target.Kind);
        Assert.False(ai.Military.MilitaryCreation.Active);
        Assert.Equal((0, 0, 0), (ai.Expansion.Current.Kind, ai.Expansion.Candidate.Kind, ai.Expansion.Source));
        Assert.False(ai.Expansion.Expedition.Active || ai.Expansion.Active);
        Assert.False(ai.Destruction.Active || ai.NeedCreation.Active || ai.LockSmith.Active);
        Assert.False(ai.LockSmith.NeedId.IsValid);
        Assert.False(ai.FoodArrangement.Active || ai.GoodsArrangement.Active || ai.ProductionControl.Active);
        Assert.Equal(-1, ai.ProductionControl.Cursor);
    }
}
