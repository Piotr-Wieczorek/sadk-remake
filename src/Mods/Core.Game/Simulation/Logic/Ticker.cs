using Sadk.Engine.Simulation;

namespace Core.Game.Logic;

/// <summary>
/// <c>NLogic::Ticker</c> (0xc bytes, ctor S 00775550; logic-core.md §2.4, §3.5): a period counter. <see cref="Tick"/>
/// (S 00775480) answers true when the counter equals the period and resets it, otherwise it increments it, so a ticker
/// of period <c>n</c> fires on every <b>(n + 1)</b>-th call: the building's worker ticker of period 100 on the 101st,
/// 202nd, … call.
/// </summary>
public sealed partial class Ticker
{
    /// <summary>
    /// A ticker with the counter at 0.
    /// </summary>
    public Ticker(int period) => Period = period;

    /// <summary>
    /// The period (+0x04), the constructor argument.
    /// </summary>
    public int Period { get; private set; }

    /// <summary>
    /// The counter (+0x08), 0 at construction.
    /// </summary>
    public int Elapsed { get; private set; }

    /// <summary>
    /// <c>Tick</c> S 00775480: if <c>elapsed == period</c> then <c>elapsed = 0</c> and true, else <c>elapsed += 1</c> and
    /// false.
    /// </summary>
    public bool Tick()
    {
        if (Elapsed == Period)
        {
            Elapsed = 0;
            return true;
        }
        Elapsed++;
        return false;
    }

    /// <summary>
    /// Sets both values from a save (<c>Ticker::Load</c> S 007754e0: <c>elapsed</c>, then <c>period</c>).
    /// </summary>
    public void Restore(int elapsed, int period)
    {
        Elapsed = elapsed;
        Period = period;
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
