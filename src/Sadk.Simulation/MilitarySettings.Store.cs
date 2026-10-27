using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <remarks>
/// <para>
/// The military settings' serialisation (players-victory.md §7), in one place: the save record, the load and the
/// checksum part.
/// </para>
/// </remarks>
public sealed partial class MilitarySettings
{
    /// <summary>
    /// <c>NPlayer::Military::Store</c> S 005c09d0: the tag <c>Player Military</c> v2, the three tier factors (float), the eight
    /// "ignore distance" flags (each a 4-byte bool of the stream), the defence share (float).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Player Military", 2);
        w.Single(FarFactor);
        w.Single(MediumFactor);
        w.Single(NearFactor);
        foreach (var f in ignoreDistance) w.Bool(f);
        w.Single(DefenseFactor);
    }

    /// <summary>
    /// <c>NPlayer::Military::Load</c> S 005c0a40: the flags only from version 1, the defence share only from version 2; what an
    /// older version lacks keeps the defaults (<see cref="Reset"/>).
    /// </summary>
    public void Load(SaveReader r)
    {
        int v = r.Section("Player Military", 0, 1, 2);
        Reset();
        FarFactor = r.Single();
        MediumFactor = r.Single();
        NearFactor = r.Single();
        if (v >= 1)
            for (int i = 0; i < ignoreDistance.Length; i++) ignoreDistance[i] = r.Bool();
        if (v >= 2) DefenseFactor = r.Single();
    }

    /// <summary>
    /// The original's order (<c>NPlayer::Military::Store</c> S 005c09d0): three floats, eight flag bytes, one float.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Single(FarFactor);
        w.Single(MediumFactor);
        w.Single(NearFactor);
        foreach (var f in ignoreDistance) w.Bool(f);
        w.Single(DefenseFactor);
    }
}
