using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// One consumer of a distribution group (<c>ArrangementObject</c>, 0x14 bytes): its weight, accumulator and building type,
/// and whether it was picked this round.
/// </summary>
public sealed class ArrangementEntry : IArrangementEntryView
{
    /// <summary>
    /// The lowest weight an entry takes: the float at S 007e3c20, 0.001.
    /// </summary>
    public static float MinWeight => 0.001f;

    public float Weight { get; set; }
    public float Accumulator { get; set; }
    public int BuildingType { get; init; }
    public bool Used { get; set; }

    /// <summary>
    /// <c>NPlayer::ArrangementObject::SetWeight</c> S 005c2df0: the weight, but <see cref="MinWeight"/> when that is greater.
    /// The x87 compare (<c>FCOMP</c>, then <c>TEST AH,0x41</c>) keeps the given value unless 0.001 is strictly greater, so a
    /// NaN is stored as it is; the accumulator is untouched.
    /// </summary>
    public void SetWeight(float weight) => Weight = MinWeight > weight ? MinWeight : weight;
}
