using Core.Game.Rendering.Particles;
using Core.Game.Sacrifices;
using Core.Game.Village.Kernels;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation.Kernels;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The building buffs as a kind (<see cref="IBuildingBuff"/>, docs/remake/mods.md §14.6): the base game's six test as the
/// fixed switch of <c>Building::Update</c> S 006abcf0 did, and a mod's buff joins the tests and the presentation's effects.
/// </summary>
public sealed class BuildingBuffKindTests
{
    // the six tests as BuildingBuffRules.Runs held them before the buffs were a kind (the modifier types as literals)
    static bool? OldRuns(int buff, BuildingDef def, IWorkBehaviour work, float[] e, int[] f, bool military, int owner, IProductAmountRule rule)
    {
        var p = def.Production;
        bool hasProduct = p.Product.Good is { IsResolved: true };
        switch (buff)
        {
            case 0:
                if (!work.IsMine(def)) return null;
                return f[7] == 1;
            case 1:
                if (!military) return null;
                return e[11] is var armor && armor > 0f && (int)(100f / armor) < 100;
            case 2:
                if (!def.Military.TerritoryBuilding) return null;
                int range = def.Military.TerritoryRange;
                return (range > 0 ? range + f[14] : range) != range;
            case 3:
                if (p.WorkingMode != BuildingWorkingMode.Farming) return null;
                return ProductionRules.ProductOutput(def, 0, owner, f[12], rule) is { } o && o.Amount != p.Product.Amount;
            case 4:
                if (!hasProduct) return null;
                return ProductionRules.Duration(def, work, e[4]) != p.ProductionTime;
            case 5:
                if (!hasProduct) return null;
                return p.RestTime < (int)(p.RestTime * e[13]);
            default:
                return null;
        }
    }

    /// <summary>
    /// Every building type of the converted installation (the kernels' fixture without it), 40 random modifier tables each
    /// (factors and flags around the values the original's sacrifices give, 0, negative and NaN among them), active military or
    /// not: each base buff's answer and the set's bits equal the old switch's; the set's test of a building allocates nothing.
    /// </summary>
    [Fact]
    public void TheBaseBuffsTestAsTheOriginalsSwitch()
    {
        var named = SimKit.Catalog(SimKit.CoreGame).Named;
        var buffs = BuildingBuffSet.Resolve(named);
        var modifiers = SacrificeModifierSet.Resolve(named);
        Assert.Equal(6, buffs.Count);
        var types = MatchKit.Available
            ? MatchKit.Registry.Entries(BaseKinds.Building).Select(e => (BuildingDef)e.Definition!).ToList()
            : new KernelContent() is var c ? new List<BuildingDef> { c.CoalMine, c.Bakery, c.Farm, c.Tower, c.SheepBreeding } : null!;
        float[] factors = { 1f, 0.75f, 0.5f, 3f, 4f, 1.005f, 1.4f, 0f, -1f, float.NaN, 1f / 3f };
        int[] flagValues = { 0, 1, 2, 5, -3 };
        var rng = new Random(3);
        var rule = Core.Game.Rules.CoreGameProductAmount.Instance;
        int applied = 0;
        foreach (var def in types)
        {
            var work = SimKit.WorkOf(def);
            for (int run = 0; run < 40; run++)
            {
                var e = Enumerable.Range(0, 15).Select(_ => factors[rng.Next(factors.Length)]).ToArray();
                var f = Enumerable.Range(0, 15).Select(_ => flagValues[rng.Next(flagValues.Length)]).ToArray();
                bool military = rng.Next(2) == 0;
                int owner = rng.Next(8);
                var at = new BuffInputs(modifiers, t => e[t], t => f[t], military, owner, rule);
                var state = buffs.All(def, work, at);
                for (int i = 0; i < 6; i++)
                {
                    var old = OldRuns(i, def, work, e, f, military, owner, rule);
                    Assert.Equal(old, buffs[i].Runs(def, work, at));
                    Assert.Equal(old, state[i]);
                    if (old is not null) applied++;
                }
            }
        }
        Assert.True(applied > 0);
        Assert.Equal(new[] { "ShipSpeedUp", "BuildingArmor", "ShipSpeedUp", "ShipSpeedUp", "ShipSpeedUp", "WorkerPause" }, BuildingBuffs.EffectsOf(buffs));

        var fixedTable = new BuffInputs(modifiers, _ => 1f, _ => 0, true);
        var first = types[0];
        var firstWork = SimKit.WorkOf(first);
        long before = GC.GetAllocatedBytesForCurrentThread();
        uint sum = 0;
        for (int i = 0; i < 10_000; i++) sum += buffs.All(first, firstWork, fixedTable).Applies;
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(10_000u * buffs.All(first, firstWork, fixedTable).Applies, sum);
    }

    /// <summary>
    /// A mod's buff (<see cref="SimTestTypes.PeacefulStoreBuff"/>, id 6) is the seventh, tested for a store and not for others,
    /// its effect the presentation's at its place; a mod's buff under a base number is refused.
    /// </summary>
    [Fact]
    public void AModsBuffJoinsTheTestsAndTheEffects()
    {
        var named = SimKit.Catalog(SimKit.CoreGame, SimulationSource.Of("test", typeof(SimTestTypes.PeacefulStoreBuff))).Named;
        var buffs = BuildingBuffSet.Resolve(named);
        Assert.Equal((7, 6), (buffs.Count, buffs.IndexOf(SimTestTypes.PeacefulStoreBuff.Name)));
        Assert.Equal("test.calm", BuildingBuffs.EffectsOf(buffs)[6]);
        var modifiers = SacrificeModifierSet.Resolve(named);
        var c = new KernelContent();
        var store = new BuildingDef { Depot = true };
        var flags = new int[15];
        var at = new BuffInputs(modifiers, _ => 1f, t => flags[t], false);
        Assert.Equal(false, buffs.All(store, SimKit.WorkOf(store), at)[6]);
        flags[10] = 1;                                              // peace time
        Assert.Equal(true, buffs.All(store, SimKit.WorkOf(store), at)[6]);
        Assert.Null(buffs.All(c.Bakery, SimKit.WorkOf(c.Bakery), at)[6]);
    }
}
