using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Military;

/// <summary>
/// The soldier level lookups of <c>ai::properties::MilitaryConfig</c> (military.md §2.2) over the registry's
/// <see cref="MilitaryConfigDef"/>: per tribe, the kinds of its table (the original's two, 0 sword and 1 bow; a mod's kind at
/// its number, <see cref="MilitarySystem.Kinds"/>) of five levels each.
/// <para>
/// [deviation: crash]: the original fails (<c>_invalid_parameter_noinfo</c>) where a tribe has no entry in a map; these
/// return "none" (null, −1) there instead.
/// </para>
/// </summary>
[ModApi]
public static class SoldierTable
{
    /// <summary>
    /// The kinds the military table holds soldiers of (<see cref="MilitaryConfigDef.SoldierKinds"/>): the base game's two, and a
    /// table for each kind a mod adds.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static int KindCount(MilitaryConfigDef config) => config.SoldierKinds.Count;

    /// <summary>
    /// The levels of a kind: 0..4.
    /// </summary>
    public const int Levels = 5;

    /// <summary>
    /// <c>MilitaryConfig::GetSoldierId(tribe, kind, level)</c> S 00554090: the soldier good of a tribe's kind and level, or
    /// null when the data names none.
    /// </summary>
    public static Ref<GoodDef>? GetSoldier(MilitaryConfigDef config, RegistryEntry tribe, int kind, int level) =>
        kind >= 0 && kind < config.SoldierKinds.Count && level is >= 0 and < Levels
        && config.SoldierKinds[kind].Levels[level].Soldier.TryGetValue((TribeDef)tribe.Definition, out var good) ? good : null;

    /// <summary>
    /// <c>MilitaryConfig::FindSoldierLevel(tribe, good)</c> S 00553fb0: the level at which the good is a soldier of the tribe,
    /// of any kind, or −1. The original walks the levels 0..4 and within each level the kinds 0 and 1 (here every kind of the
    /// table in the order of their numbers).
    /// </summary>
    public static int FindSoldierLevel(MilitaryConfigDef config, RegistryEntry tribe, RegistryEntry good)
    {
        int kinds = KindCount(config);
        for (int level = 0; level < Levels; level++)
            for (int kind = 0; kind < kinds; kind++)
                if (GetSoldier(config, tribe, kind, level)?.Entry == good) return level;
        return -1;
    }

    /// <summary>
    /// The kind of a tribe's soldier good, or −1: the kind <see cref="FindSoldierLevel"/> found the good in.
    /// </summary>
    public static int FindSoldierKind(MilitaryConfigDef config, RegistryEntry tribe, RegistryEntry good)
    {
        int kinds = KindCount(config);
        for (int level = 0; level < Levels; level++)
            for (int kind = 0; kind < kinds; kind++)
                if (GetSoldier(config, tribe, kind, level)?.Entry == good) return kind;
        return -1;
    }

    /// <summary>
    /// <c>MilitaryConfig::GetMaxSoldierLevel(tribe, kind)</c> S 005540e0: the highest level <c>mi_setSoldierId</c> named for the
    /// tribe's kind, or −1 when it named none.
    /// </summary>
    public static int GetMaxSoldierLevel(MilitaryConfigDef config, RegistryEntry tribe, int kind) =>
        kind >= 0 && kind < config.SoldierKinds.Count && config.SoldierKinds[kind].MaxLevel.TryGetValue((TribeDef)tribe.Definition, out int max) ? max : -1;

    /// <summary>
    /// <c>ai::military::SoldierLevelRange</c> S 005703d0: the levels 0..max ascending, or max..0 descending (empty when the
    /// tribe has no level of the kind).
    /// </summary>
    public static IEnumerable<int> LevelRange(MilitaryConfigDef config, RegistryEntry tribe, int kind, bool ascending)
    {
        int max = GetMaxSoldierLevel(config, tribe, kind);
        if (ascending)
            for (int level = 0; level <= max; level++) yield return level;
        else
            for (int level = max; level >= 0; level--) yield return level;
    }
}
