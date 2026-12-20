using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The piece <c>military.attack</c> (<see cref="IAttackPolicy"/>, docs/remake/mod-api.md api-30): core.game's is the original's
/// attack and records nothing; a mod's layer over it decides the target state (S 0055fd90) that the base availability
/// (S 005759f0) reads from the top, whether a building provides attackers (S 0055fc60), and which soldier goes (S 005751e0).
/// </summary>
public sealed class MilitaryAttackPolicyTests(ITestOutputHelper output)
{
    [Fact]
    public void CoreGameRegistersTheAttackAndRecordsNothing()
    {
        var c = SimKit.Catalog(SimKit.CoreGame);
        var (only, implementation) = Assert.Single(c.Named.Registry(MilitaryNames.AttackRegistry)!.Entries);
        Assert.Equal(MilitaryNames.Attack, only);
        Assert.Equal("core.game", implementation.Owner);
        Assert.Equal(typeof(AttackPolicy), implementation.Type);
        Assert.Null(c.Named.Record);
        var military = new World(c, new MatchSetup { Players = new[] { 0, 1 } }).System<MilitarySystem>();
        Assert.IsType<AttackPolicy>(military.Attack);
    }

    [Fact]
    public void AModsAttackStacksOverTheBaseAndTheMatchRecordsIt()
    {
        var c = SimKit.Catalog(SimKit.CoreGame, MilitaryFightTacticsTests.Mod(typeof(ProbeAttackPolicy), typeof(AttackPolicyProbe)));
        Assert.Empty(c.Diagnostics.Errors);
        var military = new World(c, new MatchSetup { Players = new[] { 0, 1 } }).System<MilitarySystem>();
        Assert.IsType<ProbeAttackPolicy>(military.Attack);
        Assert.Contains(c.Named.Record!, r => r.Name == $"{MilitaryNames.AttackRegistry}:{MilitaryNames.Attack}"
            && r.Implementation.Contains(typeof(ProbeAttackPolicy).FullName!) && r.Implementation.Contains(typeof(AttackPolicy).FullName!));
    }

    [Heavy]
    [Fact]
    public void AModsAttackDecidesTheAvailabilityAndWhoGoes()
    {
        if (MilitaryFightTacticsTests.Garrisoned(typeof(ProbeAttackPolicy), typeof(AttackPolicyProbe)) is not { } scene) return;
        var (world, target, own) = scene;
        var military = world.System<MilitarySystem>();
        var dispatch = military.AttackDispatch;
        var probe = world.System<AttackPolicyProbe>();
        Span<int> counts = stackalloc int[military.KindCount];

        // the original's: attackable, every garrisoned soldier of both guard houses counts
        Assert.Equal(AttackDispatch.AttackTargetStates.Attackable, dispatch.AttackTargetState(target));
        Assert.Equal(0, dispatch.Availability(0, target, true));
        int all = dispatch.CountAttackersByKind(0, target, 1f, true, true, counts);
        Assert.True(all > 0);
        Assert.True(probe.Asked.GetValueOrDefault(nameof(IAttackPolicy.ProvidesAttackers)) >= own.Count);

        // the mod's target state is what the base availability reads (from the top of the stack)
        probe.Answers[nameof(IAttackPolicy.TargetState)] = AttackDispatch.AttackTargetStates.AlreadyTarget;
        Assert.Equal(3, dispatch.Availability(0, target, true));
        Assert.Equal(0, dispatch.CountAttackersByKind(0, target, 1f, true, true, counts));
        probe.Answers.Remove(nameof(IAttackPolicy.TargetState));

        // no building provides: nothing counts, the availability is 8 (no soldier in reach)
        probe.Answers[nameof(IAttackPolicy.ProvidesAttackers)] = false;
        Assert.Equal(0, dispatch.CountAttackersByKind(0, target, 1f, false, true, counts));
        Assert.Equal(8, dispatch.Availability(0, target, true));
        probe.Answers.Remove(nameof(IAttackPolicy.ProvidesAttackers));

        // nobody is picked: the attack starts with no attacker; then the original's picks send them all
        probe.Answers[nameof(IAttackPolicy.PickAttacker)] = null;
        var empty = military.AttackDispatch.StartAttack(0, target, 1f);
        Assert.Empty(empty.Sides[0].Soldiers);
        Assert.True(probe.Asked[nameof(IAttackPolicy.PickAttacker)] > 0);
        output.WriteLine($"asked: {string.Join(", ", probe.Asked.Select(kv => $"{kv.Key} {kv.Value}"))}; the original's count {all}");
    }

    [Heavy]
    [Fact]
    public void TheOriginalsPicksSendTheCountedSoldiers()
    {
        if (MilitaryFightTacticsTests.Garrisoned(typeof(ProbeAttackPolicy), typeof(AttackPolicyProbe)) is not { } scene) return;
        var (world, target, _) = scene;
        var military = world.System<MilitarySystem>();
        Span<int> counts = stackalloc int[military.KindCount];
        int all = military.AttackDispatch.CountAttackersByKind(0, target, 1f, true, true, counts);
        Assert.True(world.Execute(new StartAttack(target.Id.Value, 1f), 0).Accepted);
        var fight = Assert.Single(military.Fights);
        Assert.Equal(all, fight.Sides[0].Soldiers.Count);
    }
}
