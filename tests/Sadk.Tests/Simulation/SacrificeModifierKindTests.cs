using Core.Game;
using Core.Game.Map;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The sacrifice modifiers as a kind (<see cref="ISacrificeModifier"/>, docs/remake/mods.md §14.6): the base game's fifteen
/// combine an effect's value as the original's fixed algebra did (<c>ApplyOwnEffect</c> S 006630b0,
/// <c>ApplyHostileEffect</c> S 006631e0), and a mod's modifier is set by its effect, read through its handle and hashed.
/// </summary>
public sealed class SacrificeModifierKindTests
{
    // the original's algebra as SacrificeModifiers.ApplyOwn and ApplyHostile held it before the modifiers were a kind
    static void OldOwn(int t, int arg1, ref int flag, ref float own)
    {
        float a = arg1;
        switch (t)
        {
            case 1 or 2 or 3 or 8 or 9 or 11: { float v = a / 100f; if (own < v) own = v; break; }
            case 4 or 5: { float v = a / 100f; if (v < own) own = v; break; }
            case 6: if (own < a) own = a; break;
            case 7 or 10 or 12: flag = 1; break;
            case 14: flag = arg1; break;
        }
    }

    static void OldHostile(int t, int arg1, ref float divisor)
    {
        float a = arg1;
        switch (t)
        {
            case 1 or 2 or 3 or 4 or 5 or 6 or 8 or 9 or 11: if (divisor < a) divisor = a; break;
            case 13: { float v = 1f / (a / 100f); if (v < divisor) divisor = v; break; }
        }
    }

    /// <summary>
    /// For each of the fifteen, 2000 random sequences of up to 12 own and hostile effects (values from −50 to 1000, the
    /// table's neutral start): flag, own bonus, hostile divisor and effective factor bit for bit as the old algebra's.
    /// </summary>
    [Fact]
    public void TheBaseModifiersCombineAsTheOriginalsFixedAlgebra()
    {
        var kinds = SacrificeModifierSet.Resolve(SimKit.Catalog(SimKit.CoreGame).Named);
        Assert.Equal(SacrificeModifierSet.BaseCount, kinds.Count);
        var rng = new Random(16);
        for (int t = 0; t < SacrificeModifierSet.BaseCount; t++)
        {
            var m = kinds.All[t];
            Assert.Equal((t, t, SacrificeModifierNames.Of((SacrificeEffectType)t)), (m.Id, m.Index, m.Name));
            for (int run = 0; run < 2000; run++)
            {
                var v = new SacrificeModifierValue { OwnBonus = 1f, HostileDivisor = 1f };
                int flag = 0;
                float own = 1f, divisor = 1f;
                for (int n = rng.Next(13); n > 0; n--)
                {
                    int arg = rng.Next(-50, 1001);
                    if (rng.Next(2) == 0)
                    {
                        m.Kind.Own(ref v, arg);
                        OldOwn(t, arg, ref flag, ref own);
                    }
                    else
                    {
                        m.Kind.Hostile(ref v, arg);
                        OldHostile(t, arg, ref divisor);
                    }
                    Assert.Equal(flag, v.Flag);
                    Assert.Equal(BitConverter.SingleToInt32Bits(own), BitConverter.SingleToInt32Bits(v.OwnBonus));
                    Assert.Equal(BitConverter.SingleToInt32Bits(divisor), BitConverter.SingleToInt32Bits(v.HostileDivisor));
                    Assert.Equal(BitConverter.SingleToInt32Bits(own / divisor), BitConverter.SingleToInt32Bits(v.OwnBonus / v.HostileDivisor));
                }
            }
        }
    }

    /// <summary>
    /// A mod's modifier (<see cref="SimTestTypes.TestSuperiority"/>, id 15) after the base game's fifteen, set by its wrap of
    /// the carrier speed effect while a carrier speed sacrifice runs: 3.0 for its owner as the base modifier, 1.0 for the
    /// other player and the neutral table; a save and load rebuilds it with an equal state hash; a world with core.game alone
    /// has no such modifier. Skipped without a conversion.
    /// </summary>
    [Fact]
    public void AModsModifierIsSetByItsEffectAndReadThroughItsHandle()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: MatchKit.Catalog(SimulationSource.Of("test",
            typeof(SimTestTypes.TestSuperiority), typeof(SimTestTypes.CarrierSpeedAndSuperiority))));
        var sacrifices = world.System<SacrificeSystem>();
        var superiority = Assert.IsType<SacrificeModifier>(sacrifices.ModifierKinds.Named(SimTestTypes.TestSuperiority.Name));
        Assert.Equal((15, 15, 16), (superiority.Id, superiority.Index, sacrifices.ModifierKinds.Count));

        var flame = SacrificeTests.PlaceFlame(world, 0);
        var def = world.Registry!.Get(BaseKinds.Sacrifice, "sacrifice_carrierSpeed");
        Assert.True(world.Execute(new OrderSacrifice(flame.Id.Value, def.OriginalId!.Value), 0).Accepted);
        flame.Requests.ClearAll();
        foreach (var cost in ((SacrificeDef)def.Definition).Costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        world.BeginTick();
        world.UpdateSystems();
        Assert.Single(sacrifices.RunningOf(0));
        Assert.Equal(3f, sacrifices.Modifiers(0).Effective(sacrifices.ModifierKinds.CarrierSpeed));
        Assert.Equal(3f, sacrifices.Modifiers(0).Effective(superiority));
        Assert.Equal(1f, sacrifices.Modifiers(1).Effective(superiority));
        Assert.Equal(1f, sacrifices.Modifiers(-1).Effective(superiority));
        Assert.True(sacrifices.Modifiers(-1).ReadOnly);

        var bytes = world.Save(world.CurrentClock);
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(bytes, world.Registry!));
        var again = loaded.System<SacrificeSystem>();
        Assert.Equal(3f, again.Modifiers(0).Effective(again.ModifierKinds.Named(SimTestTypes.TestSuperiority.Name)!));
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());

        Assert.Null(MatchKit.Build(MatchKit.Map("MP_2P_steinfjord")).System<SacrificeSystem>().ModifierKinds.Named(SimTestTypes.TestSuperiority.Name));
    }
}
