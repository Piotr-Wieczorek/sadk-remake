using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Village.Kernels;

/// <summary>
/// The arithmetic of <c>NVillage::Construction</c> (0x80 bytes, S 0055e460; village-buildings.md §2.4, §3.4): the two
/// remaining fractions, the paused byte and the site stock, with the rules that change them. It knows no building,
/// builder or transport: the material requests go to a callback, the site's lists come from the type being built.
/// <para>
/// <see cref="RemainingB"/> is the <b>frame</b> phase (the <c>frameCost</c> list, built first) and
/// <see cref="RemainingA"/> the <b>main</b> phase (the <c>cost</c> list); both start at 1.0 and are float32, x87 at 24-bit
/// precision, so C# float arithmetic reproduces every step (<see cref="X87Single"/>).
/// </para>
/// </summary>
public sealed class ConstructionSite
{
    /// <summary>
    /// The remaining fraction of the main phase (+0x70); starts at 1.0.
    /// </summary>
    public float RemainingA { get; set; } = 1f;

    /// <summary>
    /// The remaining fraction of the frame phase (+0x74); starts at 1.0.
    /// </summary>
    public float RemainingB { get; set; } = 1f;

    /// <summary>
    /// The site is paused (<c>aborted</c>, +0x78): set by command 0x20029, cleared by 0x2002a; no requests and no builder
    /// meanwhile, progress kept.
    /// </summary>
    public bool Paused { get; set; }

    /// <summary>
    /// Materials delivered to the site and not yet built in (+0x10).
    /// </summary>
    public Stock Stock { get; } = new();

    /// <summary>
    /// <c>IsUnderConstruction</c> S 00526ed0: a remaining value is above 0.
    /// </summary>
    public bool IsUnderConstruction => RemainingA > 0f || RemainingB > 0f;

    /// <summary>
    /// The frame phase is done: <c>1 - remainingB &gt;= 1</c> in float32, the test of the builder's decision and of
    /// <c>Construct::Start</c> S 0077fe70.
    /// </summary>
    public bool IsFramePhaseDone => 1f <= 1f - RemainingB;

    /// <summary>
    /// The units of a list already built in, as <c>RequestMaterials</c> S 0055eb50 computes them (disassembly
    /// 0055ebd3..0055ec3b): <c>done = float(1 - remaining)</c>, <c>perUnit = float(1 / totalUnits)</c>,
    /// <c>trunc(done / perUnit)</c>. A unit the builder has taken from the site stock but not finished is not counted. A list
    /// without units has none built in: 0 (the original's <c>perUnit</c> is an infinity and the quotient 0 as well).
    /// </summary>
    public static int SkipCount(float remaining, int totalUnits)
    {
        if (totalUnits <= 0) return 0;
        float done = 1f - remaining;
        float perUnit = 1f / totalUnits;
        return (int)(done / perUnit);
    }

    /// <summary>
    /// <c>RequestMaterials</c> S 0055eb50 with the site's own fractions (see the overload).
    /// </summary>
    public int RequestMaterials(IReadOnlyList<GoodAmount> frameCost, IReadOnlyList<GoodAmount> cost, Action<RegistryEntry> addRequest) =>
        RequestMaterials(frameCost, cost, RemainingB, RemainingA, addRequest);

    /// <summary>
    /// <c>RequestMaterials</c> S 0055eb50: for the frame list (with <c>remainingFrame</c>) and then the main list (with
    /// <c>remainingMain</c>): skip <see cref="SkipCount"/> units in list order, then per unit take one from a copy of the
    /// site stock (one copy for both lists) when it still holds the good, else file one request. A ship-building site
    /// passes the ship's fractions (<c>1 - ship+0x4c</c>, <c>1 - ship+0x48</c>). Returns the requests filed.
    /// <code><![CDATA[
    /// skip = SkipCount(remaining, totalUnits(list))
    /// for each entry, for each unit:
    ///     if skip == 0:  copy has the good ? take one from the copy : addRequest(good)
    ///     else:          skip -= 1
    /// ]]></code>
    /// </summary>
    public int RequestMaterials(IReadOnlyList<GoodAmount> frameCost, IReadOnlyList<GoodAmount> cost, float remainingFrame, float remainingMain,
        Action<RegistryEntry> addRequest)
    {
        var copy = Stock.CopyEntries();
        int requests = 0;
        for (int listIndex = 0; listIndex < 2; listIndex++)
        {
            var list = listIndex == 0 ? frameCost : cost;
            int skip = SkipCount(listIndex == 0 ? remainingFrame : remainingMain, GoodLists.TotalUnits(list));
            foreach (var entry in list)
                for (int unit = 0; unit < entry.Amount; unit++)
                {
                    if (skip != 0)
                    {
                        skip--;
                        continue;
                    }
                    if (GoodLists.GoodOf(entry) is not { } good) continue;
                    if (copy.HasGood(good)) copy.RemoveOne(good);
                    else
                    {
                        addRequest(good);
                        requests++;
                    }
                }
        }
        return requests;
    }

    /// <summary>
    /// The builder's decision (state 7 of <c>NMovie::ConstructBuilding</c> S 0077daf0; village-buildings.md §3.4 step 1):
    /// no work on a paused site; with the frame phase done, work when the site stock holds anything; otherwise when it
    /// holds the first good of <c>currentTypeFrameCost</c>, the frame list of the building's <b>current</b> type (the
    /// lists differ from the site's only during an upgrade). A type without frame cost gives no work there (the
    /// original would read past an empty list).
    /// </summary>
    public bool BuilderCanWork(IReadOnlyList<GoodAmount> currentTypeFrameCost)
    {
        if (Paused) return false;
        if (IsFramePhaseDone) return Stock.EntryCount != 0;
        return currentTypeFrameCost.Count > 0 && GoodLists.GoodOf(currentTypeFrameCost[0]) is { } first && Stock.HasGood(first);
    }

    /// <summary>
    /// <c>AdvanceWork</c> S 0055eff0: while the frame phase has work, subtract from it and clamp at 0; else, while the
    /// main phase has work, subtract from it, and when it drops <b>below</b> 0 set it to 0 and answer true: the
    /// "building completed" notification (<c>OnBuildWorkDone</c> S 0055eec0). A value landing exactly on 0 does not raise
    /// it.
    /// </summary>
    public bool AdvanceWork(float amount)
    {
        if (RemainingB <= 0f)
        {
            if (0f < RemainingA)
            {
                RemainingA -= amount;
                if (RemainingA < 0f)
                {
                    RemainingA = 0f;
                    return true;
                }
            }
        }
        else
        {
            RemainingB -= amount;
            if (RemainingB < 0f) RemainingB = 0f;
        }
        return false;
    }

    /// <summary>
    /// <c>Complete</c> S 0055ef00 without its first step (the caller clears the depot's ware requests): both remaining
    /// values to 0; answers true, the "building completed" notification, when one was still above 0 on entry, which is
    /// never the case when the builder calls it (village-buildings.md §3.4).
    /// </summary>
    public bool Complete()
    {
        bool notify = RemainingA > 0f || RemainingB > 0f;
        RemainingA = 0f;
        RemainingB = 0f;
        return notify;
    }

    /// <summary>
    /// The goods part of <c>AbortAndReturnGoods</c> S 0055ed30 (command 0x20029; the caller has cleared the requests and
    /// released the builder): for each good of the site stock in ascending order, one unit after the other becomes a
    /// package on the entrance flag (<c>createPackage</c>, <c>CreatePackageAt</c> S 0064cd90) until the flag is full for
    /// that good; the rest stays in the site stock and the next good is tried. Then the site is paused. Returns the
    /// packages made.
    /// </summary>
    public int Pause(Func<RegistryEntry, bool> isFlagFullForGood, Action<RegistryEntry> createPackage)
    {
        int made = 0;
        foreach (var (good, n) in Stock.CopyEntries().Entries)
            for (int left = n; left > 0; left--)
            {
                if (isFlagFullForGood(good)) break;
                createPackage(good);
                Stock.RemoveOne(good);
                made++;
            }
        Paused = true;
        return made;
    }

    /// <summary>
    /// The continue command 0x2002a (S 0055eeb0): <see cref="RequestMaterials(IReadOnlyList{GoodAmount}, IReadOnlyList{GoodAmount}, Action{RegistryEntry})"/>
    /// (every unit not yet built in and not in the site stock), then the pause is lifted. Returns the requests filed.
    /// </summary>
    public int Continue(IReadOnlyList<GoodAmount> frameCost, IReadOnlyList<GoodAmount> cost, Action<RegistryEntry> addRequest)
    {
        int n = RequestMaterials(frameCost, cost, addRequest);
        Paused = false;
        return n;
    }
}
