using Sadk.Formats.Binary;
using Sadk.Formats.Container;

namespace Sadk.Formats.Map;

/// <summary>
/// A map of <i>The Settlers II: 10th Anniversary</i> (DnG, <i>Die Siedler II: Die nächste Generation</i>), read by
/// <see cref="DngMapReader"/>: its map part in the remake's model of a map file (<see cref="Map"/>, the sections DnG has: no ships,
/// harbours, routes or spawn points), and what tells a DnG map from an AdK one.
/// </summary>
public sealed class DngMap
{
    /// <summary>
    /// The map part as the AdK loader's branches read DnG's sections (<see cref="DngMapReader"/>).
    /// </summary>
    public required S2mMap Map { get; init; }

    /// <summary>
    /// Whether the file came in DnG's container (the tag <c>rc00</c>, <see cref="ContainerGame.Dng"/>) rather than decrypted.
    /// </summary>
    public bool Encrypted { get; init; }

    /// <summary>
    /// What DnG stores where the AdK map info keeps the map type (<c>+0x1d0</c>): 10 a map, 1 a saved game, 0 none
    /// (<c>s2-map-format</c>, <c>src/logic.rs</c> <c>FileType</c>) [inferred].
    /// </summary>
    public int FileType => Map.Info.MapType;
}

/// <summary>
/// Reads a DnG map (docs/remake/map-editor.md §6.5). DnG runs an older build of AdK's engine, and its map file is the save of
/// the same logic system at older section versions, in the layout of AdK's prototype maps (map-format.md §9): no
/// <c>Game File Map</c> tag, the file starts with the <c>MapInfo</c>; it ends after the <c>Logic Ambients</c>, with no
/// <c>Navy System</c> and no <c>Logic SpawnSystem</c>. Every section in between is read by the branches AdK's own loaders keep
/// for its versions (<see cref="S2mReader"/>):
/// <list type="table">
/// <listheader><term>Section (DnG's version)</term><description>Read by</description></listheader>
/// <item><term><c>MapInfo</c> (9; DnG-AdK-Mapedit reads 7 and 8 too)</term><description><c>NLogic::MapInfo::Load</c> S 0052bd40, its
/// gates for versions 1 to 9</description></item>
/// <item><term><c>LogicSystem</c> (7) with the <c>TriggerSystem</c></term><description><c>NLogic::System::Load</c> S 00527d60, the
/// trigger records after <c>s2-map-format</c> (the original reads none)</description></item>
/// <item><term><c>MapSystem</c> (0) and its grids: <c>ElevationMap</c> (1), <c>PatternMap</c>, <c>GridStatesMap</c>,
/// <c>Map Resources</c>, <c>Map Territory</c> (0), <c>Map Exploration</c> (1), <c>Map Continents</c> (1) with
/// <c>Map Continent</c> (3)</term><description><c>NMap::System::Load</c> S 00672030, <c>Continent::Load</c> S 00677450</description></item>
/// <item><term><c>resources</c> (4): <c>deposit</c> (1), <c>Resources Animal</c> (2)</term><description><c>NResources::System::Load</c>
/// S 00540fd0 (its version-4 branch: the animals' respawn record skipped, the roam scheduling read)</description></item>
/// <item><term><c>DoodadsSystem</c> (0): <c>DoodadsObject</c> (1)</term><description><c>NDoodads::System::Load</c> S 00544ef0,
/// a lifetime stored for a doodad whose property has one</description></item>
/// <item><term><c>Logic Ambients</c> (0)</term><description><c>NLogic::Ambients::Load</c> S 00536fd0</description></item>
/// </list>
/// The section versions and the layout are those of the S2-modders' description of DnG's map file (<c>s2-map-format</c>,
/// <c>src/logic.rs</c> <c>MapFile</c> and the files it names; no licence: read as a description, nothing of its code taken) and of
/// DnG-AdK-Mapedit's reader (<c>DnG_AdK_Mapedit.cs</c>, public domain), confirmed by DnG's map pack (all of its 200 maps, in DnG's container, map info 7 or 8, read to their end and convert; the maintainer's sample folder, 2026-12-13). The tags are
/// checked by name, so a DnG map of another layout fails at its first differing section. The map info's type 1 is AdK's saved game,
/// but DnG's own map pack ships scripted maps of type 1 in the map's layout (the portal maps: "Atoll Portal", "Mastermind", …), so
/// a file is a map when it reads to its end in this layout, whatever its type; a saved game of DnG goes on with the save's logic
/// and fails, and a file of type 1 that fails is reported as one [known: eight of the pack's 200 maps are of type 1, 2026-12-13].
/// </summary>
public static class DngMapReader
{
    /// <summary>
    /// The file's bytes decrypted: a container of DnG (<see cref="ContainerGame.Dng"/>), or a file already decrypted (one that
    /// begins with the <c>MapInfo</c> tag, as the S2-modders' decrypter writes it). An AdK container or anything else is refused.
    /// </summary>
    public static (byte[] Plain, bool Encrypted) Decrypt(byte[] file, string fileName)
    {
        var game = SadkContainer.GameOf(file);
        if (game == ContainerGame.Dng) return (SadkContainer.Decrypt(file, fileName, game), true);
        if (game == ContainerGame.Adk) throw new InvalidDataException($"{fileName}: a map of AdK, not of DnG");
        if (new TaggedReader(file).AtSection("MapInfo")) return (file, false);
        throw new InvalidDataException($"{fileName}: neither a DnG container nor a DnG map");
    }

    /// <summary>
    /// Reads the DnG map at <paramref name="path"/>.
    /// </summary>
    /// <param name="path">the <c>.s2m</c> file</param>
    /// <param name="doodadHasLifetime">whether a doodad's property stores a lifetime (the registry's, as for AdK maps: DnG's doodads
    /// are AdK's by their ids, and the ones <c>s2-map-format</c> gives a lifetime, the geologist's signs, are AdK's with one)</param>
    public static DngMap Load(string path, Func<int, bool> doodadHasLifetime)
    {
        var (plain, encrypted) = Decrypt(File.ReadAllBytes(path), Path.GetFileName(path));
        var map = Parse(plain, doodadHasLifetime);
        return new DngMap { Map = map.Map, Encrypted = encrypted };
    }

    /// <summary>
    /// Reads a decrypted DnG map from its first byte to its last; any byte it cannot account for is an error.
    /// </summary>
    public static DngMap Parse(byte[] plain, Func<int, bool> doodadHasLifetime)
    {
        var r = new TaggedReader(plain);
        var m = new S2mMap { GameFileVersion = 0 };
        S2mReader.ReadMapInfo(r, m.Info);
        try
        {
            S2mReader.ReadLogic(r, m);
            S2mReader.ReadMapSystem(r, m);
            S2mReader.ReadResources(r, m);
            S2mReader.ReadDoodads(r, m, doodadHasLifetime);
            S2mReader.ReadAmbients(r, m);
            r.ExpectZeroTail();
        }
        catch (InvalidDataException e) when (m.Info.MapType == 1)
        {
            throw new InvalidDataException($"a saved game of DnG, not a map ({e.Message})", e);
        }
        return new DngMap { Map = m };
    }
}
