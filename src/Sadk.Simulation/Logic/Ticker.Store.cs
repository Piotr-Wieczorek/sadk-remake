using Sadk.Engine.Simulation;

namespace Core.Game.Logic;

public sealed partial class Ticker
{
    /// <summary>
    /// <c>NLogic::Ticker</c> store S 007754a0 (logic-core.md §7): the tag <c>ticker</c> v0, then <c>elapsed</c> and
    /// <c>period</c>.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("ticker", 0);
        w.Int32(Elapsed);
        w.Int32(Period);
    }

    /// <summary>
    /// The load S 007754e0.
    /// </summary>
    public void LoadFrom(SaveReader r)
    {
        r.Section("ticker", 0);
        int elapsed = r.Int32();
        Restore(elapsed, r.Int32());
    }

    /// <summary>
    /// The untagged store S 00775520 the checksum uses: <c>elapsed</c>, then <c>period</c>.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Elapsed);
        w.Int32(Period);
    }
}
