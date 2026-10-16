using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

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
    /// The copy of a player's list.
    /// </summary>
    public static PriorityCopy Of(GoodPriorities p) => new(p.Entries.Select(e => new GoodRank(e.Good, e.Rank)));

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
    public bool SameAs(GoodPriorities p) =>
        p.Entries.Count == entries.Count && p.Entries.Select(e => new GoodRank(e.Good, e.Rank)).SequenceEqual(entries);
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
    public static IReadOnlyList<ArrangementGroup> Groups(GoodArrangement arrangement, Registry registry) =>
        arrangement.Groups.Where(g => Unlocked(g, registry).Count() > 1).Take(GroupButtons).ToList();

    /// <summary>
    /// <c>HandleWaregroupClick</c> S 00641570: a group's unlocked entries in entry order with their index in the group (the
    /// slider's user value, the entry index <c>0x2001F</c> sends), at most <see cref="EntryPairs"/>.
    /// </summary>
    public static IEnumerable<(int Index, ArrangementEntry Entry, BuildingDef? Building)> Unlocked(ArrangementGroup group, Registry registry)
    {
        int shown = 0;
        for (int i = 0; i < group.Entries.Count && shown < EntryPairs; i++)
        {
            var e = group.Entries[i];
            var building = registry.TryGetByOriginalId(BaseKinds.Building, e.BuildingType, out var entry) ? entry.Definition as BuildingDef : null;
            if (building?.Production.ArrangementLocked == true) continue;
            shown++;
            yield return (i, e, building);
        }
    }

    /// <summary>
    /// <c>GoodArrangementPanel::OnSliderValueChanged</c> S 006412f0: <c>0x2001F</c> with the selected group's good id, the
    /// slider's entry index and the value.
    /// </summary>
    public static IGameCommand Weight(ArrangementGroup group, int entryIndex, float value) => new SetDistributionWeight(group.GroupId, entryIndex, value);
}
