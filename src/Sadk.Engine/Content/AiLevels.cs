using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// One computer level a match setup offers (<see cref="AiLevels"/>): the number a player slot stores, the text its menus show
/// and the AI profile a computer player of that level plays.
/// </summary>
/// <param name="Level">the slot's number (<c>MatchSlot.AiLevel</c>, <see cref="AiProfileDef.Level"/>)</param>
/// <param name="Text">the menus' text key or text (<see cref="AiProfileDef.LevelText"/>)</param>
/// <param name="Profile">the AI profile's entry (kind <see cref="BaseKinds.AiProfile"/>)</param>
[ModApi(Since = "0.3")]
public sealed record AiLevel(int Level, string Text, RegistryEntry Profile)
{
    /// <summary>
    /// The profile's definition.
    /// </summary>
    public AiProfileDef Definition => (AiProfileDef)Profile.Definition;
}

/// <summary>
/// The computer levels the match setups offer (the free game's rows, a multiplayer room's, the map editor's start positions)
/// and which AI profile a computer player of a level plays: every profile whose <see cref="AiProfileDef.LevelText"/> names it,
/// by <see cref="AiProfileDef.Level"/>; of two profiles with one level the one defined later. core.game's data gives the
/// original's three profiles levels 0..2 (<c>defs/ai-levels.xml</c>), so a mod adds a level as data: a profile with the next
/// free level and its text (<c>&lt;AiProfile key="master.master" parent="ai_strong" Level="3" LevelText="!CPU Master"/&gt;</c>),
/// its computer players named by the text keys <c>&lt;tribe&gt;_AI_&lt;level&gt;_&lt;slot&gt;</c> and shown with the avatar
/// <c>game/npc/&lt;tribe&gt;&lt;level + 1&gt;.xml</c>, as the original's three are. Code that gives something to "every level
/// from Hard up" asks this list in its data stage's updates, where every mod's profiles are defined:
/// <code><![CDATA[
/// public void Updates(DataStageContext ctx)
/// {
///     foreach (var level in AiLevels.Of(ctx.Registry))
///         if (level.Level >= 2) level.Definition.Tasks.Add(new SlotUse("aiimprovements.noBackoff"));
/// }
/// ]]></code>
/// <para>
/// A registry whose profiles name no level (the original's property scripts alone, without core.game's XML) offers the
/// original's three by the executable's own rule: <c>Game_CreatePlayersFromDescriptor</c> S 005abb60 activates a computer of
/// level 0, 1, 2 with profile 1, 2, 3 (any other level with 1), and the free game's type combo (S 005e8820) shows them as
/// <c>!CPU Easy</c>, <c>!CPU Medium</c>, <c>!CPU Hard</c>.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public static class AiLevels
{
    /// <summary>
    /// The executable's three levels: the profile's original id and the combo's text (S 005abb60, S 005e8820).
    /// </summary>
    static readonly (int ProfileId, string Text)[] Original = [(1, "!CPU Easy"), (2, "!CPU Medium"), (3, "!CPU Hard")];

    /// <summary>
    /// The offered levels, ascending.
    /// </summary>
    public static IReadOnlyList<AiLevel> Of(Registry.Registry registry)
    {
        if (!registry.TryGetKind(BaseKinds.AiProfile, out _)) return [];
        var byLevel = new SortedDictionary<int, AiLevel>();
        foreach (var e in registry.Entries(BaseKinds.AiProfile))
            if (e.Definition is AiProfileDef { LevelText.Length: > 0 } p) byLevel[p.Level] = new AiLevel(p.Level, p.LevelText, e);
        if (byLevel.Count == 0)
            for (int level = 0; level < Original.Length; level++)
                if (registry.TryGetById(BaseKinds.AiProfile, Original[level].ProfileId, out var e) && e.Definition is AiProfileDef)
                    byLevel[level] = new AiLevel(level, Original[level].Text, e);
        return [.. byLevel.Values];
    }

    /// <summary>
    /// The level <paramref name="level"/> among the offered ones, or null.
    /// </summary>
    public static AiLevel? Find(Registry.Registry registry, int level) => Of(registry).FirstOrDefault(l => l.Level == level);

    /// <summary>
    /// The id of the AI profile a computer player of <paramref name="level"/> plays: the offered level's profile; a level no
    /// profile offers (a save or a map made with a mod that is missing now) plays the lowest offered level's, as the original
    /// plays profile 1 for any level but 1 and 2 (S 005abb60). Where no level is offered at all (a registry without the
    /// profiles), the executable's rule itself: level 0, 1, 2 → 1, 2, 3, any other → 1.
    /// </summary>
    public static int ProfileId(Registry.Registry registry, int level)
    {
        var levels = Of(registry);
        if (levels.Count == 0) return Original[level is >= 0 and < 3 ? level : 0].ProfileId;
        foreach (var l in levels)
            if (l.Level == level) return l.Profile.Id;
        return levels[0].Profile.Id;
    }
}
