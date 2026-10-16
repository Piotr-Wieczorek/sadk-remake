using Core.Game.Village.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game;

// The productivity statistic of the buildings (NLogic::Statistics+0x0c; village-buildings.md §3.2 step 6, §3.7): the table the
// village raises at every production event and Statistics::Update S 00537ba0 lowers every 600 ticks.
public sealed partial class StatisticsSystem
{
    /// <summary>
    /// The productivity per building id (<see cref="ProductivityTable"/>).
    /// </summary>
    public ProductivityTable Productivity { get; } = new();

    /// <summary>
    /// <c>Statistics::Update</c> S 00537ba0, the productivity part: at every tick with <c>tick mod 600 == 0</c> the entries of
    /// finished buildings lose 0.05 (not below 0) and those of buildings that no longer exist are erased. The rest of the
    /// statistics (the player samples) comes with the statistics screen.
    /// </summary>
    public override void Update()
    {
        if (!ProductivityTable.IsDecayTick(World.Tick)) return;
        var village = World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        Productivity.Decay(id => village?.ById(new EntityId(unchecked((long)id))) is { } b ? b.Finished : null);
    }

    /// <summary>
    /// The productivity table, in the full state hash only: the statistics are not part of the original's lockstep checksum
    /// (<c>nGame::System::ComputeChecksum</c> S 00784080 has no statistics section).
    /// </summary>
    public override void WriteState(ChecksumWriter w) => Productivity.WriteChecksum(w);
}
