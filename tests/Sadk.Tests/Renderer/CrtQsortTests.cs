using Core.Game.Logic;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The original's <c>_qsort</c> S 006f7130 / <c>shortsort</c> S 006f70a0 (VS2005 release CRT), as the good lists sort their
/// entries (<c>GoodList::SetEntries</c> S 00649100): sorted by the comparator, ties in the CRT's order, not the input order.
/// </summary>
public sealed class CrtQsortTests
{
    static int ByKey((int Key, int Tag) a, (int Key, int Tag) b) => a.Key.CompareTo(b.Key);

    [Fact]
    public void ShortSortReversesTwoEqualEntries()
    {
        // shortsort: the first maximum (A, replaced only by a greater element) goes to the end
        var items = new List<(int, int)> { (5, 0), (5, 1) };
        CrtQsort.Sort(items, ByKey);
        Assert.Equal(new[] { (5, 1), (5, 0) }, items);
    }

    [Fact]
    public void ShortSortOrderOfEqualRuns()
    {
        // lo..hi = A B C (equal) then D (smaller): round 1 max = A (first), swapped with D → D B C A; round 2 over D B C:
        // max = B (C is not greater), swapped with C → D C B A; round 3 over D C: max = C, already last: the run is C B A
        var items = new List<(int, int)> { (5, 0), (5, 1), (5, 2), (1, 3) };
        CrtQsort.Sort(items, ByKey);
        Assert.Equal(new[] { (1, 3), (5, 2), (5, 1), (5, 0) }, items);
    }

    [Fact]
    public void LargeInputsAreSortedAndAPermutation()
    {
        var rng = new Random(1234);
        for (int n = 0; n < 200; n++)
        {
            var items = Enumerable.Range(0, n).Select(i => (Key: rng.Next(0, 6), Tag: i)).ToList();
            var copy = items.ToList();
            CrtQsort.Sort(items, ByKey);
            for (int i = 1; i < items.Count; i++) Assert.True(items[i - 1].Key <= items[i].Key);
            Assert.Equal(copy.OrderBy(x => x.Tag), items.OrderBy(x => x.Tag));
        }
    }

    [Fact]
    public void NineEqualEntriesTakeThePartitionPath()
    {
        // nine equal entries (above the cutoff of 8): median of three swaps nothing (no compare is > 0); the left scan runs to
        // the middle and beyond the end, the right scan stops at once (not greater) at hi−1 < loguy; the right end then steps
        // back over the equal entries to lo, so only lo..lo (nothing) and loguy..hi (nothing) remain: the order is unchanged
        var items = Enumerable.Range(0, 9).Select(i => (Key: 7, Tag: i)).ToList();
        CrtQsort.Sort(items, ByKey);
        Assert.Equal(Enumerable.Range(0, 9), items.Select(x => x.Tag));
    }
}
