using Sadk.Formats.Binary;

namespace Sadk.Formats.Map;

public static partial class S2mReader
{
    /// <summary>
    /// The map part at the start of a save's plaintext (save-format.md §2.5): the same sections as a map file, followed by the
    /// logic part instead of the zero padding. <paramref name="end"/> is the offset of the first byte after the map part
    /// (the <c>Game File Logic</c> tag).
    /// </summary>
    public static S2mMap ParseMapPart(byte[] data, Func<int, bool> doodadHasLifetime, out int end)
    {
        var r = new TaggedReader(data);
        var m = ParsePart(r, doodadHasLifetime);
        end = r.Position;
        return m;
    }
}
