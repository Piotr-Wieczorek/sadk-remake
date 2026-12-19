using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// One player's sacrifice modifier table (<c>ai::logic::SacrificeModifiers</c>, 0xf8 bytes inside the player's sacrifice
/// record; properties-data.md §3.9): <c>flags[15]</c>, <c>ownBonus[15]</c>, <c>hostileDivisor[15]</c>, <c>effective[15]</c> and the
/// player index, each array indexed by effect type. Never updated incrementally: <see cref="SacrificeSystem"/> resets every
/// table and offers every running sacrifice to it (<c>RecomputeModifiers</c> S 00662fb0). Every value is float32 as in the
/// original: <c>FILD; FDIV double 100.0</c> at 24-bit precision is one rounding of <c>a / 100</c>, which C# float division of the
/// exact operands gives (S 006630b0).
/// </summary>
[ModApi]
public sealed class SacrificeModifiers
{
    readonly int[] flags = new int[TypeCount];
    readonly float[] ownBonus = new float[TypeCount], hostileDivisor = new float[TypeCount], effective = new float[TypeCount];

    internal SacrificeModifiers(int player, bool readOnly = false)
    {
        Player = player;
        Reset();
        ReadOnly = readOnly;
    }

    /// <summary>
    /// The neutral table of an index that is not a slot (<see cref="SacrificeSystem.Modifiers"/>): shared by every world, so
    /// it refuses <see cref="SetValue"/> and <see cref="RaiseValue"/>.
    /// </summary>
    public bool ReadOnly { get; }

    void Writing()
    {
        if (ReadOnly) throw new InvalidOperationException("the neutral sacrifice modifiers of a player index that is no slot cannot change");
        Version++;
    }

    /// <summary>
    /// Counts the table's writes, so what the presentation draws of the table's player (a settler's speed effect, a building's
    /// buffs) is compared again after one (<see cref="SacrificeSystem.ModifiersVersion"/>). Presentation bookkeeping: neither
    /// saved nor hashed.
    /// </summary>
    internal int Version { get; private set; }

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
    /// The neutral state (<c>Slot_InitFloatDefaults</c> S 006634f0, S 00663530): flags 0, the three float arrays 1.0; no named
    /// value.
    /// </summary>
    internal void Reset()
    {
        Version++;
        Array.Clear(flags);
        Array.Fill(ownBonus, 1f);
        Array.Fill(hostileDivisor, 1f);
        Array.Fill(effective, 1f);
        values?.Clear();
    }

    /// <summary>
    /// <c>SacrificeModifiers::ApplySacrifice</c> S 00663630: only a sacrifice whose target player is this table's player, and
    /// only when its definition has effects; then <c>ApplyEffectList</c> S 00663560: every effect in list order offered to the
    /// table (<see cref="ISacrificeEffect.Modify"/>): the original's types below 15 apply the own rule when the sacrifice's
    /// owner is this table's player, the hostile rule otherwise; the others do nothing.
    /// </summary>
    internal void ApplySacrifice(RunningSacrifice sacrifice, SacrificeSystem.ResolvedEffect[] effects)
    {
        if (sacrifice.Target != Player) return;
        foreach (var e in effects) e.Code.Modify(new SacrificeModifierContext(this, sacrifice, e.Row, e.Use));
    }

    /// <summary>
    /// A named value of the table (remake addition, mods.md §14.4): what a mod's effect sets while its sacrifice runs
    /// (<see cref="ISacrificeEffect.Modify"/>), read by its rules and systems as the original's readers read the arrays;
    /// <paramref name="neutral"/> while no running sacrifice set it. Reset with the table before every rebuild.
    /// </summary>
    public float Value(string name, float neutral = 1f) => values is not null && values.TryGetValue(name, out float v) ? v : neutral;

    /// <summary>
    /// Whether a running sacrifice set the named value (<see cref="Value"/>) since the last rebuild.
    /// </summary>
    public bool HasValue(string name) => values is not null && values.ContainsKey(name);

    /// <summary>
    /// Sets a named value (<see cref="Value"/>), from an effect's <see cref="ISacrificeEffect.Modify"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">the table is the neutral one (<see cref="ReadOnly"/>)</exception>
    public void SetValue(string name, float value)
    {
        Writing();
        (values ??= new(StringComparer.Ordinal))[name] = value;
    }

    /// <summary>
    /// Raises a named value to <paramref name="value"/> when it is unset or lower: two running sacrifices of the effect give
    /// the stronger one, as the original's own bonuses do (<c>SacrificeModifiers_AssignMax</c> S 00663090).
    /// </summary>
    /// <exception cref="InvalidOperationException">the table is the neutral one (<see cref="ReadOnly"/>)</exception>
    public void RaiseValue(string name, float value)
    {
        Writing();
        if (!HasValue(name) || Value(name) < value) SetValue(name, value);
    }

    SortedDictionary<string, float>? values;

    /// <summary>
    /// <c>ApplyOwnEffect</c> S 006630b0: types 1, 2, 3, 8, 9, 11 <c>ownBonus = max(ownBonus, a / 100)</c>; 4, 5
    /// <c>min(ownBonus, a / 100)</c>; 6 <c>max(ownBonus, a)</c>; 7, 10, 12 <c>flags = 1</c>; 14 <c>flags = a</c>; then
    /// <c>effective = ownBonus / hostileDivisor</c> (every type, 0 and 13 included).
    /// </summary>
    internal void ApplyOwn(SacrificeEffectType type, int arg1)
    {
        Version++;
        int t = (int)type;
        float a = arg1;
        switch (type)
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
            case SacrificeEffectType.MinerNeedNoFood or SacrificeEffectType.PeaceTime or SacrificeEffectType.CornDoubleProduction:
                flags[t] = 1;
                break;
            case SacrificeEffectType.ExpandTerritory:
                flags[t] = arg1;
                break;
        }
        effective[t] = ownBonus[t] / hostileDivisor[t];
    }

    /// <summary>
    /// <c>ApplyHostileEffect</c> S 006631e0: types 1..6, 8, 9, 11 <c>hostileDivisor = max(hostileDivisor, a)</c>; 13
    /// <c>hostileDivisor = min(hostileDivisor, 1 / (a / 100))</c>; then <c>effective = ownBonus / hostileDivisor</c>.
    /// </summary>
    internal void ApplyHostile(SacrificeEffectType type, int arg1)
    {
        Version++;
        int t = (int)type;
        float a = arg1;
        switch (type)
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
        if (values is null) return;
        foreach (var (name, value) in values)
        {
            w.String(name);
            w.Single(value);
        }
    }
}
