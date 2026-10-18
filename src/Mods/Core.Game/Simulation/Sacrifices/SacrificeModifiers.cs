using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// One player's sacrifice modifier table (<c>ai::logic::SacrificeModifiers</c>, 0xf8 bytes inside the player's sacrifice
/// record; properties-data.md §3.9): <c>flags[15]</c>, <c>ownBonus[15]</c>, <c>hostileDivisor[15]</c>, <c>effective[15]</c> and the
/// player index, each array indexed by effect type. Never updated incrementally: <see cref="SacrificeSystem"/> resets every
/// table and offers every running sacrifice to it (<c>RecomputeModifiers</c> S 00662fb0). Every value is float32 as in the
/// original: <c>FILD; FDIV double 100.0</c> at 24-bit precision is one rounding of <c>a / 100</c>, which C# float division of the
/// exact operands gives (S 006630b0).
/// </summary>
public sealed class SacrificeModifiers
{
    readonly int[] flags = new int[TypeCount];
    readonly float[] ownBonus = new float[TypeCount], hostileDivisor = new float[TypeCount], effective = new float[TypeCount];
    // the goods the own CornDoubleProduction effects double (the remake's DoubledGoodsDef), and whether one of them had none
    // and so doubles the goods with the original's rule (the literal corn of S 00663450)
    readonly List<RegistryEntry> doubledGoods = new();
    bool doublesRuleGoods;

    internal SacrificeModifiers(int player)
    {
        Player = player;
        Reset();
    }

    /// <summary>
    /// The effect types below which an effect is a modifier (<c>type &lt; 0xf</c>, <c>ApplyEffectList</c> S 00663560).
    /// </summary>
    public static int TypeCount => 15;

    /// <summary>
    /// +0xf4: the table's player.
    /// </summary>
    public int Player { get; }

    /// <summary>
    /// <c>flags[type]</c> (+0x00): set by the own effects 7, 10, 12 (to 1) and 14 (to <c>arg1</c>).
    /// </summary>
    public int Flag(SacrificeEffectType type) => flags[(int)type];

    /// <summary>
    /// <c>ownBonus[type]</c> (+0x3c); read directly only for <c>SoldierDamage</c> (S 00663610).
    /// </summary>
    public float OwnBonus(SacrificeEffectType type) => ownBonus[(int)type];

    /// <summary>
    /// <c>hostileDivisor[type]</c> (+0x78).
    /// </summary>
    public float HostileDivisor(SacrificeEffectType type) => hostileDivisor[(int)type];

    /// <summary>
    /// <c>effective[type]</c> (+0xb4) = <c>ownBonus / hostileDivisor</c>, stored after every effect call.
    /// </summary>
    public float Effective(SacrificeEffectType type) => effective[(int)type];

    /// <summary>
    /// <c>ApplyAmountDoubling</c>'s test (S 00663450, reached from <c>GetEntryWithModifiers</c> S 00661c50): a product slot holding
    /// the good yields twice its amount. The original: <c>flags[12] &gt; 0</c> and the good is the literal <c>corn</c>; here the
    /// good is one an own <c>CornDoubleProduction</c> effect names (<see cref="DoubledGoodsDef"/> on its sacrifice) or, for an
    /// effect whose sacrifice names none, one that carries <see cref="GoodRulesDef.DoubledByCornSacrifice"/> (core.game gives it
    /// to <c>corn</c>, so without the component the rule is the original's).
    /// </summary>
    public bool DoublesProduct(RegistryEntry good) =>
        flags[(int)SacrificeEffectType.CornDoubleProduction] > 0
        && (doublesRuleGoods && GoodRulesDef.Of(good)?.DoubledByCornSacrifice == true || doubledGoods.Contains(good));

    /// <summary>
    /// The neutral state (<c>Slot_InitFloatDefaults</c> S 006634f0, S 00663530): flags 0, the three float arrays 1.0.
    /// </summary>
    internal void Reset()
    {
        Array.Clear(flags);
        Array.Fill(ownBonus, 1f);
        Array.Fill(hostileDivisor, 1f);
        Array.Fill(effective, 1f);
        doubledGoods.Clear();
        doublesRuleGoods = false;
    }

    /// <summary>
    /// <c>SacrificeModifiers::ApplySacrifice</c> S 00663630: only a sacrifice whose target player is this table's player, and
    /// only when its definition has effects; then <c>ApplyEffectList</c> S 00663560: every effect of a type below 15 in list
    /// order, the own rule when the sacrifice's owner is this table's player, the hostile rule otherwise.
    /// </summary>
    internal void ApplySacrifice(RunningSacrifice sacrifice)
    {
        if (sacrifice.Target != Player) return;
        foreach (var e in sacrifice.Def.Effects)
        {
            if ((int)e.Type >= TypeCount) continue;
            if (sacrifice.Owner == Player) ApplyOwn(e, sacrifice.Def);
            else ApplyHostile(e);
        }
    }

    /// <summary>
    /// <c>ApplyOwnEffect</c> S 006630b0: types 1, 2, 3, 8, 9, 11 <c>ownBonus = max(ownBonus, a / 100)</c>; 4, 5
    /// <c>min(ownBonus, a / 100)</c>; 6 <c>max(ownBonus, a)</c>; 7, 10, 12 <c>flags = 1</c>; 14 <c>flags = a</c>; then
    /// <c>effective = ownBonus / hostileDivisor</c> (every type, 0 and 13 included). For 12 the remake also records which goods
    /// the effect doubles (<see cref="DoublesProduct"/>): the sacrifice's <see cref="DoubledGoodsDef"/>, else the original's rule.
    /// </summary>
    void ApplyOwn(SacrificeEffect e, SacrificeDef def)
    {
        int t = (int)e.Type;
        float a = e.Arg1;
        switch (e.Type)
        {
            case SacrificeEffectType.CarrierSpeed or SacrificeEffectType.SoldierArmor or SacrificeEffectType.SoldierDamage
                or SacrificeEffectType.SoldierSpeed or SacrificeEffectType.ShipSpeed or SacrificeEffectType.BuildingArmor:
            {
                float v = a / 100f;
                if (ownBonus[t] < v) ownBonus[t] = v;
                break;
            }
            case SacrificeEffectType.ProductionSpeed or SacrificeEffectType.ArcherAttackSpeed:
            {
                float v = a / 100f;                                  // SacrificeModifiers_AssignMin S 00663070
                if (v < ownBonus[t]) ownBonus[t] = v;
                break;
            }
            case SacrificeEffectType.ArcherHitChance:
                if (ownBonus[t] < a) ownBonus[t] = a;                // SacrificeModifiers_AssignMax S 00663090
                break;
            case SacrificeEffectType.MinerNeedNoFood or SacrificeEffectType.PeaceTime:
                flags[t] = 1;
                break;
            case SacrificeEffectType.CornDoubleProduction:
                flags[t] = 1;
                if (DoubledGoodsDef.Of(def) is { } listed)
                {
                    foreach (var g in listed.Goods)
                        if (g.Entry is { } entry && !doubledGoods.Contains(entry)) doubledGoods.Add(entry);
                }
                else doublesRuleGoods = true;
                break;
            case SacrificeEffectType.ExpandTerritory:
                flags[t] = e.Arg1;
                break;
        }
        effective[t] = ownBonus[t] / hostileDivisor[t];
    }

    /// <summary>
    /// <c>ApplyHostileEffect</c> S 006631e0: types 1..6, 8, 9, 11 <c>hostileDivisor = max(hostileDivisor, a)</c>; 13
    /// <c>hostileDivisor = min(hostileDivisor, 1 / (a / 100))</c>; then <c>effective = ownBonus / hostileDivisor</c>.
    /// </summary>
    void ApplyHostile(SacrificeEffect e)
    {
        int t = (int)e.Type;
        float a = e.Arg1;
        switch (e.Type)
        {
            case SacrificeEffectType.CarrierSpeed or SacrificeEffectType.SoldierArmor or SacrificeEffectType.SoldierDamage
                or SacrificeEffectType.ProductionSpeed or SacrificeEffectType.ArcherAttackSpeed or SacrificeEffectType.ArcherHitChance
                or SacrificeEffectType.SoldierSpeed or SacrificeEffectType.ShipSpeed or SacrificeEffectType.BuildingArmor:
                if (hostileDivisor[t] < a) hostileDivisor[t] = a;
                break;
            case SacrificeEffectType.WorkerPause:
            {
                float v = 1f / (a / 100f);
                if (v < hostileDivisor[t]) hostileDivisor[t] = v;
                break;
            }
        }
        effective[t] = ownBonus[t] / hostileDivisor[t];
    }

    internal void WriteState(ChecksumWriter w)
    {
        for (int t = 0; t < TypeCount; t++)
        {
            w.Int32(flags[t]);
            w.Single(ownBonus[t]);
            w.Single(hostileDivisor[t]);
            w.Single(effective[t]);
        }
        w.Int32(Player);
    }
}
