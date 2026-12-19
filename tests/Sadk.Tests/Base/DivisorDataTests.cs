using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using static Sadk.Tests.Base.PropertiesHarness;

namespace Sadk.Tests.Base;

/// <summary>
/// The data a rule divides by, checked when the data loads (<see cref="Def.Validate"/> at the registry's freeze, the step
/// <c>validate-mods</c> runs too): a value with no sensible meaning is refused with an error that names the mod, the entry and
/// the field; a zero with a meaning is accepted, and the rule gives it that meaning (<c>DivisorRuleTests</c>). The shipped data
/// passes these checks (<c>ShippedPropertyScriptsTests</c> freezes it).
/// </summary>
public sealed class DivisorDataTests
{
    static string RefusedAtTheFreeze(PropertiesHarness h) =>
        Assert.Throws<RegistryException>(() => h.Registry.Freeze()).Errors.Single().ToString();

    [Fact]
    public void AnAnimalThatNeverMovesIsRefusedWithItsModAndField()
    {
        var h = new PropertiesHarness();
        h.Db.Owner = "slowsheep";
        h.Create("sheep", "an_create", "00000001");
        h.Call("an_setMovementSpeed", G("sheep"), 0.0);
        string error = RefusedAtTheFreeze(h);
        Assert.Contains("slowsheep", error);
        Assert.Contains("'sheep'", error);
        Assert.Contains("MovementSpeed (an_setMovementSpeed) is 0: it must be above 0", error);
    }

    [Fact]
    public void AnAnimalsNegativeMoveDistanceOrIdleFactorIsRefused()
    {
        var h = new PropertiesHarness();
        h.Create("sheep", "an_create", "00000001");
        h.Call("an_setMoveDistance", G("sheep"), -1);
        Assert.Contains("MoveDistance (an_setMoveDistance) is -1", RefusedAtTheFreeze(h));

        // the binding raises the idle factor to 2 at least; a definition written by other means (XML, C#) is checked too
        var x = new PropertiesHarness();
        x.Create("sheep", "an_create", "00000001");
        ((AnimalDef)x.Registry.Get(BaseKinds.Animal, "sheep").Definition).IdleTimeFactor = -1f;
        Assert.Contains("IdleTimeFactor (an_setIdleTimeFactor) is -1", RefusedAtTheFreeze(x));
    }

    [Fact]
    public void ASoldiersNegativeHitDamageIsRefused()
    {
        var h = new PropertiesHarness();
        h.Create("sword", "gp_create", "00000001");
        h.Call("gp_setHitDamage", G("sword"), -5);
        Assert.Contains("Soldier.HitDamage (gp_setHitDamage) is -5: it must be 0 or more", RefusedAtTheFreeze(h));
    }

    [Fact]
    public void ABuildingsNegativeSoldierLimitIsRefused()
    {
        var h = new PropertiesHarness();
        h.Create("tower", "bp_create", "00000001");
        h.Call("bp_setSoldierLimit", G("tower"), -1);
        Assert.Contains("Military.SoldierLimit (bp_setSoldierLimit) is -1: it must be 0 or more", RefusedAtTheFreeze(h));
    }

    [Theory]
    [InlineData(SacrificeEffectType.ProductionSpeed)]
    [InlineData(SacrificeEffectType.ArcherAttackSpeed)]
    [InlineData(SacrificeEffectType.WorkerPause)]
    public void ASpeedOrPauseEffectOfZeroIsRefused(SacrificeEffectType type)
    {
        var h = new PropertiesHarness();
        h.Create("s", "sf_create", "00000001");
        h.Call("sf_addEffect", G("s"), (int)type, 0, 0, 1);
        Assert.Contains($"the {type} effect's value (sf_addEffect's third argument) is 0: it must be above 0", RefusedAtTheFreeze(h));
    }

    [Theory]
    [InlineData("cfg_setConstructTime")]
    [InlineData("sh_setConstructTime")]
    public void ANegativeConstructionTimeIsRefused(string setter)
    {
        var h = new PropertiesHarness();
        h.Call(setter, -1.0);
        Assert.Contains($"ConstructTime ({setter}) is -1: it must be 0 or more", RefusedAtTheFreeze(h));
    }

    [Fact]
    public void TheZerosWithAMeaningAreAccepted()
    {
        var h = new PropertiesHarness();
        h.Create("sheep", "an_create", "00000001");
        h.Call("an_setMoveDistance", G("sheep"), 0);              // an animal that stays on its cell
        h.Create("worker", "gp_create", "00000002");
        h.Call("gp_setHitDamage", G("worker"), 0);                // a soldier that deals no damage
        h.Create("castle", "bp_create", "00000003");
        h.Call("bp_setSoldierLimit", G("castle"), 0);             // a building without places
        h.Call("cfg_setConstructTime", 0.0);                     // a list built in one stroke
        h.Call("sh_setConstructTime", 0.0);
        h.Create("s", "sf_create", "00000004");
        h.Call("sf_addEffect", G("s"), (int)SacrificeEffectType.CarrierSpeed, 0, 0, 1);   // raises nothing: max(1, 0)
        h.Registry.Freeze();
        Assert.Empty(h.Registry.Warnings);
    }
}
