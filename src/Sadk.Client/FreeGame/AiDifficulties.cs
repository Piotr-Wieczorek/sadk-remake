using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// One entry of a computer seat's difficulty list (<see cref="AiDifficulties"/>): a computer level, or an AI profile that is no
/// level.
/// </summary>
/// <param name="Text">the text key (or text) the list shows: the level's <see cref="AiProfileDef.LevelText"/>, a profile's
/// <see cref="ISetupChoice.ChoiceTitle"/></param>
/// <param name="Level">the level the seat carries once it chooses the entry; null for a profile whose own
/// <see cref="AiProfileDef.Level"/> the set-ups do not offer: the seat keeps the level it had</param>
/// <param name="Profile">the profile the seat chooses beside its level (core.game's slot setting <c>core.game.aiProfile</c>);
/// empty for a level, whose profile follows the level</param>
public sealed record AiDifficulty(string Text, int? Level, string Profile)
{
    /// <summary>
    /// The entry is a level (its profile follows the level, the original's rule S 005abb60).
    /// </summary>
    public bool IsLevel => Profile.Length == 0;
}

/// <summary>
/// The difficulty a computer seat of the free game's and a room's rows is given (the maintainer's decision of 2026-12-21: who sits
/// there, the tribe, then for a computer one difficulty list): the computer levels the data offers in their order
/// (<see cref="AiLevels"/>: core.game's <c>!core.game.ai.easy</c>, <c>.medium</c>, <c>.hard</c>, then a mod's), then every AI profile
/// that is no level and that the data offers (<see cref="AiProfileDef.Offered"/>, by its <see cref="AiProfileDef.Title"/>, else its
/// name), in definition order. The campaign's three profiles are not offered (core.game's <c>defs/ai-levels.xml</c>); a mod's profile
/// is listed without anything else, and a mod withdraws its own with <c>Offered="false"</c>. A seat's difficulty is two values of the
/// set-up: its level (<c>MatchSlot.AiLevel</c>, a room's <c>SessionSlot.AiLevel</c>) and its chosen profile (<see cref="Setting"/>):
/// a level sets the level and clears the profile, so the profile follows the level as in the original; a profile sets it and the
/// level its <see cref="AiProfileDef.Level"/> where the set-ups offer that level, else the seat keeps its level
/// (<see cref="AiDifficulty.Level"/>). The original has only the type combo's three levels (S 005e8820, the room's S 004550f0).
/// </summary>
public static class AiDifficulties
{
    /// <summary>
    /// core.game's slot setting of the chosen profile (<c>ComputerPlayerSystem.ChosenProfiles</c>), by its full name.
    /// </summary>
    public const string Setting = "core.game.aiProfile";

    /// <summary>
    /// The entries a computer seat chooses from: the offered levels, then the offered profiles that are no level. None for a
    /// registry without AI profiles.
    /// </summary>
    public static IReadOnlyList<AiDifficulty> Of(Registry registry)
    {
        var levels = AiLevels.Of(registry);
        var list = levels.Select(l => new AiDifficulty(l.Text, l.Level, "")).ToList();
        foreach (var (key, title) in SetupChoices.Of(registry, BaseKinds.AiProfile))
        {
            if (!registry.TryGet(BaseKinds.AiProfile, key, out var e) || e.Definition is not AiProfileDef p) continue;
            // a level's profile is offered as its level (also one a later profile of its level replaced: the text would repeat)
            if (p.LevelText.Length > 0 || levels.Any(l => l.Profile.Key == key)) continue;
            list.Add(new AiDifficulty(title, levels.Any(l => l.Level == p.Level) ? p.Level : null, key));
        }
        return list;
    }

    /// <summary>
    /// The entry a seat of <paramref name="level"/> with the chosen profile <paramref name="profile"/> (empty, null: none) shows: the
    /// chosen profile's entry; a chosen profile that is a level's (a set-up of the former slot column, which listed the levels'
    /// profiles too) that level's; else the level's entry; −1 where the list has none of them. <paramref name="hidden"/> says that a
    /// chosen profile is neither listed nor a level's (not offered, or no mod defines it): the seat shows its level.
    /// </summary>
    public static int EntryOf(IReadOnlyList<AiDifficulty> list, Registry? registry, int level, string? profile, out bool hidden)
    {
        hidden = false;
        if (profile is { Length: > 0 })
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Profile == profile) return i;
            if (registry is not null)
                foreach (var l in AiLevels.Of(registry))
                    if (l.Profile.Key == profile && LevelEntry(list, l.Level) is >= 0 and var at) return at;
            hidden = true;
        }
        return LevelEntry(list, level);
    }

    /// <summary>
    /// The entry of a seat as a set-up holds it (<see cref="EntryOf(IReadOnlyList{AiDifficulty}, Registry?, int, string?, out bool)"/>).
    /// </summary>
    public static int EntryOf(IReadOnlyList<AiDifficulty> list, Registry? registry, int level, string? profile) =>
        EntryOf(list, registry, level, profile, out _);

    /// <summary>
    /// A seat's level and chosen profile once it chooses <paramref name="entry"/>, from the level it had.
    /// </summary>
    public static (int Level, string? Profile) Choose(AiDifficulty entry, int level) =>
        (entry.Level ?? level, entry.IsLevel ? null : entry.Profile);

    /// <summary>
    /// A free game's slot once it chooses <paramref name="entry"/>: its level, and its value of <see cref="Setting"/> set or taken away.
    /// </summary>
    public static MatchSlot Apply(MatchSlot slot, AiDifficulty entry)
    {
        var (level, profile) = Choose(entry, slot.AiLevel);
        return slot.WithValue(Setting, profile) with { AiLevel = level };
    }

    /// <summary>
    /// The level a seat that becomes a computer starts with: <paramref name="level"/> where the set-ups offer it (a map's computer
    /// level of the slot), else the lowest offered (<see cref="AiLevels.ProfileId"/> plays that one for a level it does not know);
    /// <paramref name="level"/> itself where none is offered.
    /// </summary>
    public static int StartLevel(IReadOnlyList<AiDifficulty> list, int level) =>
        LevelEntry(list, level) >= 0 ? level : list.FirstOrDefault(d => d.IsLevel)?.Level ?? level;

    /// <summary>
    /// The host's check of a computer seat's level in a room (<c>NetSessionOptions.AcceptAiLevel</c>), as the seats' check refuses
    /// a team or a start position the room lacks: a level the set-ups offer.
    /// </summary>
    public static Func<int, bool> LevelCheck(Registry registry)
    {
        var list = Of(registry);
        return level => LevelEntry(list, level) >= 0;
    }

    /// <summary>
    /// The host's check of a computer seat's value in a room (<c>NetSessionOptions.AcceptComputerValue</c>): the chosen profile
    /// (<see cref="Setting"/>) empty, one the difficulty list offers or a level's; a profile not offered (the campaign's) or one no
    /// mod defines is refused. A value of another setting is not this check's.
    /// </summary>
    public static Func<string, string, bool> ProfileCheck(Registry registry)
    {
        var list = Of(registry);
        return (name, value) => name != Setting || value.Length == 0 || EntryOf(list, registry, 0, value, out bool hidden) >= 0 && !hidden;
    }

    static int LevelEntry(IReadOnlyList<AiDifficulty> list, int level)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].IsLevel && list[i].Level == level) return i;
        return -1;
    }
}
