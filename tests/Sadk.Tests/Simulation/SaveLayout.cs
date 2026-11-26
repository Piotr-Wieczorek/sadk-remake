using System.Buffers.Binary;
using Sadk.Engine.Simulation;
using Sadk.Formats.Binary;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The section layout of a save as the readers meet it (<see cref="TaggedReader.Trace"/>), and the comparison of two saves'
/// original parts section by section: the proofs that a remake <c>.aav</c> is the original's layout (<c>OriginalLayoutTests</c>).
/// </summary>
static class SaveLayout
{
    /// <summary>
    /// A tag the readers read: its offset in the plaintext, its name and the stored version.
    /// </summary>
    public sealed record Tag(int Offset, string Name, int Version);

    /// <summary>
    /// A difference between two saves: the section's name path (the tag and the two before it), its last tag, what differs
    /// ("values", "length", or the tags only one side has), and the two sections' bytes from their tag to the next tag (empty
    /// for a difference of tags).
    /// </summary>
    public sealed record Difference(string Path, string Tag, string Kind, byte[] A, byte[] B)
    {
        public override string ToString() =>
            $"{Path} :: {Kind}" + (A.Length + B.Length > 0 ? $"  {System.Convert.ToHexString(A.AsSpan(Math.Min(12, A.Length), Math.Min(48, Math.Max(0, A.Length - 12))))} | {System.Convert.ToHexString(B.AsSpan(Math.Min(12, B.Length), Math.Min(48, Math.Max(0, B.Length - 12))))}" : "");
    }

    /// <summary>
    /// The original's part of a save of the remake: the plaintext up to the remake part, as the original's reader sees the file
    /// (it reads nothing after the logic part's chests). A save without the remake part is returned as it is.
    /// </summary>
    public static byte[] OriginalPart(byte[] plain)
    {
        if (plain.Length < 16 || !plain.AsSpan(plain.Length - 16, 8).SequenceEqual(SaveGame.FooterMagic)) return plain;
        int offset = BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(plain.Length - 8));
        return plain[..offset];
    }

    /// <summary>
    /// Parses a plaintext and loads it as a world, recording the tags read in the map and logic parts (the remake part's are
    /// left out).
    /// </summary>
    public static (SaveGame Save, World World, List<Tag> Tags) LoadTraced(byte[] plain, SimulationCatalog catalog,
        MapScriptSource? script = null)
    {
        var tags = new List<(TaggedReader, int, string)>();
        var previous = TaggedReader.Trace;
        TaggedReader.Trace = (r, at, name) => tags.Add((r, at, name));
        try
        {
            var save = SaveGame.Parse(plain, MatchKit.Registry);
            var world = script is null ? World.Load(catalog, MatchKit.Registry, save)
                : new World(catalog, save.LoadSetup, new WorldInputs(MatchKit.Registry, save.Map, script) { Save = save });
            int end = save.RemakeOffset >= 0 ? save.RemakeOffset : plain.Length;
            // a reader may look for a tag and not find it (an optional record): only the tags that are there count
            var list = tags.Where(t => t.Item2 < end && IsTag(plain, t.Item2, t.Item3))
                .Select(t => new Tag(t.Item2, t.Item3, BinaryPrimitives.ReadInt32LittleEndian(plain.AsSpan(t.Item2))))
                .DistinctBy(t => t.Offset).OrderBy(t => t.Offset).ToList();
            return (save, world, list);
        }
        finally { TaggedReader.Trace = previous; }
    }

    static bool IsTag(byte[] data, int at, string name)
    {
        if (at < 0 || at + 12 > data.Length) return false;
        var bytes = System.Text.Encoding.ASCII.GetBytes(name);
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 4)) == Sadk.Formats.Container.Crc32.Compute(bytes)
               && BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 8)) == bytes.Length;
    }

    /// <summary>
    /// Compares two saves' tag sequences and the bytes from each tag to the next (<paramref name="aEnd"/>, <paramref name="bEnd"/>:
    /// where the last section ends). The sequences are aligned greedily: where they part, the nearest point where three tags
    /// agree again resumes the comparison.
    /// </summary>
    public static List<Difference> Compare(byte[] a, List<Tag> ta, int aEnd, byte[] b, List<Tag> tb, int bEnd)
    {
        var found = new List<Difference>();
        string PathOf(List<Tag> t, int i) => string.Join(" > ", t.Skip(Math.Max(0, i - 2)).Take(Math.Min(3, i + 1)).Select(x => x.Name));
        bool Same(int i, int j) => ta[i].Name == tb[j].Name && ta[i].Version == tb[j].Version;
        int ia = 0, ib = 0;
        while (ia < ta.Count && ib < tb.Count)
        {
            if (Same(ia, ib))
            {
                int ea = ia + 1 < ta.Count ? ta[ia + 1].Offset : aEnd, eb = ib + 1 < tb.Count ? tb[ib + 1].Offset : bEnd;
                var sa = a.AsSpan(ta[ia].Offset, ea - ta[ia].Offset);
                var sb = b.AsSpan(tb[ib].Offset, eb - tb[ib].Offset);
                if (!sa.SequenceEqual(sb))
                    found.Add(new Difference(PathOf(ta, ia), ta[ia].Name, sa.Length == sb.Length ? "values" : "length", sa.ToArray(), sb.ToArray()));
                ia++; ib++;
                continue;
            }
            (int, int)? resync = null;
            for (int d = 1; d < 600 && resync is null; d++)
                for (int x = 0; x <= d && resync is null; x++)
                {
                    int i = ia + x, j = ib + d - x;
                    if (i + 2 < ta.Count && j + 2 < tb.Count && Same(i, j) && Same(i + 1, j + 1) && Same(i + 2, j + 2)) resync = (i, j);
                }
            var (ra, rb) = resync ?? (ta.Count, tb.Count);
            string onlyA = string.Join(", ", ta.Skip(ia).Take(Math.Min(ra - ia, 6)).Select(t => $"{t.Name} v{t.Version}"));
            string onlyB = string.Join(", ", tb.Skip(ib).Take(Math.Min(rb - ib, 6)).Select(t => $"{t.Name} v{t.Version}"));
            var before = ia > 0 ? ta[ia - 1].Name : "(start)";
            found.Add(new Difference(ia > 0 ? PathOf(ta, ia - 1) : "(start)", before, $"tags [{onlyA}] | [{onlyB}]", Array.Empty<byte>(), Array.Empty<byte>()));
            ia = ra; ib = rb;
        }
        if (ia < ta.Count || ib < tb.Count)
            found.Add(new Difference("(end)", ia > 0 ? ta[ia - 1].Name : "(start)", $"tags left: {ta.Count - ia} | {tb.Count - ib}", Array.Empty<byte>(), Array.Empty<byte>()));
        return found;
    }
}
