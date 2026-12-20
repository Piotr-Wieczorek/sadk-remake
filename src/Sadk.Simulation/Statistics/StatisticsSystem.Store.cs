using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

/// <summary>
/// The statistics' section, after the computer players' (<c>GameFile_SaveLogic</c> S 005a9ec0 item 9). The original has no
/// post-load step for it (players-victory.md §7); <see cref="Initialized"/> is not saved: <c>Statistics::Init</c> sets it at
/// the set-up, before the file is read (<see cref="SimSystem.Start"/> here).
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.ai")]
public sealed partial class StatisticsSystem : ISaveSection
{
    /// <summary>
    /// <c>NLogic::Statistics::Store</c> S 00537280: the tag <c>LogicStatistics</c> v2, the productivity table
    /// (<see cref="Village.Kernels.ProductivityTable.Save"/>), the eight player records (<see cref="PlayerStatistics.Save"/>, a
    /// mod's series in their tails).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("LogicStatistics", 2);
        Productivity.Save(w);
        var series = ResolveSeries();
        for (int i = 0; i < players.Length; i++) players[i].Save(w, i, series);
    }

    /// <summary>
    /// <c>NLogic::Statistics::Load</c> S 005384f0 for the current version.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("LogicStatistics", 2);
        Productivity.Load(r);
        var series = ResolveSeries();
        for (int i = 0; i < players.Length; i++) players[i].Load(r, i, series);
    }

    /// <summary>
    /// The full state only (the original's checksum has no statistics): initialised, the productivity table, the eight
    /// records (<c>"LogicStatistics"</c> v2's order, S 00537280).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        Productivity.WriteChecksum(w);
        ResolveSeries();
        foreach (var p in players) p.WriteState(w);
    }
}
