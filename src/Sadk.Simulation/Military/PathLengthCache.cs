using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The path-length caches of <c>NMilitary::Attack</c> (<c>MilitaryAttack_GetCachedPathLength</c> S 00575b70): key
/// <c>(index(from) − 1) × 0x10000 + (index(to) − 1)</c> (unsigned), the A* step count or <c>0x7fffffff</c>; emptied when the tick is
/// beyond the stamp plus 111.
/// </summary>
public sealed partial class PathLengthCache
{
    readonly SortedDictionary<uint, int> lengths = new();

    /// <summary>
    /// The lifetime of the cached lengths (S 00575b70: <c>0x6f</c>).
    /// </summary>
    public const int Lifetime = 111;

    /// <summary>
    /// The stamp: the tick of the last flush.
    /// </summary>
    public uint Stamp { get; private set; }

    /// <summary>
    /// The entries in ascending key order.
    /// </summary>
    public IReadOnlyDictionary<uint, int> Lengths => lengths;

    internal int Get(int tick, uint key, Func<int> compute)
    {
        if ((uint)tick > Stamp + Lifetime)
        {
            lengths.Clear();
            Stamp = (uint)tick;
        }
        if (lengths.TryGetValue(key, out int n)) return n;
        return lengths[key] = compute();
    }
}
