using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The path-length caches of <c>NMilitary::Attack</c> (<c>MilitaryAttack_GetCachedPathLength</c> S 00575b70): key
/// <c>(index(from) − 1) × 0x10000 + (index(to) − 1)</c> (unsigned), the A* step count or <c>0x7fffffff</c>; emptied when the tick is
/// beyond the stamp plus 111 (<see cref="Sadk.Engine.Content.MilitaryLimitsSection.PathLengthLifetime"/>).
/// </summary>
public sealed partial class PathLengthCache
{
    readonly SortedDictionary<uint, int> lengths = new();

    /// <summary>
    /// The stamp: the tick of the last flush.
    /// </summary>
    public uint Stamp { get; private set; }

    /// <summary>
    /// The entries in ascending key order.
    /// </summary>
    public IReadOnlyDictionary<uint, int> Lengths => lengths;

    internal int Get(int tick, int lifetime, uint key, Func<int> compute)
    {
        if ((uint)tick > Stamp + (uint)lifetime) Flush(tick);
        if (lengths.TryGetValue(key, out int n)) return n;
        return lengths[key] = compute();
    }

    /// <summary>
    /// The cache emptied and stamped with the tick (the lifetime's flush of S 00575b70; the transient cache's at a load,
    /// S 00575800).
    /// </summary>
    public void Flush(int tick)
    {
        lengths.Clear();
        Stamp = unchecked((uint)tick);
    }
}
