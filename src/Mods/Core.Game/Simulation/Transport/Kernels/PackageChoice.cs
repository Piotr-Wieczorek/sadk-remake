using Sadk.Engine.Registry;

namespace Core.Game.Transport.Kernels;

/// <summary>
/// Which package a street carrier takes and which one he exchanges (streets-transport.md §3.8 "Choosing a package",
/// §3.9 "Exchange"): the score is the owner's transport rank of the good (lower = carried first), +50 when the far flag
/// has no room for it; only scores below 100 count; the first package found wins a tie.
/// <para>
/// <typeparamref name="TFlag"/> is the caller's flag; the rules reach its packages through <c>stacksOf</c>, ask
/// <c>awaitsPickupToward(package, flag)</c> whether a package lying on a flag awaits pickup (<c>IsAwaitingPickup</c>
/// S 0064f600: a target, a next waypoint, no carrier) with its next waypoint at <c>flag</c>'s cell, and take the rank
/// from <c>rankAt(flag, good)</c> (the flag owner's <c>GoodPriorities</c>, S 005c2620; 0 for a good not in the list).
/// </para>
/// </summary>
public sealed class PackageChoice<TFlag, TPackage> where TFlag : class where TPackage : class, IFlagPackage
{
    /// <summary>
    /// The start value of the best score: a candidate must score below it (S 0064d7e0, S 0064d2f0, S 0064d8d0).
    /// </summary>
    public static int NoCandidate => 100;

    /// <summary>
    /// The penalty when the destination flag is full for the good (0x32, S 0064d7e0, S 0064d2f0, S 0064d8d0).
    /// </summary>
    public static int FullFlagPenalty => 50;

    readonly Func<TFlag, FlagStacks<TPackage>> stacksOf;
    readonly Func<TPackage, TFlag, bool> awaitsPickupToward;
    readonly Func<TFlag, RegistryEntry, int> rankAt;

    /// <summary>
    /// The rules over the caller's flags (see the class remarks for the three functions).
    /// </summary>
    public PackageChoice(Func<TFlag, FlagStacks<TPackage>> stacksOf, Func<TPackage, TFlag, bool> awaitsPickupToward,
        Func<TFlag, RegistryEntry, int> rankAt)
    {
        this.stacksOf = stacksOf;
        this.awaitsPickupToward = awaitsPickupToward;
        this.rankAt = rankAt;
    }

    /// <summary>
    /// <c>FindBestSwapPackageOnFlag</c> S 0064d2f0: among the packages on <c>flag</c> that pass
    /// <see cref="FlagStacks{TPackage}.CanSwap"/> with <c>carried</c> and await pickup toward <c>nextFlag</c>: rank, +50
    /// when <c>nextFlag</c> is full for the good; the lowest below 100 wins, the first on a tie.
    /// </summary>
    public TPackage? FindBestSwapPackageOnFlag(TFlag flag, TFlag nextFlag, TPackage carried)
    {
        var stacks = stacksOf(flag);
        int best = NoCandidate;
        TPackage? choice = null;
        foreach (var partner in stacks.Packages)
        {
            if (!stacks.CanSwap(carried, partner) || !awaitsPickupToward(partner, nextFlag)) continue;
            int score = rankAt(flag, partner.Good);
            if (stacksOf(nextFlag).IsFullForGood(partner.Good)) score += FullFlagPenalty;
            if (score < best)
            {
                best = score;
                choice = partner;
            }
        }
        return choice;
    }

    /// <summary>
    /// <c>FindBestPackageToCarry</c> S 0064d7e0: among the packages on <c>flag</c> that await pickup toward
    /// <c>otherFlag</c>: rank, +50 when <c>otherFlag</c> is full for the good <b>and</b> offers no exchange partner for it
    /// (<see cref="FindBestSwapPackageOnFlag"/> on <c>otherFlag</c> toward <c>flag</c>); the lowest below 100 wins, the
    /// first on a tie.
    /// </summary>
    public TPackage? FindBestPackageToCarry(TFlag flag, TFlag otherFlag)
    {
        int best = NoCandidate;
        TPackage? choice = null;
        foreach (var candidate in stacksOf(flag).Packages)
        {
            if (!awaitsPickupToward(candidate, otherFlag)) continue;
            int score = rankAt(flag, candidate.Good);
            if (stacksOf(otherFlag).IsFullForGood(candidate.Good) && FindBestSwapPackageOnFlag(otherFlag, flag, candidate) is null)
                score += FullFlagPenalty;
            if (score < best)
            {
                best = score;
                choice = candidate;
            }
        }
        return choice;
    }

    /// <summary>
    /// <c>CarrierChoosePackageOnStreet</c> S 0064d8d0 for a carrier on the street from <c>start</c> to <c>end</c>: when he
    /// stands on one of the two flags (<c>standingOn</c>), that flag toward the other end first, taken when it gives a
    /// package. Otherwise <c>A</c> = best start → end, <c>B</c> = best end → start; score = rank (+50 when the destination
    /// is full for the good; no exchange test here), 100 without a candidate; <c>B</c> when its score is not above
    /// <c>A</c>'s.
    /// </summary>
    public TPackage? ChooseOnStreet(TFlag start, TFlag end, TFlag? standingOn)
    {
        if (standingOn is not null && (ReferenceEquals(standingOn, start) || ReferenceEquals(standingOn, end)))
        {
            var other = ReferenceEquals(standingOn, start) ? end : start;
            if (FindBestPackageToCarry(standingOn, other) is { } first) return first;
        }
        var a = FindBestPackageToCarry(start, end);
        var b = FindBestPackageToCarry(end, start);
        int scoreA = Score(a, start, end), scoreB = Score(b, start, start);
        return scoreB <= scoreA ? b : a;

        int Score(TPackage? p, TFlag rankFlag, TFlag destination)
        {
            if (p is null) return NoCandidate;
            int s = rankAt(rankFlag, p.Good);
            if (stacksOf(destination).IsFullForGood(p.Good)) s += FullFlagPenalty;
            return s;
        }
    }
}
