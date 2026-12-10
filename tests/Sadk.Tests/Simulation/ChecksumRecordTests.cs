using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The checksum's form of the save stream (logic-core.md §3.6): the original hashes a record by calling its own <c>Store</c>
/// on <c>NCore::CRCStream</c>, whose section slot writes nothing and whose bool slot writes one byte, so a record hashed through
/// <see cref="ChecksumWriter.Record{T}"/> is its save record without the tags.
/// </summary>
public sealed class ChecksumRecordTests
{
    [Fact]
    public void TheUntaggedFormDropsTheTagsAndWritesABoolAsOneByte()
    {
        var w = new SaveWriter(64) { Untagged = true };
        w.Section("Movie EnterBuilding", 0);
        Assert.Equal(0, w.Length);
        w.Bool(true);
        Assert.Equal(new byte[] { 1 }, w.ToArray());
        w.Clear();
        w.Unique(0x0102030405060708L); // a reference: the tag logic UniqueId, then the id
        w.Cell(new MapPos(3, 4));        // a cell: the tag PatternCursor, then x and y
        Assert.Equal(16, w.Length);
        Assert.Equal(new byte[] { 8, 7, 6, 5, 4, 3, 2, 1, 3, 0, 0, 0, 4, 0, 0, 0 }, w.ToArray());
    }

    [Fact]
    public void TheFileFormKeepsTheTagsAndTheFourByteBool()
    {
        var w = new SaveWriter(64);
        w.Section("Movie EnterBuilding", 0);
        w.Bool(true);
        Assert.Equal(12 + 4, w.Length);
    }

    [Fact]
    public void ARecordHashesWhatItsSaveWriterWritesWithoutTheTags()
    {
        var record = new ChecksumWriter();
        record.Record(7, static (w, state) =>
        {
            w.Section("Movie GoToWorkingPlace", 0);
            w.Section("Movie EnterBuilding", 0);
            w.Int32(state);  // EnterBuilding's state
            w.Int32(2);      // the package's step
            w.Bool(false);
        });
        var plain = new ChecksumWriter();
        plain.Int32(7);
        plain.Int32(2);
        plain.Bool(false);
        Assert.Equal(plain.Value, record.Value);
        Assert.Equal(9, record.Count);
    }

    /// <summary>
    /// A string is hashed as its UTF-8 length and bytes, encoded on the stack when short: a long one (here 3000 bytes, far
    /// above the stack buffer) and a short one hash as their bytes do.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void AStringOfAnyLengthHashesAsItsUtf8Bytes(int repeat)
    {
        string s = string.Concat(Enumerable.Repeat("aä€", repeat));
        var bytes = System.Text.Encoding.UTF8.GetBytes(s);
        var hashed = new ChecksumWriter();
        hashed.String(s);
        var plain = new ChecksumWriter();
        plain.Int32(bytes.Length);
        plain.Bytes(bytes);
        Assert.Equal(plain.Value, hashed.Value);
        Assert.Equal(4 + 6 * repeat, hashed.Count);
    }

    [Fact]
    public void ARecordInsideARecordIsRefused()
    {
        var c = new ChecksumWriter();
        Assert.Throws<InvalidOperationException>(() => c.Record(c, static (_, outer) => outer.Record(0, static (_, _) => { })));
        // the writer is usable again afterwards
        c.Record(1, static (w, v) => w.Int32(v));
        Assert.Equal(4, c.Count);
    }
}
