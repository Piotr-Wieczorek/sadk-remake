namespace Core.Game.Logic;

/// <summary>
/// The original's <c>qsort</c>: the Visual Studio 2005 release CRT's <c>_qsort</c> S 006f7130 with its <c>shortsort</c>
/// S 006f70a0, ported step by step so that entries which compare equal end in the original's order (the sort is not
/// stable, but it is deterministic: the same input order and comparator give the same output).
/// <para>
/// A partition of more than 8 elements takes the median of three (first, middle at <c>size / 2</c>, last; swapped into order
/// by three compares), then a Hoare partition whose scans skip elements equal to the pivot (the left scan stops only at an
/// element greater than it, the right scan only at one not greater), and after the partition steps the right end back over
/// the elements equal to the pivot. The smaller side is sorted next and the larger one pushed on an explicit stack (30
/// entries). A partition of 8 elements or fewer goes to <c>shortsort</c>, a selection sort that moves the first maximum (it
/// is replaced only by an element that compares greater) to the end each round, so it reverses runs of equal elements.
/// </para>
/// </summary>
public static class CrtQsort
{
    const int Cutoff = 8;

    /// <summary>
    /// Sorts <paramref name="items"/> in place as <c>_qsort</c> S 006f7130 does with <paramref name="compare"/> as its comparator.
    /// </summary>
    public static void Sort<T>(IList<T> items, Comparison<T> compare)
    {
        int num = items.Count;
        if (num < 2) return;
        var loStack = new int[30];
        var hiStack = new int[30];
        int sp = 0;
        int lo = 0, hi = num - 1;
        while (true)
        {
            int size = hi - lo + 1;
            if (size <= Cutoff) ShortSort(items, lo, hi, compare);
            else
            {
                int mid = lo + size / 2;
                if (compare(items[lo], items[mid]) > 0) Swap(items, lo, mid);
                if (compare(items[lo], items[hi]) > 0) Swap(items, lo, hi);
                if (compare(items[mid], items[hi]) > 0) Swap(items, mid, hi);
                int loguy = lo, higuy = hi;
                while (true)
                {
                    if (mid > loguy)
                    {
                        do loguy++; while (loguy < mid && compare(items[loguy], items[mid]) <= 0);
                    }
                    if (mid <= loguy)
                    {
                        do loguy++; while (loguy <= hi && compare(items[loguy], items[mid]) <= 0);
                    }
                    do higuy--; while (higuy > mid && compare(items[higuy], items[mid]) > 0);
                    if (higuy < loguy) break;
                    Swap(items, loguy, higuy);
                    if (mid == higuy) mid = loguy;
                }
                higuy++;
                if (mid < higuy)
                {
                    do higuy--; while (higuy > mid && compare(items[higuy], items[mid]) == 0);
                }
                if (mid >= higuy)
                {
                    do higuy--; while (higuy > lo && compare(items[higuy], items[mid]) == 0);
                }
                if (higuy - lo >= hi - loguy)
                {
                    if (lo < higuy) { loStack[sp] = lo; hiStack[sp] = higuy; sp++; }
                    if (loguy < hi) { lo = loguy; continue; }
                }
                else
                {
                    if (loguy < hi) { loStack[sp] = loguy; hiStack[sp] = hi; sp++; }
                    if (lo < higuy) { hi = higuy; continue; }
                }
            }
            if (--sp < 0) return;
            lo = loStack[sp];
            hi = hiStack[sp];
        }
    }

    // shortsort S 006f70a0: the first maximum of lo..hi swapped to hi, then hi one lower, while hi > lo
    static void ShortSort<T>(IList<T> items, int lo, int hi, Comparison<T> compare)
    {
        while (hi > lo)
        {
            int max = lo;
            for (int p = lo + 1; p <= hi; p++)
                if (compare(items[p], items[max]) > 0) max = p;
            if (max != hi) Swap(items, max, hi);
            hi--;
        }
    }

    static void Swap<T>(IList<T> items, int a, int b) => (items[a], items[b]) = (items[b], items[a]);
}
