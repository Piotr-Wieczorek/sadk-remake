using System.Globalization;
using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// A mod the peers of a room differ in (<see cref="RoomNeeds.Differences"/>).
/// </summary>
/// <param name="Id">the mod's id</param>
/// <param name="Host">the host's version, null when the host plays without it</param>
/// <param name="Own">this peer's version, null when it is not loaded here; the host's when only the files differ</param>
public sealed record ModDifference(string Id, string? Host, string? Own);

/// <summary>
/// What a room needs of a player who joins (docs/remake/map-editor.md §6.3, mods.md §9.2): the map with its content hash, whether it
/// runs code of its own, and the mods the host plays with. The host says it in the session's description
/// (<see cref="SessionDescription.Needs"/>), in the list entry of the LAN and of the lobby, and with the refusal of a player whose
/// content hash is another, so that player is told what is missing instead of that two numbers differ.
/// <para>
/// One text form (<see cref="ToText"/>) serves all of them: <c>1,&lt;guid&gt;,&lt;map hash&gt;,&lt;code&gt;,&lt;join hash&gt;,&lt;engine&gt;</c>, then
/// <c>,&lt;id&gt; &lt;version&gt; &lt;hash&gt;</c> per mod, the hashes cut to sixteen digits. A list entry with little room leaves out the last
/// mods and ends in <c>,+</c>.
/// </para>
/// </summary>
public sealed record RoomNeeds
{
    /// <summary>
    /// The most characters a list entry takes: the LAN's record holds 0x400 bytes with the game's and the map's name.
    /// </summary>
    public const int EntryLength = 700;

    const int HashDigits = 16;
    const string Form = "1";

    /// <summary>
    /// The map's name at the host; not part of the text form, the places that carry it have the name beside it.
    /// </summary>
    public string MapName { get; init; } = "";

    public NetGuid MapGuid { get; init; } = NetGuid.Empty;

    /// <summary>
    /// The first digits of the map's content hash (<see cref="MapRef.ContentHash"/>); empty for none.
    /// </summary>
    public string MapHash { get; init; } = "";

    /// <summary>
    /// The map runs code of its own, its mods' or its scripts': a player who does not allow it cannot join.
    /// </summary>
    public bool RunsCode { get; init; }

    /// <summary>
    /// The host's join hash (<see cref="NetSession.ContentHash(MatchIdentity)"/>).
    /// </summary>
    public int ContentHash { get; init; }

    /// <summary>
    /// The host's engine version.
    /// </summary>
    public string Engine { get; init; } = "";

    /// <summary>
    /// The mods of the host's match set that are not built in, the map's among them, with the first digits of their content hashes.
    /// </summary>
    public IReadOnlyList<(string Id, string Version, string Hash)> Mods { get; init; } = Array.Empty<(string, string, string)>();

    /// <summary>
    /// The host has more mods than <see cref="Mods"/> lists: the entry had no room for them.
    /// </summary>
    public bool Cut { get; init; }

    /// <summary>
    /// What a room on a map needs, with the mod set that is loaded (the map's); without a map, what this peer has.
    /// </summary>
    public static RoomNeeds Of(MatchIdentity identity, string mapName = "", NetGuid mapGuid = default, string mapHash = "", bool runsCode = false) => new()
    {
        MapName = mapName,
        MapGuid = mapGuid,
        MapHash = Short(mapHash),
        RunsCode = runsCode,
        ContentHash = NetSession.ContentHash(identity),
        Engine = identity.EngineVersion,
        Mods = (identity.ContentHashes ?? Array.Empty<(string, string)>())
            .Select(h => (h.Id, identity.Mods?.FirstOrDefault(m => m.Id == h.Id).Version ?? "", Short(h.Hash))).ToList(),
    };

    static string Short(string hash) => hash.Length > HashDigits ? hash[..HashDigits] : hash;

    /// <summary>
    /// Whether a map's content hash is the room's map's.
    /// </summary>
    public bool IsMap(string contentHash) => MapHash.Length == 0 || Short(contentHash) == MapHash;

    /// <summary>
    /// The mods the host plays with and <paramref name="own"/> does not have, has in another version or with other files, then those
    /// loaded here only (when the host's list is whole).
    /// </summary>
    public IReadOnlyList<ModDifference> Differences(RoomNeeds own)
    {
        var found = new List<ModDifference>();
        foreach (var (id, version, hash) in Mods)
        {
            var mine = own.Mods.FirstOrDefault(m => m.Id == id);
            if (mine.Id is null) found.Add(new(id, version, null));
            else if (mine.Version != version || mine.Hash != hash) found.Add(new(id, version, mine.Version));
        }
        if (!Cut)
            foreach (var (id, version, _) in own.Mods)
                if (!Mods.Any(m => m.Id == id)) found.Add(new(id, null, version));
        return found;
    }

    /// <summary>
    /// The text form, at most <paramref name="length"/> characters long.
    /// </summary>
    public string ToText(int length = int.MaxValue)
    {
        var text = new System.Text.StringBuilder(string.Join(',', Form, MapGuid.Value.ToString("N"), MapHash, RunsCode ? "1" : "0",
            ContentHash.ToString("x8", CultureInfo.InvariantCulture), Engine));
        bool cut = Cut;
        foreach (var (id, version, hash) in Mods)
        {
            var part = $",{id} {version} {hash}";
            if (text.Length + part.Length + 2 > length) { cut = true; break; }
            text.Append(part);
        }
        if (cut) text.Append(",+");
        return text.ToString();
    }

    /// <summary>
    /// Reads <see cref="ToText"/>'s form; null for anything else (a host of an earlier build, a damaged entry).
    /// </summary>
    public static RoomNeeds? Parse(string? text, string mapName = "")
    {
        var parts = (text ?? "").Split(',');
        if (parts.Length < 6 || parts[0] != Form || !Guid.TryParseExact(parts[1], "N", out var guid)
            || !int.TryParse(parts[4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hash)) return null;
        var mods = new List<(string, string, string)>();
        bool cut = false;
        foreach (var part in parts.Skip(6))
        {
            if (part == "+") { cut = true; continue; }
            var words = part.Split(' ');
            if (words.Length != 3 || !Sadk.Engine.Mods.ModManifest.IsValidId(words[0])) return null;
            mods.Add((words[0], words[1], words[2]));
        }
        return new RoomNeeds
        {
            MapName = mapName, MapGuid = new NetGuid(guid), MapHash = parts[2], RunsCode = parts[3] == "1", ContentHash = hash, Engine = parts[5],
            Mods = mods, Cut = cut,
        };
    }
}
