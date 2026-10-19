using Sadk.Formats.Settings;

namespace Sadk.Tests.Formats;

/// <summary>
/// The pattern render records follow <c>CTerrainPatternManager::Init</c> S 006bb3a0: every pattern property in ascending signed
/// id, the non-aliases by the original's (unstable) swap sort on the rank, then the aliases whose target has a record.
/// </summary>
public sealed class TerrainPatternRecordsTests
{
    static TerrainPattern P(string name, int rank, string? alias = null) => new() { Name = name, Rank = rank, Alias = alias };

    [Fact]
    public void RecordsComeFromEveryPropertyInSignedIdOrderWithAliasesAfterTheSortedBases()
    {
        var patterns = new List<TerrainPattern> { P("grass", 1), P("rock", 0), P("grassAlias", 5, "grass"), P("lost", 2, "missing") };
        var props = new (int, string?)[]
        {
            (30, "grassAlias"), (20, "grass"), (unchecked((int)0x80000001), "rock"), (40, "lost"), (50, null), (60, "unknown"),
        };
        var r = TerrainPatternRecords.Build(props, patterns);
        Assert.Equal(new TerrainPatternRecords.Record[]
        {
            new(1, unchecked((int)0x80000001), -1),   // rock, rank 0
            new(0, 20, -1),                           // grass, rank 1
            new(2, 30, 1),                            // the alias, linked to grass's record
        }, r);
    }

    [Fact]
    public void EqualRanksKeepTheSwapSortsOrderNotTheStableOne()
    {
        // ranks 1, 0, 1, 0 for ids 1..4: the swap sort gives 2, 4, 3, 1 (a stable sort would give 2, 4, 1, 3).
        var patterns = new List<TerrainPattern> { P("a", 1), P("x", 0), P("b", 1), P("y", 0) };
        var r = TerrainPatternRecords.Build(new (int, string?)[] { (1, "a"), (2, "x"), (3, "b"), (4, "y") }, patterns);
        Assert.Equal(new[] { 2, 4, 3, 1 }, r.Select(x => x.MapPatternId));
    }

    [Fact]
    public void TheFirstPatternOfAGfxNameDecidesAndAnAliasLinksToTheFirstMatchingRecord()
    {
        var patterns = new List<TerrainPattern> { P("g", 0), P("h", 1), P("al", 2, "h") };
        var r = TerrainPatternRecords.Build(new (int, string?)[] { (1, "h"), (2, "h"), (3, "al"), (4, "g") }, patterns);
        // before the sort 1, 2, 4; record 0 swaps with 4 (the first smaller rank), so 2 now stands before 1
        Assert.Equal(new TerrainPatternRecords.Record[] { new(0, 4, -1), new(1, 2, -1), new(1, 1, -1), new(2, 3, 1) }, r);
    }
}
