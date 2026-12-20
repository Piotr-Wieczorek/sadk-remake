using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// One player's sacrifice modifier table (<c>ai::logic::SacrificeModifiers</c>, 0xf8 bytes inside the player's sacrifice
/// record; properties-data.md §3.9): <c>flags[15]</c>, <c>ownBonus[15]</c>, <c>hostileDivisor[15]</c>, <c>effective[15]</c> and the
/// player index, each array indexed by modifier (<see cref="SacrificeModifier.Index"/>: the original's type for the base
/// game's fifteen, a mod's modifiers after them, <see cref="SacrificeModifierSet"/>). Never updated incrementally:
/// <see cref="SacrificeSystem"/> resets every table and offers every running sacrifice to it (<c>RecomputeModifiers</c>
/// S 00662fb0). Every value is float32 as in the original: <c>FILD; FDIV double 100.0</c> at 24-bit precision is one rounding
/// of <c>a / 100</c>, which C# float division of the exact operands gives (S 006630b0).
/// </summary>
[ModApi]
public sealed class SacrificeModifiers
{
    int[] flags = new int[SacrificeModifierSet.BaseCount];
    float[] ownBonus = new float[SacrificeModifierSet.BaseCount], hostileDivisor = new float[SacrificeModifierSet.BaseCount],
        effective = new float[SacrificeModifierSet.BaseCount];

    internal SacrificeModifiers(int player, SacrificeModifierSet? kinds = null, bool readOnly = false)
    {
        Player = player;
        if (kinds is not null) Bind(kinds);
        Reset();
        ReadOnly = readOnly;
    }

    /// <summary>
    /// The table's modifiers (<see cref="SacrificeSystem.ModifierKinds"/>); null until the sacrifice system resolved them, while
    /// the table holds the base game's fifteen.
    /// </summary>
    public SacrificeModifierSet? Kinds { get; private set; }

    // the arrays sized to the world's modifiers: a mod's after the base game's fifteen
    internal void Bind(SacrificeModifierSet kinds)
    {
        Kinds = kinds;
        if (kinds.Count == flags.Length) return;
        flags = new int[kinds.Count];
        ownBonus = new float[kinds.Count];
        hostileDivisor = new float[kinds.Count];
        effective = new float[kinds.Count];
        Reset();
    }

    /// <summary>
    /// The neutral table of an index that is not a slot (<see cref="SacrificeSystem.Modifiers"/>): it refuses
    /// <see cref="Apply"/>.
    /// </summary>
    public bool ReadOnly { get; }

    /// <summary>
    /// Counts the table's writes, so what the presentation draws of the table's player (a settler's speed effect, a building's
    /// buffs) is compared again after one (<see cref="SacrificeSystem.ModifiersVersion"/>). Presentation bookkeeping: neither
    /// saved nor hashed.
    /// </summary>
    internal int Version { get; private set; }

    /// <summary>
    /// +0xf4: the table's player.
    /// </summary>
    public int Player { get; }

    /// <summary>
    /// <c>flags[type]</c> (+0x00): set by the switches (the original's own effects 7, 10, 12 to 1, 14 to <c>arg1</c>).
    /// </summary>
    public int Flag(SacrificeModifier modifier) => flags[modifier.Index];

    /// <summary>
    /// <c>ownBonus[type]</c> (+0x3c); read directly only for <c>SoldierDamage</c> (S 00663610).
    /// </summary>
    public float OwnBonus(SacrificeModifier modifier) => ownBonus[modifier.Index];

    /// <summary>
    /// <c>hostileDivisor[type]</c> (+0x78).
    /// </summary>
    public float HostileDivisor(SacrificeModifier modifier) => hostileDivisor[modifier.Index];

    /// <summary>
    /// <c>effective[type]</c> (+0xb4) = <c>ownBonus / hostileDivisor</c>, stored after every effect call.
    /// </summary>
    public float Effective(SacrificeModifier modifier) => effective[modifier.Index];

    /// <summary>
    /// <c>flags[index]</c> by the modifier's place (<see cref="SacrificeModifier.Index"/>; the original's type for the base
    /// game's): what the sacrifices view answers (<see cref="ISacrificesView.Flag"/>).
    /// </summary>
    public int Flag(int index) => flags[index];

    /// <summary>
    /// <c>effective[index]</c> by the modifier's place (<see cref="ISacrificesView.Effective"/>).
    /// </summary>
    public float Effective(int index) => effective[index];

    /// <summary>
    /// The neutral state (<c>Slot_InitFloatDefaults</c> S 006634f0, S 00663530): flags 0, the three float arrays 1.0.
    /// [decision: closed — a step of the tables' rebuild from the running sacrifices (SacrificeSystem.StartSacrifice, RemoveSacrifice); a mod's effect changes a table through Apply]
    /// </summary>
    internal void Reset()
    {
        Version++;
        Array.Clear(flags);
        Array.Fill(ownBonus, 1f);
        Array.Fill(hostileDivisor, 1f);
        Array.Fill(effective, 1f);
    }

    /// <summary>
    /// <c>SacrificeModifiers::ApplySacrifice</c> S 00663630: only a sacrifice whose target player is this table's player, and
    /// only when its definition has effects; then <c>ApplyEffectList</c> S 00663560: every effect in list order offered to the
    /// table (<see cref="ISacrificeEffect.Modify"/>): the modifiers' effects apply the own rule when the sacrifice's owner is
    /// this table's player, the hostile rule otherwise (<see cref="Apply"/>); the others do nothing.
    /// [decision: closed — a step of the tables' rebuild from the running sacrifices; a mod's effect changes a table through Apply]
    /// </summary>
    internal void ApplySacrifice(RunningSacrifice sacrifice, SacrificeSystem.ResolvedEffect[] effects)
    {
        if (sacrifice.Target != Player) return;
        foreach (var e in effects) e.Code.Modify(new SacrificeModifierContext(this, sacrifice, e.Row, e.Use));
    }

    /// <summary>
    /// One effect's part in a modifier (<c>ApplyEffectList</c> S 00663560 for one effect): the modifier's own rule
    /// (<see cref="ISacrificeModifier.Own"/>, <c>ApplyOwnEffect</c> S 006630b0) when the sacrifice is the table player's own
    /// (<see cref="SacrificeModifierContext.Own"/>), else its hostile rule (<see cref="ISacrificeModifier.Hostile"/>,
    /// <c>ApplyHostileEffect</c> S 006631e0), with the effect's first value; then <c>effective = ownBonus / hostileDivisor</c>
    /// (every type, the original's 0 and 13 included). What a mod's effect calls from <see cref="ISacrificeEffect.Modify"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">the table is the neutral one (<see cref="ReadOnly"/>)</exception>
    public void Apply(SacrificeModifier modifier, in SacrificeModifierContext c)
    {
        if (ReadOnly) throw new InvalidOperationException("the neutral sacrifice modifiers of a player index that is no slot cannot change");
        Version++;
        int t = modifier.Index;
        var v = new SacrificeModifierValue { Flag = flags[t], OwnBonus = ownBonus[t], HostileDivisor = hostileDivisor[t] };
        if (c.Own) modifier.Kind.Own(ref v, c.Arg1);
        else modifier.Kind.Hostile(ref v, c.Arg1);
        (flags[t], ownBonus[t], hostileDivisor[t]) = (v.Flag, v.OwnBonus, v.HostileDivisor);
        effective[t] = ownBonus[t] / hostileDivisor[t];
    }

    /// <summary>
    /// The state hash's part: the base game's fifteen modifiers and the player as the original's table holds them, then a
    /// mod's modifiers (only when the match has one) with their names.
    /// </summary>
    internal void WriteState(ChecksumWriter w)
    {
        int n = Math.Min(SacrificeModifierSet.BaseCount, flags.Length);
        for (int t = 0; t < n; t++)
        {
            w.Int32(flags[t]);
            w.Single(ownBonus[t]);
            w.Single(hostileDivisor[t]);
            w.Single(effective[t]);
        }
        w.Int32(Player);
        for (int t = n; t < flags.Length; t++)
        {
            w.String(Kinds!.All[t].Name);
            w.Int32(flags[t]);
            w.Single(ownBonus[t]);
            w.Single(hostileDivisor[t]);
            w.Single(effective[t]);
        }
    }
}
