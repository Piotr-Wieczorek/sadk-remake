using Sadk.Formats.Settings;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// Which animation a character plays: the original's presentation rules over simulation state (animation-models.md
/// §3.9), by name instead of by the original's numeric tables, which the original builds from the same names. The simulation
/// side (or whoever drives the characters) maps its state to a slot type and selection keys; the character layer plays
/// the animation this picks (<c>CharacterLayer.Play</c>).
/// </summary>
public static class AnimationChoice
{
    /// <summary>
    /// The slot type of an action timer kind (<c>CharacterAnimation::UpdateLogic</c> S 006c6590): 2 → 8 <c>PutDown</c>,
    /// 3 → 7 <c>Pickup</c>, 4 → 4 <c>WorkLoop0</c>, 5 → 5 <c>WorkLoop1</c>, 6 → 6 <c>WorkLoop2</c>, 7 → 9 <c>Hit</c>, any other
    /// → -1 (the type then comes from the movement: <see cref="MovementType"/>).
    /// </summary>
    public static int TypeOfActionTimer(int kind) => kind switch
    {
        2 => 8,
        3 => 7,
        4 => 4,
        5 => 5,
        6 => 6,
        7 => 9,
        _ => -1,
    };

    /// <summary>
    /// The slot type without an action (<c>CCharacter::UpdateLogic</c> S 006909f0 step 6): below the water level
    /// <c>2 + moving</c> (<c>SwimIdle</c>, <c>SwimFwd</c>), else <c>moving ? 1 : 0</c> (<c>Walk</c>, <c>Stand</c>).
    /// </summary>
    public static int MovementType(bool moving, bool belowWater) => (belowWater ? 2 : 0) + (moving ? 1 : 0);

    /// <summary>
    /// Whether a type plays once and holds its last key when its request leaves the loop mode to the default
    /// (<c>SetAnimationType</c> S 006c64c0: <c>type &gt; 3</c>); stand, walk and swim loop.
    /// </summary>
    public static bool PlaysOnce(int type) => type > 3;

    /// <summary>
    /// The animation of a slot type (<c>AnimationSet::GetAnimIdForSlot</c> S 006ca8d0), first hit of: the workplace's
    /// building name (<paramref name="building"/>, table C), the settler's profession (<paramref name="profession"/>, table
    /// B), the good it holds (<paramref name="item"/>, table A), the slot's default. Names are the slot name followed by the
    /// key's name without a separator, compared exactly; the first record of a name decides (<c>FindAnimIdByName</c>
    /// S 006ca790). Tables B and C are per tribe: a record with a tribe mask is found there only when the mask has the bit
    /// <c>tribeId &amp; 31</c> (<paramref name="tribeId"/>: the tribe's original id, e.g. <c>0xb0d378a3</c>); the shipped
    /// masks never have it (§3.9). Null when nothing matches.
    /// </summary>
    public static CharacterAnimation? Resolve(AnimationList set, IReadOnlyList<string> slots, int type, string? building = null,
        string? profession = null, string? item = null, int? tribeId = null)
    {
        if (type < 0 || type >= slots.Count) return null;
        var slot = slots[type];
        if (building is not null && PerTribe(set.Find(slot + building), tribeId) is { } c) return c;
        if (profession is not null && PerTribe(set.Find(slot + profession), tribeId) is { } b) return b;
        if (item is not null && set.Find(slot + item) is { } a) return a;
        return set.Find(slot);
    }

    /// <summary>
    /// Whether a slot type has an animation of the workplace's building (table C) or of the profession (table B) for the
    /// tribe (<c>AnimationSet::HasSlotOverride</c> S 006caa80 as <c>CharacterAnimation::HasSlotOverrideForCurrent</c>
    /// S 006c61a0 asks it: key A passed as none), the test before a worker's clip opens its workplace's door
    /// (<c>CharacterWorker::UpdateWorkplaceWork</c> S 006c88c0).
    /// </summary>
    public static bool HasOverride(AnimationList set, IReadOnlyList<string> slots, int type, string? building, string? profession,
        int? tribeId)
    {
        if (type < 0 || type >= slots.Count) return false;
        var slot = slots[type];
        return building is not null && PerTribe(set.Find(slot + building), tribeId) is not null
               || profession is not null && PerTribe(set.Find(slot + profession), tribeId) is not null;
    }

    // the tribe test of FindAnimIdByName S 006ca790 with a tribe: a non-zero mask must have the tribe's bit
    static CharacterAnimation? PerTribe(CharacterAnimation? a, int? tribeId) =>
        a is null || a.Tribes == 0 || tribeId is int t && (a.Tribes & (1 << (t & 31))) != 0 ? a : null;
}
