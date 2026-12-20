using Core.Game.Editing;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// A start position of the map a mirror makes (<see cref="MirrorStarts.List"/>), in the players' order: its cell, the player slot it was
/// before, and the copy that made it (−1: it stayed).
/// </summary>
readonly record struct MirrorStart(MapPos Cell, int From, int Copy);

/// <summary>
/// The start positions after a mirror's Apply (docs/remake/map-editor.md §3.4, Players).
/// </summary>
static class MirrorStarts
{
    /// <summary>
    /// Those on a copy's part give way, each copy puts one down where each start position of its source part lands, and the list is
    /// sorted by the players' numbers (<see cref="MirrorCopy.Numbers"/>, <see cref="MirrorRows.Kept"/>); one that would lie outside
    /// the map or on another is left out and listed.
    /// </summary>
    internal static List<MirrorStart> List(MapEditing edit, List<MapPos> starts, IReadOnlyList<MirrorCopy> copies, MirrorRows rows, MirrorReport report)
    {
        var list = new List<(int Number, int Order, MirrorStart Start)>();
        for (int i = 0; i < starts.Count; i++)
            if (!copies.Any(c => c.InTarget(starts[i])))
                list.Add((rows.Kept.TryGetValue(i, out int n) ? n : int.MaxValue, i, new MirrorStart(starts[i], i, -1)));
        for (int k = 0; k < copies.Count; k++)
        {
            var copy = copies[k];
            if (copy.Numbers is not { } numbers) continue;
            var from = Enumerable.Range(0, starts.Count).Where(i => copy.InSource(starts[i])).ToList();
            for (int j = 0; j < from.Count && j < numbers.Count; j++)
            {
                var at = copy.Forward(starts[from[j]]);
                if (!edit.Map.InMap(at) || list.Any(s => s.Start.Cell == at))
                {
                    report.LeftOut.Add(("!core.mapeditor.mirror.left.start", at));
                    continue;
                }
                list.Add((numbers[j], starts.Count + list.Count, new MirrorStart(at, from[j], k)));
            }
        }
        return list.OrderBy(s => s.Number).ThenBy(s => s.Order).Select(s => s.Start).ToList();
    }
}

/// <summary>
/// Whose a mirrored building or ship is (docs/remake/map-editor.md §3.4, §6): the player of the start position that the copy makes
/// of its player's. A player who starts outside the source part, and whose start position a copy replaces, has the copy's counterpart
/// there: with two players, what player 2 has in player 1's half is mirrored for player 1. Without start positions copied everybody
/// keeps their own.
/// </summary>
/// <param name="starts">the start positions after the Apply, or null when the mirror does not touch them</param>
/// <param name="copies">how many copies there are</param>
sealed class MirrorOwners(IReadOnlyList<MirrorStart>? starts, int copies)
{
    readonly Dictionary<int, int> kept = Map(starts, -1);
    readonly List<Dictionary<int, int>> made = Enumerable.Range(0, copies).Select(k => Map(starts, k)).ToList();

    // the slot of each start position before → its slot after
    static Dictionary<int, int> Map(IReadOnlyList<MirrorStart>? starts, int copy)
    {
        var map = new Dictionary<int, int>();
        for (int i = 0; i < (starts?.Count ?? 0); i++)
            if (starts![i].Copy == copy) map[starts[i].From] = i;
        return map;
    }

    int Kept(int slot) => kept.GetValueOrDefault(slot, slot);

    /// <summary>
    /// The player slot after the Apply of a copy's object whose original is a slot's.
    /// </summary>
    internal int Of(int copy, int slot)
    {
        if (made[copy].TryGetValue(slot, out int to)) return to;
        int own = Kept(slot);
        foreach (var (from, at) in made[copy])
            if (at == own) return Kept(from);
        return own;
    }

    /// <summary>
    /// The buildings and ships that stay, given to the slots their players' start positions have now, where the players' numbers were
    /// changed with the mirror. One whose new player's tribe has no such building is taken away and listed.
    /// </summary>
    internal int HandOver(MapEditing edit, MirrorReport report)
    {
        int done = 0;
        var buildings = edit.Buildings.Where(b => b.Type is not null && Kept(b.Owner) != b.Owner).Select(b => (b.Id, b.Type!, b.Owner, b.Cell)).ToList();
        var ships = edit.Ships.Where(s => Kept(s.Owner) != s.Owner).Select(s => (s.Id, s.Owner, s.Cell)).ToList();
        foreach (var (id, _, _, _) in buildings) edit.Remove(id);
        foreach (var (id, _, _) in ships) edit.Remove(id);
        foreach (var (_, type, owner, cell) in buildings)
            if (edit.TribeOf(Kept(owner)) is { } tribe && MapEditing.BuildingTypeFor(tribe, type, edit.Map.PlacementClasses) is { } own)
            {
                edit.PutBuilding(own, Kept(owner), cell);
                done++;
            }
            else report.LeftOut.Add(("!core.mapeditor.placed.left.tribe", cell));
        foreach (var (_, owner, cell) in ships)
            if (edit.AddShip(Kept(owner), cell).IsValid) done++;
        return done;
    }
}
