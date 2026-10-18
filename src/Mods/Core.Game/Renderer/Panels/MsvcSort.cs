namespace Core.Game.Rendering.Panels;

/// <summary>
/// <c>std::sort</c> as the original's runtime (MSVC 2005) does it, so that elements that compare equal end in the same order
/// as in the original. Ported from the instantiation of the quest log (<c>_Sort</c> S 005e9bc0, <c>_Unguarded_partition</c>
/// S 005e97f0, <c>_Median</c> S 005e9630, <c>_Med3</c> S 005e94b0, <c>_Insertion_sort</c> S 005e9710, <c>_Make_heap</c>
/// S 005e96c0, <c>_Sort_heap</c> S 005e9b70): while more than 32 elements are left and the division budget (<c>ideal</c>,
/// starting at the count, then <c>ideal/2 + ideal/4</c> per round) lasts, a partition around the median of three (Tukey's
/// ninther above 40), recursing into the smaller side; a heap sort when the budget runs out; an insertion sort (stable) for
/// 32 elements or fewer.
/// </summary>
public static class MsvcSort
{
    /// <summary>
    /// Sorts <paramref name="items"/> in place with the strict order <paramref name="less"/>.
    /// </summary>
    public static void Sort<T>(IList<T> items, Func<T, T, bool> less) => SortRange(items, 0, items.Count, items.Count, less);

    const int IsortMax = 32;

    static void SortRange<T>(IList<T> a, int first, int last, int ideal, Func<T, T, bool> less)
    {
        int count;
        for (; IsortMax < (count = last - first) && 0 < ideal; )
        {
            var (midFirst, midLast) = UnguardedPartition(a, first, last, less);
            ideal /= 2;
            ideal += ideal / 2;
            if (midFirst - first < last - midLast)
            {
                SortRange(a, first, midFirst, ideal, less);
                first = midLast;
            }
            else
            {
                SortRange(a, midLast, last, ideal, less);
                last = midFirst;
            }
        }
        if (IsortMax < count)
        {
            MakeHeap(a, first, last, less);
            SortHeap(a, first, last, less);
        }
        else if (1 < count) InsertionSort(a, first, last, less);
    }

    static void Swap<T>(IList<T> a, int i, int j) => (a[i], a[j]) = (a[j], a[i]);

    static void Med3<T>(IList<T> a, int first, int mid, int last, Func<T, T, bool> less)
    {
        if (less(a[mid], a[first])) Swap(a, mid, first);
        if (less(a[last], a[mid])) Swap(a, last, mid);
        if (less(a[mid], a[first])) Swap(a, mid, first);
    }

    // last is the last element itself (inclusive)
    static void Median<T>(IList<T> a, int first, int mid, int last, Func<T, T, bool> less)
    {
        if (40 < last - first)
        {
            int step = (last - first + 1) / 8;
            Med3(a, first, first + step, first + 2 * step, less);
            Med3(a, mid - step, mid, mid + step, less);
            Med3(a, last - 2 * step, last - step, last, less);
            Med3(a, first + step, mid, last - step, less);
        }
        else Med3(a, first, mid, last, less);
    }

    static (int, int) UnguardedPartition<T>(IList<T> a, int first, int last, Func<T, T, bool> less)
    {
        int mid = first + (last - first) / 2;
        Median(a, first, mid, last - 1, less);
        int pfirst = mid, plast = pfirst + 1;
        while (first < pfirst && !less(a[pfirst - 1], a[pfirst]) && !less(a[pfirst], a[pfirst - 1])) --pfirst;
        while (plast < last && !less(a[plast], a[pfirst]) && !less(a[pfirst], a[plast])) ++plast;
        int gfirst = plast, glast = pfirst;
        for (; ; )
        {
            for (; gfirst < last; ++gfirst)
                if (less(a[pfirst], a[gfirst])) { }
                else if (less(a[gfirst], a[pfirst])) break;
                else Swap(a, plast++, gfirst);
            for (; first < glast; --glast)
                if (less(a[glast - 1], a[pfirst])) { }
                else if (less(a[pfirst], a[glast - 1])) break;
                else Swap(a, --pfirst, glast - 1);
            if (glast == first && gfirst == last) return (pfirst, plast);
            if (glast == first)
            {
                // no room at the bottom: the pivot run moves up
                if (plast != gfirst) Swap(a, pfirst, plast);
                ++plast;
                Swap(a, pfirst++, gfirst++);
            }
            else if (gfirst == last)
            {
                // no room at the top: the pivot run moves down
                if (--glast != --pfirst) Swap(a, glast, pfirst);
                Swap(a, pfirst, --plast);
            }
            else Swap(a, gfirst++, --glast);
        }
    }

    static void InsertionSort<T>(IList<T> a, int first, int last, Func<T, T, bool> less)
    {
        if (first == last) return;
        for (int next = first + 1; next != last; ++next)
        {
            var val = a[next];
            if (less(val, a[first]))
            {
                for (int i = next; i > first; i--) a[i] = a[i - 1];
                a[first] = val;
            }
            else
            {
                int hole = next;
                for (int prev = next - 1; less(val, a[prev]); prev--)
                {
                    a[hole] = a[prev];
                    hole = prev;
                }
                a[hole] = val;
            }
        }
    }

    static void MakeHeap<T>(IList<T> a, int first, int last, Func<T, T, bool> less)
    {
        int bottom = last - first;
        for (int hole = bottom / 2; 0 < hole; )
        {
            --hole;
            AdjustHeap(a, first, hole, bottom, a[first + hole], less);
        }
    }

    static void SortHeap<T>(IList<T> a, int first, int last, Func<T, T, bool> less)
    {
        for (; 1 < last - first; --last)
        {
            // _Pop_heap: the top to the end, the old end's value sifted from the top
            var val = a[last - 1];
            a[last - 1] = a[first];
            AdjustHeap(a, first, 0, last - 1 - first, val, less);
        }
    }

    static void AdjustHeap<T>(IList<T> a, int first, int hole, int bottom, T val, Func<T, T, bool> less)
    {
        int top = hole;
        int idx = 2 * hole + 2;
        for (; idx < bottom; idx = 2 * idx + 2)
        {
            if (less(a[first + idx], a[first + idx - 1])) --idx;
            a[first + hole] = a[first + idx];
            hole = idx;
        }
        if (idx == bottom)
        {
            a[first + hole] = a[first + bottom - 1];
            hole = bottom - 1;
        }
        // _Push_heap
        for (int i = (hole - 1) / 2; top < hole && less(a[first + i], val); i = (hole - 1) / 2)
        {
            a[first + hole] = a[first + i];
            hole = i;
        }
        a[first + hole] = val;
    }
}
