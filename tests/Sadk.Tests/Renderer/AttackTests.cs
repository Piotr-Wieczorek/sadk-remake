using System.Xml.Linq;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The attack from the menu (sadk-resurrected docs/sim/ingame-ui.md §3.6, §3.7, game-commands.md §3.4 0x2000D / 0x2000E): an enemy
/// military building selects kind 6 with the attack slider bound to it, the slider's labels count the soldiers the attack would
/// send (<c>AttackSlider::UpdateLabels</c> S 006247a0), "begin attack" is available by <c>GetAttackAvailability</c> and sends the
/// slider's fraction (at least the minimum, <c>ExecuteAttack</c> S 00624700), which starts the attack the original's dispatch
/// makes (<c>DispatchAttackers</c> S 00576320: per own territory building <c>(int)(available × fraction + 0.5)</c>); the
/// building then selects kind 7 with the fight box and "retreat". MP_2P_steinfjord: a guard house at (52, 56), the enemy castle
/// at (68, 56).
/// </summary>
public sealed class AttackTests(ITestOutputHelper output)
{
    static readonly MapPos GuardHouse = new(52, 56), EnemyCastle = new(68, 56);

    sealed class Run
    {
        public required World World { get; init; }
        public required MenuSelection Selection { get; init; }
        public List<IGameCommand> Sent { get; } = new();

        // the commands the menu sent run in the next tick, as the lockstep queue runs them
        public void Tick(int n)
        {
            for (int i = 0; i < n; i++)
            {
                foreach (var c in Sent) Assert.True(World.Execute(c, 0).Accepted, $"{c} refused");
                Sent.Clear();
                World.BeginTick();
                World.UpdateSystems();
                World.TakeEvents();
            }
        }
    }

    // a garrisoned guard house of player 0 in reach of the enemy castle
    static Run? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        Run? run = null;
        var selection = BaseSelection.Selection(() => world, 0, c => world.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, 0) : 0,
            c =>
            {
                run!.Sent.Add(c);
                return true;
            });
        run = new Run { World = world, Selection = selection };
        var guardHouse = world.Registry!.Get(Sadk.Engine.Content.BaseKinds.Building, "guardHouse");
        Assert.True(world.Execute(new PlaceBuilding(guardHouse.OriginalId!.Value, GuardHouse.X, GuardHouse.Y), 0).Accepted);
        Assert.True(world.Execute(new StartStreet(52, 55, false), 0).Accepted);
        Assert.True(world.Execute(new ExtendStreet(46, 55), 0).Accepted);
        run.Tick(1500);
        Assert.Equal(2, world.System<VillageSystem>().BuildingAt(GuardHouse)!.Military.Garrison.Count);
        return run;
    }

    // DispatchAttackers S 00576320 as the original counts it: per territory building of the player in list order,
    // (int)(GetAvailableAttackers × fraction + 0.5)
    static List<(Building Building, int Count)> Dispatch(World w, int player, Building target, float fraction)
    {
        var attack = w.View<IAttackQueries>()!;
        return w.System<VillageSystem>().TerritoryBuildings.Where(b => b.Owner == player)
            .Select(b => (b, (int)(attack.AvailableAttackers(target.Id, b.Id) * (double)fraction + 0.5))).ToList();
    }

    [Fact]
    public void TheSliderCountsTheSoldiersAndBeginAttackStartsThatAttack()
    {
        if (Open() is not { } r) return;
        var w = r.World;
        var castle = w.System<VillageSystem>().BuildingAt(EnemyCastle)!;
        var s = r.Selection;
        Assert.True(s.SelectAt(EnemyCastle));
        Assert.Equal(SelectionKind.Attack, s.Kind);
        Assert.Equal(new string?[] { GameActions.AttackBegin, null, null, null }, s.Actions);
        // SetSelectionKind kind 6: bound and shown; without a slider (LoadFromXml not run) the labels stay
        Assert.True(s.AttackSlider.Visible);
        Assert.Equal(castle.Id, s.AttackSlider.Target);
        Assert.Null(s.AttackSlider.Labels);
        // the layout's value="0.5"
        s.AttackSlider.Load(0.5f);
        var attack = w.View<IAttackQueries>()!;
        float min = attack.MinAttackerFraction(0, castle.Id);
        var expected = Dispatch(w, 0, castle, Math.Max(min, 0.5f));
        output.WriteLine($"min fraction {min}; dispatch at {Math.Max(min, 0.5f)}: " +
                         string.Join(", ", expected.Select(e => $"{e.Building.Definition.Name} ({e.Building.Cell}, kind {e.Building.SoldierKind}): {e.Count}")));
        int sword = expected.Where(e => e.Building.SoldierKind == 0).Sum(e => e.Count), bow = expected.Where(e => e.Building.SoldierKind == 1).Sum(e => e.Count);
        Assert.Equal((sword, bow), s.AttackSlider.Labels);
        Assert.True(sword + bow > 0);
        // the guard house alone gives soldiers: 2 present, trunc(2 × falloff) of them in reach; the castle is a store
        Assert.All(expected.Where(e => e.Count > 0), e => Assert.Equal(GuardHouse, e.Building.Cell));
        // the slider at 0: the minimum fraction 1 / (2 × the best building's count) still sends
        s.AttackSlider.SetValue(0f);
        Assert.Equal((sword > 0 ? Dispatch(w, 0, castle, min).Sum(e => e.Count) : 0, 0), s.AttackSlider.Labels);
        s.AttackSlider.SetValue(0.5f);

        // begin attack: available (code 0), it sends 0x2000D with max(min, value) and the selection is refreshed
        Assert.Equal((true, 0), s.Availability(GameActions.AttackBegin));
        Assert.Equal(GameActions.AttackBegin, s.Press(0));
        var sent = Assert.IsType<StartAttack>(Assert.Single(r.Sent));
        Assert.Equal(castle.Id.Value, sent.Building);
        Assert.Equal(Math.Max(min, 0.5f), sent.Fraction);
        Assert.Equal(SelectionKind.Attack, s.Kind);
        r.Tick(1);
        var fight = Assert.Single(w.System<MilitarySystem>().Fights);
        Assert.Equal(expected.Sum(e => e.Count), fight.Sides[0].Soldiers.Count);
        var guard = w.System<VillageSystem>().BuildingAt(GuardHouse)!;
        Assert.All(fight.Sides[0].Soldiers, id => Assert.Equal(guard.Id, w.System<MilitarySystem>().SoldierById(id)!.Building));

        // the same attack again: the target is already under attack (code 3, "!AttackFailure_UnderAttack")
        Assert.Equal((false, 3), s.Availability(GameActions.AttackBegin));

        // the building now selects kind 7: the fight box and retreat, unavailable while gathering (phase 1)
        s.Reset();
        Assert.True(s.SelectAt(EnemyCastle));
        Assert.Equal(SelectionKind.Fight, s.Kind);
        Assert.Equal(new string?[] { GameActions.FightRetreat, null, null, null }, s.Actions);
        Assert.False(s.AttackSlider.Visible);
        Assert.Equal((false, (int)FightPhase.Gathering), s.Availability(GameActions.FightRetreat));
        var box = BaseSelection.Read<FightBoxPart>(w, s.Kind, s.Target, "", 0).Content!;
        Assert.Equal((fight.Sides[0].CountByKind[0], fight.Sides[0].CountByKind[1]), box.Attackers);
        Assert.Null(box.Defenders);
        Assert.Equal("infoboxFight", InfoBoxes.ElementOf(s.Kind));
        r.Tick(fight.StartCountdown + 1);
        s.Update();
        Assert.Equal(SelectionKind.Fight, s.Kind);
        box = BaseSelection.Read<FightBoxPart>(w, s.Kind, s.Target, "", 0).Content!;
        Assert.Equal((fight.Sides[1].CountByKind[0], fight.Sides[1].CountByKind[1]), box.Defenders);
        Assert.Equal((true, 0), s.Availability(GameActions.FightRetreat));
        // retreat asks first, then sends 0x2000E
        Assert.Equal(GameActions.FightRetreat, s.Press(0));
        Assert.Empty(r.Sent);
        s.Confirm(true);
        Assert.Equal(castle.Id.Value, Assert.IsType<Retreat>(Assert.Single(r.Sent)).Building);
        r.Tick(1);
        Assert.Equal(FightPhase.Ending, fight.Phase);
        Assert.Equal((false, (int)FightPhase.Ending), s.Availability(GameActions.FightRetreat));
        // the fight box closes once the fight is over (InfoBoxFight::Update: ResetAndRefresh), the castle selects kind 6 again
        for (int i = 0; i < 3000 && w.System<MilitarySystem>().Fights.Count > 0; i += 50) r.Tick(50);
        Assert.Empty(w.System<MilitarySystem>().Fights);
        s.Update();
        Assert.Equal(SelectionKind.Attack, s.Kind);
    }

    [Fact]
    public void AnOwnMilitaryBuildingIsNoTargetAndTheLayoutsGiveTheSliderAndTheFightBox()
    {
        if (Open() is not { } r) return;
        var s = r.Selection;
        Assert.True(s.SelectAt(GuardHouse));
        Assert.Equal(SelectionKind.TerritoryBuilding, s.Kind);
        Assert.False(s.AttackSlider.Visible);

        var doc = Converted(UiLayout.IngameFile);
        if (doc is null) return;
        var l = SelectionLayout.Read(doc, Converted(UiLayout.TemplatesFile));
        var slider = l.Panel!.AttackSlider!;
        Assert.Equal("slider2", (string?)slider.Element("container")!.Element("slider")!.Attribute("controltype"));
        Assert.Equal("0.5", (string?)slider.Element("container")!.Element("slider")!.Attribute("value"));
        var box = l.Box("infoboxFight")!;
        Assert.Equal(new Godot.Vector2(250, 204), box.Size);
        Assert.Equal("!FIGHT OVERVIEW", box.Headline);
    }

    [Fact]
    public void ThePulseEasesFromOnePointFourToOne()
    {
        Assert.Equal(0f, InfoBoxFight.Smoother(0f));
        Assert.Equal(1f, InfoBoxFight.Smoother(1f));
        Assert.Equal(0.5f, InfoBoxFight.Smoother(0.5f), 5);
        Assert.Equal(1.4f, InfoBoxFight.PulseFrom);
        Assert.Equal(0.5f, InfoBoxFight.PulseSeconds);
    }

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;
}
