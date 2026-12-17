using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Session;

/// <summary>
/// The arrays of the records' motion samples go round (<c>SimHost.Motion.cs</c>): a record's samples stay as published
/// through the advance that returns it and the next one, and a tick with more samples than any free array gets a larger
/// one. Ship Ahoi with its computer players: the settlers multiply, so later ticks publish far more samples than the first
/// array held.
/// </summary>
public sealed class MotionSampleArrayTests
{
    [Heavy]
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void ARecordsSamplesStayAsPublishedThroughTheNextAdvance(int ticksPerAdvance)
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        // every animal gives one sample when it is first collected, also at rest (its heading), which would make the first
        // record the largest of the run: taken here, before the host, so the first record is as small as a match's start
        // and the later ticks need larger arrays
        world.CollectMotion(new List<MotionSample>());
        var host = MatchKit.Host(world);
        List<(TickRecord Record, MotionSample[] Copy)> last = new();
        int first = 0, most = 0;
        for (int advance = 0; advance < 1500 / ticksPerAdvance; advance++)
        {
            var frame = host.Step(ticksPerAdvance);
            // the last advance's records: still as they were published
            foreach (var (record, copy) in last)
                Assert.True(record.Motion.Span.SequenceEqual(copy), $"tick {record.Tick}: its samples changed one advance later");
            last = frame.Records.Where(r => r.Motion.Length > 0).Select(r => (r, r.Motion.ToArray())).ToList();
            foreach (var (record, _) in last)
            {
                if (first == 0) first = record.Motion.Length;
                most = Math.Max(most, record.Motion.Length);
            }
        }
        Assert.True(first > 0, "no motion samples published");
        Assert.True(most > 2 * first, $"the samples per tick grew only from {first} to {most}");
    }
}
