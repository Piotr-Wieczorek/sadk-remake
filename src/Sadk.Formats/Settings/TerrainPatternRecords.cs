namespace Sadk.Formats.Settings;

/// <summary>
/// The terrain pattern render records of <c>S2CG::CTerrainPatternManager::Init</c> S 006bb3a0, in the original's order.
/// <para>
/// The source is every pattern property (<c>pa_create</c>), not the patterns a map uses: <c>CLandscape::Init</c> S 00689c90
/// passes <c>PropertiesDb::staticAccess</c> (vftable 007e8030: slot 0 S 00556910 the pattern map's size, slot 1 S 00556a00 the
/// n-th property's gfx name, slot 2 S 00556a10 its id; the n-th by <c>GetNthValueMap28</c> S 00556950, an in-order walk of the
/// <c>std::map&lt;int&gt;</c> at <c>PropertiesDb+0x28</c>, so ascending signed id: the key compare of S 00549040 is <c>JGE</c>).
/// </para>
/// <para>
/// Pass 1: per property, the first <c>&lt;Pattern&gt;</c> whose name equals the gfx name (exact, case-sensitive); a non-alias
/// one (<c>def+0x20 == 0</c>) adds a record, an alias one adds nothing here. Then the records are sorted by the definition's
/// rank (<c>def+0</c>) with the original's swap sort: for every <c>i</c> the first later <c>j</c> with a strictly smaller rank
/// is swapped with it and the walk goes on with <c>i + 1</c>; the walk repeats until it swaps nothing (not a stable sort).
/// Pass 2: per property again, an alias pattern adds a record only when a record (searched over all records present at that
/// moment, the aliases added before included) has a definition whose name equals the alias target (<c>def+0x28</c>); it links
/// to the first such record (<c>baseRecordIdx</c>). An alias whose target has no record gets no record and is not drawn.
/// </para>
/// </summary>
public static class TerrainPatternRecords
{
    /// <summary>
    /// One record (<c>TerrainPatternRecord</c>, 0x18 bytes).
    /// </summary>
    /// <param name="PatternIndex"><c>+0x00</c>: the index into <c>g_TerrainPatterns</c> (here <see cref="GameSettings.Patterns"/>;
    /// written <c>MOV [ESI], EBP</c> at S 006bb524).</param>
    /// <param name="MapPatternId"><c>+0x04</c>: the pattern property's id (slot 2 of the source, written at S 006bb521).</param>
    /// <param name="BaseRecord"><c>+0x08</c>: the record an alias takes its textures from; -1 for a non-alias. (<c>+0x0c</c>,
    /// <c>+0x10</c> are the two texture pointers, zeroed; <c>+0x14</c> the ground-cover layer.)</param>
    public readonly record struct Record(int PatternIndex, int MapPatternId, int BaseRecord);

    /// <summary>
    /// Builds the records in the original's order.
    /// </summary>
    /// <param name="properties">every pattern property's id and gfx name (null when it has none)</param>
    /// <param name="patterns">the <c>&lt;Pattern&gt;</c> definitions in registration order</param>
    public static List<Record> Build(IEnumerable<(int Id, string? GfxName)> properties, IReadOnlyList<TerrainPattern> patterns)
    {
        var source = properties.OrderBy(p => p.Id).ToList();
        var records = new List<Record>();
        foreach (var (id, name) in source)
            if (Find(patterns, name) is int i && patterns[i].Alias is null)
                records.Add(new Record(i, id, -1));

        // The swap sort of S 006bb3a0 (with 0 or 1 records it swaps nothing).
        bool swapped;
        do
        {
            swapped = false;
            for (int i = 0; i + 1 < records.Count; i++)
                for (int j = i + 1; j < records.Count; j++)
                    if (patterns[records[j].PatternIndex].Rank < patterns[records[i].PatternIndex].Rank)
                    {
                        (records[i], records[j]) = (records[j], records[i]);
                        swapped = true;
                        break;
                    }
        } while (swapped);

        foreach (var (id, name) in source)
        {
            if (Find(patterns, name) is not int i || patterns[i].Alias is not { } target) continue;
            int b = records.FindIndex(r => patterns[r.PatternIndex].Name == target);
            if (b >= 0) records.Add(new Record(i, id, b));
        }
        return records;
    }

    static int? Find(IReadOnlyList<TerrainPattern> patterns, string? name)
    {
        if (name is null) return null;
        for (int i = 0; i < patterns.Count; i++)
            if (string.Equals(patterns[i].Name, name, StringComparison.Ordinal)) return i;
        return null;
    }
}
