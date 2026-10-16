using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport.Kernels;

public sealed partial class NeedIndex<TNeed>
{
    /// <summary>
    /// The index as it stands, the remake's own record (the original rebuilds it on a load, <c>NeedSystem::ResolveReferences</c>
    /// S 00651dd0, which drops emptied entries and can reorder entries of equally ranked goods): players 0..7, categories
    /// 0..2: the u32 entry count, per entry the good and the u32 count of its needs with each need's i32 index
    /// (<paramref name="indexOf"/>), then the u32 length of the visiting order and each entry's i32 index in it.
    /// </summary>
    public void Save(SaveWriter w, Func<TNeed, int> indexOf)
    {
        for (int p = 0; p < PlayerCount; p++)
            for (int c = 0; c < CategoryCount; c++)
            {
                var list = entries[p, c];
                w.Count(list.Count);
                foreach (var e in list)
                {
                    w.Entry(e.Good);
                    w.Count(e.needs.Count);
                    foreach (var n in e.needs) w.Int32(indexOf(n));
                }
                w.Count(sorted[p, c].Count);
                foreach (var e in sorted[p, c]) w.Int32(list.IndexOf(e));
            }
    }

    /// <summary>
    /// The index of <see cref="Save"/> read back into an emptied index; <paramref name="needAt"/> resolves a need's index and
    /// <paramref name="entered"/> is told each need with its category.
    /// </summary>
    public void LoadFrom(SaveReader r, Func<int, TNeed> needAt, Action<TNeed, int> entered)
    {
        Clear();
        for (int p = 0; p < PlayerCount; p++)
            for (int c = 0; c < CategoryCount; c++)
            {
                var list = entries[p, c];
                int n = r.Count(8);
                for (int i = 0; i < n; i++)
                {
                    var good = r.Entry(BaseKinds.Good) ?? throw r.Fail("a need entry without a good");
                    var e = new NeedBucket<TNeed>(good, c);
                    int k = r.Count(4);
                    for (int j = 0; j < k; j++)
                    {
                        var need = needAt(r.Int32());
                        e.needs.Add(need);
                        entered(need, c);
                    }
                    list.Add(e);
                }
                int m = r.Count(4);
                for (int i = 0; i < m; i++)
                {
                    int at = r.Int32();
                    if (at < 0 || at >= list.Count) throw r.Fail($"a visiting order entry {at} of {list.Count}");
                    sorted[p, c].Add(list[at]);
                }
            }
    }
}
