using Sadk.Engine;
using Core.Game.ReadModel.Queries;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// The settings panel's local copy of the transport priority list (<c>nMenu::IngameSettingsPanel</c>'s
/// <c>NPlayer::GoodPriorities goodPriorities</c>, hud-panels.md §2.4, §3.3): the slots show it, a drag edits it, and only the
/// confirm sends it (<c>0x20021</c>, the whole list).
/// </summary>
public sealed class PriorityCopy
{
    readonly List<GoodRank> entries;

    public PriorityCopy(IEnumerable<GoodRank> from) => entries = from.ToList();

    /// <summary>
    /// The copy of a player's list (<see cref="IPlayerSettingsView.PrioritiesOf"/>).
    /// </summary>
    public static PriorityCopy Of(IReadOnlyList<(int Good, int Rank)> list) => new(list.Select(e => new GoodRank(e.Good, e.Rank)));

    public IReadOnlyList<GoodRank> Entries => entries;

    /// <summary>
    /// <c>GoodPriorities::GetGoodAtRank</c> S 005c2690: the first entry's good whose rank is <paramref name="rank"/>, −1 when none.
    /// </summary>
    public int GoodAtRank(int rank)
    {
        foreach (var e in entries)
            if (e.Rank == rank) return e.Good;
        return -1;
    }

    /// <summary>
    /// <c>GoodPriorities::MoveRank</c> S 005c27c0: the entry of rank <paramref name="from"/> takes <paramref name="to"/>; every
    /// other entry whose rank lies between the two (inclusive) moves one towards <paramref name="from"/>: down when moving
    /// down the list (<c>from &lt; to</c>), up otherwise.
    /// </summary>
    public void MoveRank(int from, int to)
    {
        int lo = Math.Min(from, to), hi = Math.Max(from, to);
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e.Rank == from) entries[i] = e with { Rank = to };
            else if (e.Rank >= lo && e.Rank <= hi) entries[i] = e with { Rank = from < to ? e.Rank - 1 : e.Rank + 1 };
        }
    }

    /// <summary>
    /// Same entries in the same order as a player's list.
    /// </summary>
    public bool SameAs(IReadOnlyList<(int Good, int Rank)> list) =>
        list.Count == entries.Count && list.Select(e => new GoodRank(e.Good, e.Rank)).SequenceEqual(entries);
}

/// <summary>
/// What the settings panel sends and shows (ingame-ui.md §3.8.2, hud-panels.md §3.3): the confirm's commands in the original's
/// order, the distribution groups and entries the goods distribution tab offers.
/// </summary>
public static class SettingsRules
{
    /// <summary>
    /// The number of priority slots (<c>goodprioslot0..18</c>; the panel's <c>goodPrioSlots[19]</c>).
    /// </summary>
    public static int PrioritySlots => 19;

    /// <summary>
    /// The number of group buttons (<c>waregroup0..9</c>) and of building and slider pairs (<c>building0..5</c>) the
    /// distribution panel has (<c>GoodArrangementPanel</c> S 006410e0).
    /// </summary>
    public static int GroupButtons => 10;
    public static int EntryPairs => 6;

    /// <summary>
    /// <c>btConfirm</c> (<c>IngameSettingsPanel</c> S 00620970): the values of <c>sliderNear</c>, <c>sliderMedium</c> and
    /// <c>sliderFar</c> (<c>0x20013</c>, <c>0x20014</c>, <c>0x20015</c>), the whole priority copy (<c>0x20021</c>) and
    /// <c>sliderDefense</c> (<c>0x20011</c>), in this order, changed or not.
    /// </summary>
    public static IReadOnlyList<IGameCommand> Confirm(float near, float medium, float far, PriorityCopy priorities, float defense) => new IGameCommand[]
    {
        new SetNearAllocationFactor(near), new SetMediumAllocationFactor(medium), new SetFarAllocationFactor(far),
        new SetTransportPriorities(priorities.Entries.ToArray()), new SetDefenseFactor(defense),
    };

    /// <summary>
    /// <c>GoodArrangementPanel</c> S 006410e0: the player's groups, in group order, with more than one unlocked entry
    /// (<c>CountUnlockedEntries</c>: the entry's building type does not have <c>arrangementLocked</c>), at most
    /// <see cref="GroupButtons"/>.
    /// </summary>
    [ReadsWorld]
    public static IReadOnlyList<IArrangementGroupView> Groups(IReadOnlyList<IArrangementGroupView> arrangement, Registry registry) =>
        arrangement.Where(g => Unlocked(g, registry).Count() > 1).Take(GroupButtons).ToList();

    /// <summary>
    /// <c>HandleWaregroupClick</c> S 00641570: a group's unlocked entries in entry order with their index in the group (the
    /// slider's user value, the entry index <c>0x2001F</c> sends), at most <see cref="EntryPairs"/>.
    /// </summary>
    [ReadsWorld]
    public static IEnumerable<(int Index, IArrangementEntryView Entry, BuildingDef? Building)> Unlocked(IArrangementGroupView group, Registry registry)
    {
        int shown = 0;
        for (int i = 0; i < group.Entries.Count && shown < EntryPairs; i++)
        {
            var e = group.Entries[i];
            var building = registry.TryGetById(BaseKinds.Building, e.BuildingType, out var entry) ? entry.Definition as BuildingDef : null;
            if (building?.Production.ArrangementLocked == true) continue;
            shown++;
            yield return (i, e, building);
        }
    }

    /// <summary>
    /// <c>GetSelectedGoodId</c> of the marked group button: none when no button is marked (the original's −1), 0 for a hidden
    /// button (its good id). The remake's good ids are hashes of either sign, so "none" is kept out of their range.
    /// </summary>
    [ReadsWorld]
    public static int? SelectedGood(IReadOnlyList<IArrangementGroupView> groups, int marked) =>
        marked < 0 ? null : marked < groups.Count ? groups[marked].GroupId : 0;

    /// <summary>
    /// The player's first group of a good, the search of <c>ShowGoodDistribution</c> S 006413c0 and
    /// <c>OnSliderValueChanged</c> S 006412f0 over all its groups; none for no good.
    /// </summary>
    [ReadsWorld]
    public static IArrangementGroupView? GroupOf(IReadOnlyList<IArrangementGroupView> arrangement, int? good) =>
        good is { } id ? arrangement.FirstOrDefault(g => g.GroupId == id) : null;

    /// <summary>
    /// <c>GoodArrangementPanel::OnSliderValueChanged</c> S 006412f0: <c>0x2001F</c> with the selected group's good id, the
    /// slider's entry index and the value.
    /// </summary>
    [ReadsWorld]
    public static IGameCommand Weight(IArrangementGroupView group, int entryIndex, float value) => new SetDistributionWeight(group.GroupId, entryIndex, value);

    /// <summary>
    /// <see cref="Weight(IArrangementGroupView, int, float)"/> for a group of the panel's own copy.
    /// </summary>
    public static IGameCommand Weight(ArrangementGroup group, int entryIndex, float value) => new SetDistributionWeight(group.GroupId, entryIndex, value);

    /// <summary>
    /// <see cref="Groups(IReadOnlyList{IArrangementGroupView}, Registry)"/> of the arrangement as the panel was answered it.
    /// </summary>
    public static IReadOnlyList<ArrangementGroup> Groups(IReadOnlyList<ArrangementGroup> arrangement, Registry registry) =>
        arrangement.Where(g => Unlocked(g, registry).Count() > 1).Take(GroupButtons).ToList();

    /// <summary>
    /// <see cref="Unlocked(IArrangementGroupView, Registry)"/> of a group as the panel was answered it.
    /// </summary>
    public static IEnumerable<(int Index, ArrangementEntry Entry, BuildingDef? Building)> Unlocked(ArrangementGroup group, Registry registry)
    {
        int shown = 0;
        for (int i = 0; i < group.Entries.Length && shown < EntryPairs; i++)
        {
            var e = group.Entries[i];
            var building = registry.TryGetById(BaseKinds.Building, e.BuildingType, out var entry) ? entry.Definition as BuildingDef : null;
            if (building?.Production.ArrangementLocked == true) continue;
            shown++;
            yield return (i, e, building);
        }
    }

    /// <summary>
    /// <see cref="SelectedGood(IReadOnlyList{IArrangementGroupView}, int)"/> of the groups as the panel was answered them.
    /// </summary>
    public static int? SelectedGood(IReadOnlyList<ArrangementGroup> groups, int marked) =>
        marked < 0 ? null : marked < groups.Count ? groups[marked].GroupId : 0;

    /// <summary>
    /// <see cref="GroupOf(IReadOnlyList{IArrangementGroupView}, int?)"/> of the arrangement as the panel was answered it.
    /// </summary>
    public static ArrangementGroup? GroupOf(IReadOnlyList<ArrangementGroup> arrangement, int? good) =>
        good is { } id ? arrangement.FirstOrDefault(g => g.GroupId == id) : null;
}

/// <summary>
/// One entry of a goods-distribution group as the settings panel was answered it (<see cref="IArrangementEntryView"/>): plain
/// values.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct ArrangementEntry(int BuildingType, float Weight);

/// <summary>
/// A goods-distribution group as the settings panel was answered it (<see cref="IArrangementGroupView"/>): its good's id and
/// its entries in entry order. The panel writes a weight the player sets into its entry, so the group shown again shows it.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record ArrangementGroup(int GroupId, ArrangementEntry[] Entries);

/// <summary>
/// What the settings panel loads when it opens (<see cref="PlayerSettingsQuestion"/>): the local player's military factors,
/// transport priorities and goods distribution. <see cref="Known"/> is false while the player table has no such player.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record PlayerSettingsShown(bool Known, float Near, float Medium, float Far, float Defense,
    IReadOnlyList<(int Good, int Rank)> Priorities, IReadOnlyList<ArrangementGroup> Arrangement);

/// <summary>
/// The settings panel's question, asked once when it opens (sim-boundary.md §4.4; <c>OnXmlLoaded</c> S 00621480 reads the same
/// values when the original makes the panel).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record PlayerSettingsQuestion(int Local) : IWorldQuery<PlayerSettingsShown>
{
    /// <inheritdoc/>
    public PlayerSettingsShown Answer(IWorldView live)
    {
        if (!PlayerTable.IsSlot(Local) || live.View<IPlayersView>() is not { } players)
            return new PlayerSettingsShown(false, 0, 0, 0, 0, Array.Empty<(int, int)>(), Array.Empty<ArrangementGroup>());
        var military = players.PlayerOf(Local).Military;
        var settings = live.View<IPlayerSettingsView>();
        return new PlayerSettingsShown(true, military.NearFactor, military.MediumFactor, military.FarFactor, military.DefenseFactor,
            settings?.PrioritiesOf(Local).ToArray() ?? Array.Empty<(int, int)>(),
            settings?.ArrangementOf(Local).Select(g => new ArrangementGroup(g.GroupId, g.Entries.Select(e => new ArrangementEntry(e.BuildingType, e.Weight)).ToArray())).ToArray()
                ?? Array.Empty<ArrangementGroup>());
    }
}

/// <summary>
/// The diplomacy view of the settings panel's military tab (<c>nMenu::MilitaryPanel</c>, the rows <c>player0..5</c> of
/// <c>contPlayers</c>; ingame-ui.md §3.8.2): which slot a row shows, its name, its relation and the relation's text and colour
/// (<c>MilitaryPanel::UpdatePlayerRow</c> S 00641ab0, run for the six rows every frame by <c>MilitaryPanel::Update</c>
/// S 00641a60).
/// </summary>
public static class DiplomacyRules
{
    /// <summary>
    /// The rows: row <c>i</c> shows the player slot <c>i</c> (<c>MilitaryPanel::LoadFromXml</c> S 00641d00 binds
    /// <c>player0..5</c>; there is no paging).
    /// </summary>
    public static int Rows => 6;

    /// <summary>
    /// The relation texts (literals of S 00641ab0, translated; the layout's <c>textFriendly</c> and <c>textInWar</c>, which
    /// <c>OnXmlLoaded</c> S 00621480 reads, are never shown).
    /// </summary>
    public const string FriendlyText = "!FRIENDLY", EnemyText = "!ENEMY";

    /// <summary>
    /// The relation colours (S 00641ab0 <c>SetColorBytes</c>: friendly 0, 255, 138; enemy 255, 144, 0; the alpha kept).
    /// </summary>
    public static Color FriendlyColour => Color.Color8(0, 255, 138);
    public static Color EnemyColour => Color.Color8(255, 144, 0);

    /// <summary>
    /// The map types whose player names are text keys (<c>Player_GetDisplayName</c> S 00645da0: 1 and 0x65).
    /// </summary>
    public static bool NamesAreKeys(int mapType) => mapType is 1 or 0x65;

    /// <summary>
    /// The map type the player lists, names and avatars ask (<c>MapInfo+0x1d0</c>, <see cref="IMapInfoView.MapType"/>): the type
    /// the match was started as, also after a load (whose setup says <see cref="MapTypes.Save"/>).
    /// </summary>
    [ReadsWorld]
    public static int MapType(IWorldView world) => world.View<IMapInfoView>()?.MapType ?? world.Setup.MapType;

    /// <summary>
    /// <c>Player::IsShownInPlayerLists</c> S 005be7a0: false only for a player without a name on a map of type 1.
    /// </summary>
    [ReadsWorld]
    public static bool IsShownInPlayerLists(IPlayerView p, int mapType) => !(mapType == 1 && p.Name.Length == 0);

    /// <summary>
    /// Whether the row of <paramref name="p"/> shows the player (S 00641ab0): active, shown in player lists, a kind, and
    /// spotted by the viewing player <paramref name="local"/>; otherwise only <c>lbEmpty</c>.
    /// </summary>
    [ReadsWorld]
    public static bool Shows(IPlayerView p, IPlayerView local, int mapType) =>
        p.Active && IsShownInPlayerLists(p, mapType) && p.Kind != SlotKind.Closed && p.Index >= 0 && local.HasSpotted(p.Index);

    /// <summary>
    /// The row's relation: <c>Player::IsEnemyOf</c> S 005be280 of the shown player towards the viewing one, as the player's own
    /// answer gives it (<see cref="IPlayerView.IsEnemyOf"/>: <c>players.hostility</c>, the original's team formula in the base
    /// game: another index and another team, or no team); the viewer's own row is friendly.
    /// </summary>
    [ReadsWorld]
    public static bool IsEnemy(IPlayerView p, IPlayerView local) => p.Index != local.Index && p.IsEnemyOf(local.Index);

    /// <summary>
    /// <c>Player_GetDisplayName</c> S 00645da0: on a map of type 1 or 0x65 the name is a text key and is translated; offline,
    /// the viewing player's own row shows the profile name (<c>Player_GetLocalProfileName</c> S 00645ca0: the profile's name,
    /// else the lobby account's, else <c>!Player</c>; the remake has neither, so <c>!Player</c>); otherwise the name as it is.
    /// The remake keeps a computer's name as its text key where the original stored it translated (<see cref="IPlayerView.NameIsKey"/>),
    /// so such a name is translated too. Returns the text and whether it is a key to translate.
    /// </summary>
    [ReadsWorld]
    public static (string Text, bool IsKey) DisplayName(IPlayerView p, int local, int mapType, bool network)
    {
        if (NamesAreKeys(mapType)) return (p.Name, true);
        if (!network && p.Index == local) return (LocalProfileFallback, true);
        return (p.Name, p.NameIsKey);
    }

    /// <summary>
    /// <see cref="IsShownInPlayerLists(IPlayerView, int)"/> of a player's row in the roster.
    /// </summary>
    public static bool IsShownInPlayerLists(in PlayerRow p, int mapType) => !(mapType == 1 && p.Name.Length == 0);

    /// <summary>
    /// <see cref="Shows(IPlayerView, IPlayerView, int)"/> of two players' rows in the roster.
    /// </summary>
    public static bool Shows(in PlayerRow p, in PlayerRow local, int mapType) =>
        p.Active && IsShownInPlayerLists(p, mapType) && p.Kind != SlotKind.Closed && p.Index >= 0 && local.HasSpotted(p.Index);

    /// <summary>
    /// <see cref="IsEnemy(IPlayerView, IPlayerView)"/> of two players' rows in the roster: the shown row's enemies as the tick
    /// answered them (<see cref="PlayerRow.IsEnemyOf"/>).
    /// </summary>
    public static bool IsEnemy(in PlayerRow p, in PlayerRow local) => p.Index != local.Index && p.IsEnemyOf(local.Index);

    /// <summary>
    /// <see cref="DisplayName(IPlayerView, int, int, bool)"/> of a player's row in the roster.
    /// </summary>
    public static (string Text, bool IsKey) DisplayName(in PlayerRow p, int local, int mapType, bool network)
    {
        if (NamesAreKeys(mapType)) return (p.Name, true);
        if (!network && p.Index == local) return (LocalProfileFallback, true);
        return (p.Name, p.NameIsKey);
    }

    /// <summary>
    /// The last fallback of <c>Player_GetLocalProfileName</c> S 00645ca0.
    /// </summary>
    public const string LocalProfileFallback = "!Player";
}

/// <summary>
/// The UI's colour table by colour index (<c>g_PlayerColor_Blue</c> S 0087f8c8, 16 bytes an entry,
/// <c>Table_0087f8c8_GetEntryForPlayer</c> S 0060ee20 at the player's colour index), which <c>IconConfig::LoadFromXml</c>
/// S 00611320 fills from <c>iconconfig.xml &lt;PlayerColors&gt;</c>, attributes <c>blue red green yellow white black magenta
/// grey</c> in this order. The diplomacy rows' names are drawn in it.
/// </summary>
public static class UiPlayerColours
{
    static readonly char[] Blanks = [' ', '\t', '\n', '\r'];

    /// <summary>
    /// The attributes, in colour index order.
    /// </summary>
    public static IReadOnlyList<string> Attributes { get; } = new[] { "blue", "red", "green", "yellow", "white", "black", "magenta", "grey" };

    /// <summary>
    /// The table as the program image initialises it (S 0087f8c8), kept for an attribute that is missing or does not parse.
    /// </summary>
    public static IReadOnlyList<Color> ImageDefaults { get; } = new Color[]
    {
        new(0f, 0f, 1f, 1f), new(1f, 0f, 0f, 1f), new(0f, 1f, 0f, 1f), new(1f, 0.9f, 0f, 1f),
        new(1f, 1f, 1f, 1f), new(0.4f, 0.4f, 0.4f, 1f), new(1f, 0f, 1f, 1f), new(0.1f, 0.7f, 0.7f, 1f),
    };

    /// <summary>
    /// The table after <c>iconconfig.xml</c> (the image's values where it has none).
    /// </summary>
    public static Color[] Read(System.Xml.Linq.XDocument? iconConfig)
    {
        var table = ImageDefaults.ToArray();
        if (iconConfig?.Root?.Element("PlayerColors") is not { } e) return table;
        for (int i = 0; i < Attributes.Count; i++)
            if (ParseColour((string?)e.Attribute(Attributes[i])) is { } c) table[i] = c;
        return table;
    }

    /// <summary>
    /// <c>nUi_Xml_ReadColorAttr</c> S 004c1530: four numbers r g b a or three r g b (a = 1), each above 1 divided by 255; or
    /// <c>#RRGGBB</c> (a = 1) or <c>#RRGGBBAA</c> in hex pairs ÷ 255. Null when it does not parse.
    /// </summary>
    public static Color? ParseColour(string? text)
    {
        if (text is null) return null;
        var tokens = text.Split(Blanks, StringSplitOptions.RemoveEmptyEntries);
        static float Unit(float v) => v > 1f ? v / 255f : v;
        if (tokens.Length is 3 or 4)
        {
            var v = new float[4];
            v[3] = 1f;
            for (int i = 0; i < tokens.Length; i++)
            {
                if (!float.TryParse(tokens[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f)) return null;
                v[i] = Unit(f);
            }
            return new Color(v[0], v[1], v[2], v[3]);
        }
        if (tokens.Length != 1 || !tokens[0].StartsWith('#')) return null;
        var hex = tokens[0][1..];
        if (hex.Length is not (6 or 8)) return null;
        var bytes = new float[4] { 0, 0, 0, 255 };
        for (int i = 0; i < hex.Length / 2; i++)
            if (!int.TryParse(hex.AsSpan(i * 2, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var b)) return null;
            else bytes[i] = b;
        return new Color(bytes[0] / 255f, bytes[1] / 255f, bytes[2] / 255f, bytes[3] / 255f);
    }
}
