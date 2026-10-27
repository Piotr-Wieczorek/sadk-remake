using Core.Game.Village.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

/// <remarks>
/// <para>
/// The productivity statistic of the buildings (NLogic::Statistics+0x0c; village-buildings.md §3.2 step 6, §3.7): the table
/// the village raises at every production event and Statistics::Update S 00537ba0 lowers every 600 ticks
/// (StatisticsSystem.cs).
/// </para>
/// </remarks>
public sealed partial class StatisticsSystem
{
    /// <summary>
    /// The productivity per building id (<see cref="ProductivityTable"/>).
    /// </summary>
    public ProductivityTable Productivity { get; } = new();
}
