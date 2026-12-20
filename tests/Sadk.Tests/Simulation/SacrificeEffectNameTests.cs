using Core.Game.Navy;
using Core.Game.Sacrifices;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The sacrifice effects by name (mods.md §14.4): every effect type of the original's table has a name, and core.game
/// registers each under it with the code of its type (a modifier of the type, the one-shots); the navy's named piece and
/// rule are core.game's.
/// </summary>
public sealed class SacrificeEffectNameTests
{
    [Fact]
    public void EveryOriginalTypeIsRegisteredUnderItsName()
    {
        var named = MatchKit.Catalog().Named;
        foreach (var type in Enum.GetValues<SacrificeEffectType>())
        {
            var name = SacrificeEffectNames.Of(type);
            Assert.NotNull(name);
            Assert.True(named.TryGet<ISacrificeEffect>(SacrificeEffectNames.Registry, name!, out var effect), name);
            if ((int)type < 15) Assert.Equal(SacrificeModifierNames.Of(type), Assert.IsAssignableFrom<ModifierEffect>(effect).Modifier);
            Assert.Equal((int)type > SacrificeSystem.OneShotTypeAbove, effect.FiresOnce);
        }
        Assert.Equal("sacrifice.soldierDamage", SacrificeEffectNames.Of(SacrificeEffectType.SoldierDamage));
        Assert.Equal("sacrifice.functionDestroyShips", SacrificeEffectNames.Of(SacrificeEffectType.FunctionDestroyShips));
        Assert.Null(SacrificeEffectNames.Of((SacrificeEffectType)1002));
    }

    [Fact]
    public void TheNavysPieceAndRuleAreTheOriginals()
    {
        var catalog = MatchKit.Catalog();
        Assert.True(catalog.Named.TryGet<IShipFerry>(NavyNames.FerryRegistry, NavyNames.Ferry, out var ferry));
        Assert.IsType<ShipFerry>(ferry);
        Assert.IsType<OriginalRouteCapacity>(catalog.Rules.Get<IRouteCapacityRule>());
    }
}
