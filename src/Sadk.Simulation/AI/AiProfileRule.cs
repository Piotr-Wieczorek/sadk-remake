using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// What <see cref="IAiProfileRule.Profile"/> is asked: a computer slot of a new match (or a former human's slot that a load
/// turns into a computer) is about to start.
/// </summary>
/// <param name="Slot">the player's slot</param>
/// <param name="Level">the slot's computer level (<c>MatchSlot.AiLevel</c>, <see cref="AiLevels"/>)</param>
/// <param name="Tribe">the player's tribe id (−1 for none)</param>
/// <param name="MapType">the map's type (<c>MapInfo+0x1d0</c>: free game, campaign, user map, …)</param>
/// <param name="LevelProfile">the key of the profile the level plays (<see cref="AiLevels.ProfileId"/>: the original's rule,
/// S 005abb60, over the levels the profiles offer); empty when the registry has none</param>
[ModApi(Since = "0.4")]
public readonly record struct AiProfileQuery(int Slot, int Level, int Tribe, int MapType, string LevelProfile)
{
    /// <summary>
    /// The key of the profile the match set-up chose for the slot (core.game's slot setting <c>core.game.aiProfile</c>,
    /// <see cref="ComputerPlayerSystem.ChosenProfiles"/>: the free game's or a room's row); empty when it chose none, the default.
    /// </summary>
    [ModApi(Since = "0.4")]
    public string Chosen { get; init; } = "";
}

/// <summary>
/// <c>ai.profile</c>: which AI profile a computer player plays (mod-surface.md A3). The original chooses by the slot's level
/// alone (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60 step 7: level 0, 1, 2 → profile 1, 2, 3, another → 1); the remake's
/// profiles offer their levels as data (<see cref="AiLevels"/>), and the base game's rule (<see cref="CoreGameAiProfile"/>) plays
/// the level's profile. The answer is a profile's key; a key the registry has no profile of plays the level's, with a
/// warning of the world's build. Asked once per computer player as it starts; a pure function of its query. A map script that
/// enables a computer player names its profile itself (<c>logic.ai_enable</c>) and is not asked.
/// <para>
/// The base game's rule plays the profile the set-up chose for the slot (<see cref="AiProfileQuery.Chosen"/>, core.game's slot
/// setting <c>core.game.aiProfile</c>), else the level's. A mod's layer decides by the query, or by a slot setting of its own
/// (docs/remake/mods.md §6.2, the slot scope: the set-up's value per slot, carried to a room's guests, in the identity and the
/// checksum where it is not the default):
/// </para>
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class PharaohsBuild(IAiProfileRule below) : AiProfileLayer(below)
/// {
///     [SlotSetting("builders", Default = false, ComputerOnly = true, Description = "Egyptian computers build first")]
///     public IReadOnlyList<bool> Builders { get; set; } = Array.Empty<bool>();
///
///     // what the set-up chose stays; else an Egyptian computer of a slot with the switch on plays the mod's profile
///     public override string Profile(in AiProfileQuery q) =>
///         q.Chosen.Length == 0 && Builders[q.Slot] && q.Tribe == EgyptianTribe ? "pharaohs.builder" : base.Profile(q);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("ai.profile")]
public interface IAiProfileRule
{
    /// <summary>
    /// The key of the profile the computer player plays.
    /// </summary>
    string Profile(in AiProfileQuery q);
}

/// <summary>
/// core.game's <c>ai.profile</c> (<see cref="IAiProfileRule"/>): the profile the set-up chose for the slot
/// (<see cref="AiProfileQuery.Chosen"/>), else the level's (S 005abb60). The choice is a remake addition: the original plays the
/// level's always.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAiProfile : IAiProfileRule
{
    /// <summary>
    /// The chosen profile, else the level's.
    /// </summary>
    public virtual string Profile(in AiProfileQuery q) => q.Chosen is { Length: > 0 } chosen ? chosen : q.LevelProfile;
}

public sealed partial class ComputerPlayerSystem
{
    /// <summary>
    /// <c>core.game.aiProfile</c>: the AI profile the match set-up chose for each slot, by slot index, as the key of an
    /// <c>aiProfile</c> entry; empty, the default: none, the slot's level chooses (<see cref="ProfileFor"/>, <see cref="CoreGameAiProfile"/>).
    /// The set-ups set it with a computer seat's difficulty (core.game's <c>AiDifficulties</c>; unlisted, so it stands in no slot
    /// column): a level clears it, a profile that is no level and that the data offers (<see cref="AiProfileDef.Offered"/>, titled
    /// by <see cref="AiProfileDef.Title"/>) sets it. A room carries the values to its guests, a save and a log keep them with the
    /// set-up, and a world plays a stored value as it is, an unoffered profile too (a replay plays as recorded). A remake
    /// addition (mod-surface.md A3): the original plays the level's profile always (S 005abb60).
    /// </summary>
    [ModApi(Since = "0.4")]
    [SlotSetting("aiProfile", Default = "", Entries = BaseKinds.AiProfile, ComputerOnly = true, Unlisted = true, Description = "AI profile")]
    public IReadOnlyList<string> ChosenProfiles { get; set; } = Array.Empty<string>();

    /// <summary>
    /// The id of the AI profile the computer player of <paramref name="slot"/> plays at <paramref name="level"/>: the profile the
    /// set-up chose for the slot (<see cref="ChosenProfiles"/>), else the level's (<see cref="AiLevels.ProfileId"/>, S 005abb60), or
    /// while a mod layers <c>ai.profile</c> (<see cref="IAiProfileRule"/>) its answer, resolved by its key; a key no profile has
    /// plays the level's profile, and <paramref name="warn"/> hears of it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public int ProfileFor(int slot, int level, Action<string>? warn = null)
    {
        var registry = World.Registry;
        int byLevel = registry is null ? 1 : AiLevels.ProfileId(registry, level);
        string chosen = (uint)slot < (uint)ChosenProfiles.Count ? ChosenProfiles[slot] : "";
        var rule = World.Rules.Slot<IAiProfileRule>();
        if (rule.IsBase && chosen.Length == 0 || registry is null || !registry.TryGetKind(BaseKinds.AiProfile, out _)) return byLevel;
        string levelKey = registry.TryGetById(BaseKinds.AiProfile, byLevel, out var levelEntry) ? levelEntry.Key : "";
        int tribe = PlayerTable.IsSlot(slot) && Players[slot].Tribe is { } t ? t.Id : -1;
        string key = rule.Top.Profile(new AiProfileQuery(slot, level, tribe, Map.Info.MapType, levelKey) { Chosen = chosen });
        if (key == levelKey) return byLevel;
        if (registry.TryGet(BaseKinds.AiProfile, key, out var entry) && entry.Definition is AiProfileDef) return entry.Id;
        warn?.Invoke($"the computer player of slot {slot} was to play the AI profile '{key}', which no mod defines: it plays its level's ({levelKey})");
        return byLevel;
    }
}
