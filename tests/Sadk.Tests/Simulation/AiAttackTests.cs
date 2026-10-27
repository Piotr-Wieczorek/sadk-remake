using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Military;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer player's attacks and its reaction to fights (ai-player.md §3.12, §3.13; AI/Military/AiPlayer.Military.cs):
/// the float rules of the strength estimate, a computer player attacking on MP_2P_steinfjord, the defending computer player's
/// draws and its self-destruction roll, and the attack state through a save.
/// </summary>
public sealed class AiAttackTests(ITestOutputHelper output)
{
    static MatchSetup TwoComputers(LoadedMap map, int level) =>
        MatchKit.Setup(map, (i, s) => i < 2 ? s with { Kind = SlotKind.Computer, AiLevel = level } : s);

    /// <summary>
    /// <c>LogicRandom_Next</c> S 005389b0 on a state: the value the next draw returns (the generator's own step, for predicting a
    /// roll).
    /// </summary>
    static uint NextOf(uint st)
    {
        uint hi = (st >> 16) * 16807;
        uint lo = (st & 0xFFFF) * 16807 + ((hi & 0x7FFF) << 16);
        if (lo > 0x7FFFFFFF) lo = (lo & 0x7FFFFFFF) + 1;
        lo += hi >> 15;
        if (lo > 0x7FFFFFFF) lo = (lo & 0x7FFFFFFF) + 1;
        return lo;
    }

    /// <summary>
    /// <c>Military_GetNumericSuperiorityFactor</c> S 0052de30: <c>(max((r − 1) · 0.2, 0) + 1) / r</c> with <c>r = max(x, 1)</c>.
    /// </summary>
    [Fact]
    public void TheSuperiorityFactorFollowsTheOriginalsCurve()
    {
        Assert.Equal(1f, StrengthTally.SuperiorityFactor(0.5f));
        Assert.Equal(1f, StrengthTally.SuperiorityFactor(1f));
        Assert.Equal(1.2f / 2f, StrengthTally.SuperiorityFactor(2f));
        Assert.Equal((2f * 0.2f + 1f) / 3f, StrengthTally.SuperiorityFactor(3f));
    }

    /// <summary>
    /// <c>AiStrengthTally_ComputeRatioSquared</c> S 0059f0b0: 1000 while the opponent's effective strength is at most 0.5; else the
    /// squared quotient; the sword strength scaled by the superiority of the sword count over the opponent's (its swords, else
    /// its bows, else 0.1).
    /// </summary>
    [Fact]
    public void TheStrengthRatioIsSquaredAndScalesSwordsBySuperiority()
    {
        var ours = new StrengthTally();
        var theirs = new StrengthTally();
        ours.Strength[0] = 100f;
        ours.Count[0] = 2;
        Assert.Equal(1000f, StrengthTally.RatioSquared(ours, theirs));
        theirs.Strength[1] = 50f;
        theirs.Count[1] = 1;
        // ours: 2 swords against 1 bow: 100 · (0.2 + 1) / 2 (≈ 60); theirs: the bows count fully: 50
        float effective = 100f * StrengthTally.SuperiorityFactor(2f);
        Assert.Equal(effective, ours.EffectiveTotal(theirs));
        Assert.Equal(50f, theirs.EffectiveTotal(ours));
        float q = effective / 50f;
        Assert.Equal(q * q, StrengthTally.RatioSquared(ours, theirs));
    }

    /// <summary>
    /// <c>AiMilitary_ComputeSoldierStrength</c> S 0059e6c0: <c>(health / max · 0.8 + 0.2) · (blocking · C + (max · C / wait + (max +
    /// B)))</c>; a soldier at full health weighs the whole bracket.
    /// </summary>
    [Fact]
    public void TheSoldierStrengthWeighsHealthArmourAndDamage()
    {
        // max 100, B 10, C 4, wait 20, blocking 30: 30 · 4 + (100 · 4 / 20 + 110) = 120 + 130 = 250
        Assert.Equal(250f, AiMilitarySystem.SoldierStrength(100, 10, 4, 20, 30, 100));
        // half health: 0.5 · 0.8 + 0.2 = 0.6
        Assert.Equal(250f * (0.5f * 0.8f + 0.2f), AiMilitarySystem.SoldierStrength(100, 10, 4, 20, 30, 50));
    }

    /// <summary>
    /// Two strong computer players on MP_2P_steinfjord at the game's tick interval: a computer player chooses a target area, starts
    /// an attack on an enemy building (its primary target, the fight's attacker), both parties watch the fight, and its start is
    /// recorded in both histories.
    /// </summary>
    [Heavy]
    [Fact]
    public void AComputerPlayerAttacksOnSteinfjord()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, TwoComputers(map, 2));
        var host = MatchKit.GameSpeedHost(world);
        var ai = world.System<ComputerPlayerSystem>();
        var military = world.System<MilitarySystem>();
        Fight? fight = null;
        int attacked = -1;
        for (int t = 0; t < 15000 && fight is null; t++)
        {
            var step = host.Step(1);
            if (step.Records.SelectMany(r => r.Events.ToArray()).OfType<MessagePosted>().Any(m => m.MessageKey == "!You are under attack!"))
            {
                fight = military.Fights.Last();
                attacked = world.Tick;
            }
        }
        Assert.NotNull(fight);
        output.WriteLine($"tick {attacked}: player {fight!.AttackerPlayer} attacks player {fight.DefenderPlayer} at {fight.TargetCell}, "
            + $"{fight.Sides[0].Soldiers.Count} soldiers");
        var attacker = ai.AiPlayers[fight.AttackerPlayer];
        var defender = ai.AiPlayers[fight.DefenderPlayer];
        Assert.Contains(fight.TargetCell, attacker.Military.Attack.Execution.Primary.Concat(attacker.Military.Attack.Execution.Secondary));
        Assert.Contains(attacker.Military.Attack.Selection.Targets, t => t.IsSet && t.Player == fight.DefenderPlayer);
        Assert.True(attacker.Military.AttackWatches[fight.Id] is { Initialized: true, Handled: false });
        Assert.True(defender.Military.AttackWatches.ContainsKey(fight.Id));
        Assert.NotEmpty(fight.Sides[0].Soldiers);
        host.Step(fight.StartCountdown + 1);
        Assert.Contains(attacker.Military.FightHistory, r => r is { WeDefend: 0 } && r.Opponent == fight.DefenderPlayer && r.Pos == fight.TargetCell);
        Assert.Contains(defender.Military.FightHistory, r => r is { WeDefend: 1 } && r.Opponent == fight.AttackerPlayer && r.Pos == fight.TargetCell);
    }

    /// <summary>
    /// A human god attacks a computer player's guard house with far more soldiers: creating the fight costs the defending computer
    /// player exactly its two draws (the defence score and the ignore roll), and <c>StartAttack</c> overwrites the defence fraction it
    /// wrote with the owner's setting. Once the fight runs and the computer player's side is below half the strength, its watch
    /// draws once: below <c>destroyLostBuildingChance</c> the building's destroy countdown starts and the building burns when it
    /// runs out (the building removed), else nothing; either way the watch is handled. With <paramref name="burnIt"/> the test draws the generator on until
    /// the next value burns (a test device: it changes the world's random sequence), so the countdown and the destruction are
    /// covered whatever the session's own roll is.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOutnumberedComputerPlayerRollsToBurnItsBuilding(bool burnIt)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var setup = MatchKit.Setup(map, (i, s) => i == 1 ? s with { Kind = SlotKind.Computer, AiLevel = 2 } : s) with { GodPlayers = new[] { 0 } };
        var world = MatchKit.Build(map, setup);
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var military = world.System<MilitarySystem>();
        var mapSys = world.System<MapSystem>();
        var ai = world.System<ComputerPlayerSystem>().AiPlayers[1];
        var events = new List<SimEvent>();
        void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                events.AddRange(world.TakeEvents());
            }
        }
        // the computer player's first garrisoned building that is no headquarters
        Building? target = null;
        for (int t = 0; t < 6000 && target is null; t += 100)
        {
            Run(100);
            target = village.TerritoryBuildings.FirstOrDefault(b => b.Owner == 1 && b.Finished && !VillageSystem.IsHeadquartersType(b.Definition)
                && b.Military.Garrison.Count > 0);
        }
        Assert.NotNull(target);
        // swordsmen into the god's castle (as vi_addGoodsToDepot fills a depot), then towers and guard houses of the god on its
        // own ground nearest to the target
        var castle = village.Buildings.First(b => b.Owner == 0 && b.Definition.Depot);
        var tribe = world.System<PlayerTable>()[0].Tribe!;
        castle.OutputStock.AddEntry(SoldierTable.GetSoldier(military.Config, tribe, 0, 0)!.Entry!, 30);
        var placed = new List<Building>();
        foreach (var key in new[] { "tower", "guardHouse" })
        {
            var type = world.Registry!.Get(BaseKinds.Building, key);
            var def = (BuildingDef)type.Definition;
            foreach (var c in HexGrid.Spiral(target!.Cell, 20).Where(c => mapSys.InMap(c)).OrderBy(c => HexGrid.Distance(c, target.Cell)))
            {
                if (placed.Count == 4) break;
                if (!mapSys.Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
                if (!world.Execute(new PlaceBuilding(type.OriginalId!.Value, c.X, c.Y), 0).Accepted) continue;
                placed.Add(village.BuildingAt(c)!);
            }
        }
        output.WriteLine($"target {target.Definition} of player 1 at {target.Cell}; god buildings at {string.Join(" ", placed.Select(b => b.Cell))}");
        Assert.NotEmpty(placed);
        for (int t = 0; t < 4000 && (military.Availability(0, target.Id) != 0 || placed.Sum(b => b.Military.Garrison.Count) < 3 * placed.Count); t += 100)
            Run(100);
        output.WriteLine($"garrisons {string.Join(" ", placed.Select(b => b.Military.Garrison.Count))}, target state {military.AttackDispatch.AttackTargetState(target)}, "
            + $"availability {military.Availability(0, target.Id)}");
        Assert.Equal(0, military.Availability(0, target.Id));

        long draws = world.Random.Draws;
        Assert.True(world.Execute(new StartAttack(target.Id.Value, 1f), 0).Accepted);
        Assert.Equal(2, world.Random.Draws - draws);
        var fight = Assert.Single(military.Fights);
        var watch = ai.Military.AttackWatches[fight.Id];
        Assert.True(watch is { Initialized: true, Handled: false });
        Assert.Equal(world.System<PlayerTable>()[1].Military.DefenseFactor, target.Military.DefenceFraction);

        bool rolled = false;
        for (int t = 0; t < 2000 && !rolled; t++)
        {
            Run(1);
            if (watch.Handled || !military.Fights.Contains(fight)) break;
            if (fight.StartCountdown != 0 || village.ById(fight.Target)?.Owner != 1) continue;
            float ratio = ai.Military.LiveStrengthRatio(military, fight, 1);
            if (!(ratio < 0.5f)) continue;
            int chance = ai.Profile!.Battle.DestroyLostBuildingChance;
            if (burnIt)
                while (!((int)(NextOf(world.Random.State) % 100) < chance)) world.Random.Next();
            uint state = world.Random.State;
            draws = world.Random.Draws;
            ai.Military.EvaluateAttackWatch(watch);
            Assert.Equal(1, world.Random.Draws - draws);
            Assert.True(watch.Handled);
            bool burn = (int)(NextOf(state) % 100) < chance;
            output.WriteLine($"tick {world.Tick}: ratio {ratio}, roll {NextOf(state) % 100} against {chance}: burn {burn}");
            if (burnIt) Assert.True(burn);
            Assert.Equal(burn ? village.MilitaryConfig.ActionsInFightDelayTime : -1, target.DestroyCountdown);
            rolled = true;
            if (burn)
            {
                Run(village.MilitaryConfig.ActionsInFightDelayTime + 5);
                Assert.Null(village.ById(target.Id));
                Assert.Contains(events, e => e is BuildingRemoved r && r.Id == target.Id);
            }
        }
        Assert.True(rolled, "the computer player's side never fell below half the strength while its watch was open");
    }

    /// <summary>
    /// The attack state (targets, primary targets, budget, watches, history, limiter) survives a save: saved after the first attack
    /// of a computer player, loaded and saved again, the bytes are equal and the computer players' state hash stays equal with the
    /// uninterrupted world for 300 ticks.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheAttackStateRoundTripsThroughASave()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var catalog = MatchKit.Catalog();
        var world = MatchKit.Build(map, TwoComputers(map, 2), catalog);
        var host = MatchKit.GameSpeedHost(world);
        var ai = world.System<ComputerPlayerSystem>();
        for (int t = 0; t < 15000 && !ai.AiPlayers.Any(p => p.Military.AttackWatches.Count > 0); t += 50) host.Step(50);
        Assert.Contains(ai.AiPlayers, p => p.Military.AttackWatches.Count > 0);
        var bytes = host.Save();
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        var loadedHost = MatchKit.GameSpeedHost(loaded);
        loadedHost.Flush();
        Assert.True(loadedHost.Save().AsSpan().SequenceEqual(bytes), "saved again, the bytes differ");
        var la = loaded.System<ComputerPlayerSystem>();
        for (int p = 0; p < 2; p++)
        {
            Assert.Equal(ai.AiPlayers[p].Military.AttackWatches.Keys, la.AiPlayers[p].Military.AttackWatches.Keys);
            Assert.Equal(ai.AiPlayers[p].Military.FightHistory.Count, la.AiPlayers[p].Military.FightHistory.Count);
            Assert.Equal(ai.AiPlayers[p].Military.Attack.Budget, la.AiPlayers[p].Military.Attack.Budget);
            Assert.Equal(ai.AiPlayers[p].Military.Limiter.NextTick, la.AiPlayers[p].Military.Limiter.NextTick);
        }
        for (int t = 0; t < 300; t++)
        {
            host.Step(1);
            loadedHost.Step(1);
            var a = world.ComputeStateHashes().First(h => h.Id == "core.game.ai").Hash;
            var b = loaded.ComputeStateHashes().First(h => h.Id == "core.game.ai").Hash;
            Assert.True(a == b, $"tick {world.Tick}: the computer players differ");
        }
    }
}
