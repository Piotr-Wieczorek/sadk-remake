using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Intents;

namespace Sadk.Presentation.Campaign;

/// <summary>
/// A map of a campaign (<c>nMenu::Map</c>, 0x78 bytes, S 005e3370; app-shell.md §2.5).
/// </summary>
/// <param name="Name"><c>+0x10</c> <c>name</c>: the key of the map's state in the profile and the text key of its title</param>
/// <param name="Description"><c>+0x3c</c> <c>desc</c>: the text key of its description</param>
/// <param name="FileName"><c>+0x58</c> <c>filename</c>: the map's file without extension</param>
/// <param name="Kind"><c>+0x74</c> <c>type</c>: 0 for exactly <c>map</c>, 1 for any other value, −1 without the attribute</param>
/// <param name="Prerequisites"><c>+0x2c</c> <c>prerequisite0</c>, <c>prerequisite1</c>, … (read until one is missing): the maps
/// that must be completed first</param>
[ModApi]
public sealed record CampaignMap(string Name, string Description, string FileName, int Kind, IReadOnlyList<string> Prerequisites)
{
    /// <summary>
    /// The map type a start gives it (<c>StartCampaignMap</c> S 005df2c0): 0x65 (a prepared <c>.a2m</c> scenario) for kind 1, 1
    /// (a plain <c>.s2m</c>) for any other kind.
    /// </summary>
    public int MapType => Kind == 1 ? 0x65 : 1;

    /// <summary>
    /// <c>Map::ArePrerequisitesCompleted</c> S 005decf0: the map can be chosen.
    /// </summary>
    public bool IsUnlocked(UserMapStates states) => states.AreCompleted(Prerequisites);
}

/// <summary>
/// A campaign (<c>nMenu::CampaignData</c>, 0x3c bytes, S 005e42a0): its <c>name</c> (<c>+0x04</c>) and its maps (<c>+0x2c</c>).
/// </summary>
[ModApi]
public sealed record CampaignData(string Name, IReadOnlyList<CampaignMap> Maps);

/// <summary>
/// The campaign table <c>game/ui/layout/campaigns.xml</c> (<c>nMenu::Campaigns</c>, S 005e4de0 / S 005e52a0; app-shell.md §2.5):
/// <c>&lt;Campaign name&gt;</c> elements with <c>&lt;Map name desc filename type prerequisite&lt;n&gt;&gt;</c> children. Element
/// names are compared without regard to case; unknown children are skipped. A mod adds a campaign by adding a
/// <c>&lt;Campaign&gt;</c> to the merged document (the data stage).
/// </summary>
[ModApi]
public sealed class CampaignTable
{
    /// <summary>
    /// The table's file in the virtual file system.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/campaigns.xml";

    /// <summary>
    /// The campaigns in the file's order.
    /// </summary>
    public IReadOnlyList<CampaignData> Campaigns { get; }

    CampaignTable(IReadOnlyList<CampaignData> campaigns) => Campaigns = campaigns;

    /// <summary>
    /// Reads the table (an empty one for a missing document).
    /// </summary>
    public static CampaignTable Read(XDocument? doc)
    {
        static bool Is(XElement e, string name) => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase);
        var campaigns = new List<CampaignData>();
        foreach (var c in doc?.Root?.Elements().Where(e => Is(e, "Campaign")) ?? Enumerable.Empty<XElement>())
        {
            var maps = new List<CampaignMap>();
            foreach (var m in c.Elements().Where(e => Is(e, "Map")))
            {
                var prerequisites = new List<string>();
                for (int i = 0; (string?)m.Attribute($"prerequisite{i}") is { } p; i++) prerequisites.Add(p);
                // +0x74: −1 without the attribute (S 005e03a0), 0 for exactly "map" (case-sensitive), 1 otherwise
                int kind = (string?)m.Attribute("type") switch { null => -1, "map" => 0, _ => 1 };
                maps.Add(new CampaignMap((string?)m.Attribute("name") ?? "", (string?)m.Attribute("desc") ?? "",
                    (string?)m.Attribute("filename") ?? "", kind, prerequisites));
            }
            campaigns.Add(new CampaignData((string?)c.Attribute("name") ?? "", maps));
        }
        return new CampaignTable(campaigns);
    }

    /// <summary>
    /// <c>FindCampaignByName</c>: the campaign of that name (the main menu's <c>campaignName</c>), or null.
    /// </summary>
    public CampaignData? Find(string? name) => name is null ? null : Campaigns.FirstOrDefault(c => c.Name == name);
}

/// <summary>
/// What the campaign panel shows of one mission tile (<c>RefreshCampaignTiles</c> S 005df440).
/// </summary>
/// <param name="Unlocked">enabled with white texts; else disabled with both texts (0.5, 0.5, 0.5, 1)</param>
/// <param name="Badge">the <c>PicPlayed&lt;n&gt;</c> shown (the highest difficulty the map was won with), −1 for none</param>
[ModApi]
public readonly record struct CampaignTile(bool Unlocked, int Badge);

/// <summary>
/// The campaign panel's rules without the widgets (frontend-screens.md §3.3, app-shell.md §3.8).
/// </summary>
[ModApi]
public static class CampaignRules
{
    /// <summary>
    /// The number of tiles the panel can start (the keys 0x0b..0x15 of <c>HandleButtonClicks</c> S 005e27c0).
    /// </summary>
    public const int MaxTiles = 11;

    /// <summary>
    /// The difficulty a start gets when no difficulty button is marked (S 005e27c0).
    /// </summary>
    public const int UnmarkedDifficulty = 2;

    /// <summary>
    /// <c>RefreshCampaignTiles</c> S 005df440 for one map: unlocked when its prerequisites are completed; an unlocked tile whose own
    /// record is completed shows the badge of the record's difficulty (not range-checked in the original: a value outside
    /// 0..3 shows nothing here). A locked tile shows none.
    /// </summary>
    public static CampaignTile Tile(CampaignMap map, UserMapStates states)
    {
        if (!map.IsUnlocked(states)) return new CampaignTile(false, -1);
        return new CampaignTile(true, states.Get(map.Name) is { Completed: true } s ? s.Difficulty : -1);
    }

    /// <summary>
    /// S 005df440's end: the fourth difficulty (<c>DiffButton3</c>) is shown once the campaign's last map has a completed record.
    /// </summary>
    public static bool FourthDifficultyShown(CampaignData campaign, UserMapStates states) =>
        campaign.Maps.Count > 0 && states.IsCompleted(campaign.Maps[^1].Name);

    /// <summary>
    /// The difficulty a tile's click starts with (S 005e27c0): the highest <c>n</c> whose <c>DiffButton&lt;n&gt;</c> is marked, 2 when
    /// none is.
    /// </summary>
    public static int MarkedDifficulty(IReadOnlyList<bool> marked)
    {
        for (int i = marked.Count - 1; i >= 0; i--)
            if (marked[i]) return i;
        return UnmarkedDifficulty;
    }

    /// <summary>
    /// The text key of a tile's hover headline (<c>UpdateCampaignMapHover</c> S 005e2d30): <c>!MISSION &lt;index+1&gt;</c>.
    /// </summary>
    public static string Headline(int index) => $"!MISSION {index + 1}";

    /// <summary>
    /// <c>StartCampaignMap</c> S 005df2c0 as the remake starts a match: a new game on the map's file with the difficulty
    /// (the descriptor's <c>+0x20</c>, which becomes every player's <c>+0xec</c>: core.game's <c>resources</c>), the players
    /// from the map (a campaign map ignores the free game's slots), the loading screen, and <paramref name="back"/> as the way
    /// out. [TODO] S 005df2c0: map type 0x65 (a <c>.a2m</c> scenario, kind 1) has no start path in the remake; the install
    /// ships none.
    /// </summary>
    public static Intent StartIntent(CampaignMap map, int difficulty, string back) =>
        Intent.Of("core.game.match", ("map", map.FileName), ("resources", difficulty), ("loading", true), ("back", back));
}
