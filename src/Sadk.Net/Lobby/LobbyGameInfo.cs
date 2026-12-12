using System.Globalization;

namespace Sadk.Net.Lobby;

/// <summary>
/// One hosted multiplayer game as reported by lobby message <c>170 GameServerData</c>
/// (<c>LobbyComm::GameServerInfo</c>, <c>UpdateFromDescriptor</c> S 0048da70; <c>docs/sim/match-setup-room.md</c> §2.4) [known].
/// </summary>
public sealed class LobbyGameInfo
{
    public uint ServerId { get; set; }
    public uint OwnerId { get; set; }
    public string Name { get; set; } = "";
    public string MapName { get; set; } = "";
    public string Category { get; set; } = "Multiplayer";
    public string Description { get; set; } = "";
    public string Ip { get; set; } = "";
    public uint Port { get; set; }
    public bool PasswordRequired { get; set; }
    public byte ServerType { get; set; }
    public byte ServerSubtype { get; set; }
    public string Version { get; set; } = "";
    public bool Hardcore { get; set; }
    public bool Running { get; set; }
    public byte GameMode { get; set; }
    public int BuildVersion { get; set; }
    public int StartResources { get; set; }
    public int WinCondition { get; set; }
    public int FogOfWar { get; set; }
    public int Wager { get; set; }
    public int Occupied { get; set; }
    public int MaxPlayers { get; set; }
    public int HumanPlayers { get; set; }
    public int AiPlayers { get; set; }
    public IReadOnlyList<string> PlayerNames { get; set; } = Array.Empty<string>();

    /// <summary>
    /// What a remake's room needs of a player, in its host's text (<c>Sadk.Session.Net.RoomNeeds</c>): the description's last part, when
    /// it starts with <see cref="NeedsMark"/>; empty for a game that does not say.
    /// </summary>
    public string Needs { get; set; } = "";

    /// <summary>
    /// What the description's part with <see cref="Needs"/> starts with; the original's descriptions have no such part.
    /// </summary>
    public const string NeedsMark = "needs:";

    /// <summary>Whether at least one slot is still open (<c>Occupied &lt; MaxPlayers</c>).</summary>
    public bool CanJoin => Occupied < MaxPlayers;

    /// <summary>
    /// Builds the pipe-separated description string (<c>LobbyServerList_BuildGameDescription</c> S 0046a850;
    /// <c>docs/sim/match-setup-room.md</c> §2.4):
    /// <c>&lt;buildVersion&gt;|&lt;startResources&gt;|&lt;winCondition&gt;|&lt;fogOfWar&gt;|&lt;wager&gt;|&lt;name1&gt;|...</c>; a remake's
    /// room adds what it needs of a player as the last part (<see cref="Needs"/>).
    /// </summary>
    public static string BuildDescription(
        int buildVersion,
        int startResources,
        int winCondition,
        int fogOfWar,
        uint wager,
        IEnumerable<string> humanPlayerNames,
        string needs = "")
    {
        var parts = new List<string>
        {
            buildVersion.ToString(CultureInfo.InvariantCulture),
            startResources.ToString(CultureInfo.InvariantCulture),
            winCondition.ToString(CultureInfo.InvariantCulture),
            fogOfWar.ToString(CultureInfo.InvariantCulture),
            wager.ToString(CultureInfo.InvariantCulture),
        };
        foreach (var n in humanPlayerNames)
            if (!string.IsNullOrEmpty(n)) parts.Add(n);
        if (needs.Length > 0) parts.Add(NeedsMark + needs);
        return string.Join('|', parts);
    }

    /// <summary>
    /// Parses the pipe-separated description string (<c>ParseDescriptionData</c> S 0048d810).
    /// Requires at least 6 tokens (five numeric fields + at least one player name); returns false otherwise.
    /// </summary>
    public bool TryParseDescription(string? description)
    {
        if (string.IsNullOrEmpty(description)) return false;
        var tokens = description.Split('|');
        if (tokens.Length < 6) return false;
        BuildVersion = ParseAtol(tokens[0]);
        StartResources = ParseAtol(tokens[1]);
        WinCondition = ParseAtol(tokens[2]);
        FogOfWar = ParseAtol(tokens[3]);
        Wager = ParseAtol(tokens[4]);
        bool says = tokens.Length > 6 && tokens[^1].StartsWith(NeedsMark, StringComparison.Ordinal);
        Needs = says ? tokens[^1][NeedsMark.Length..] : "";
        PlayerNames = tokens.Skip(5).SkipLast(says ? 1 : 0).ToArray();
        return true;
    }

    /// <summary>
    /// Populates fields from a decoded NETMSG <c>170 GameServerData</c> property bag (<c>UpdateFromDescriptor</c> S 0048da70).
    /// </summary>
    public static LobbyGameInfo FromGameServerData(IReadOnlyDictionary<string, object?> fields)
    {
        var info = new LobbyGameInfo();
        info.UpdateFromGameServerData(fields);
        return info;
    }

    /// <summary>Updates this entry in place from a decoded NETMSG <c>170 GameServerData</c> property bag.</summary>
    public void UpdateFromGameServerData(IReadOnlyDictionary<string, object?> fields)
    {
        ServerId = GetUInt32(fields, "server_id");
        OwnerId = GetUInt32(fields, "owner_id");
        Name = GetString(fields, "name");
        Description = GetString(fields, "description");
        Ip = GetString(fields, "ip");
        Port = GetUInt32(fields, "port");
        PasswordRequired = GetBool(fields, "password_required");
        ServerType = GetByte(fields, "server_type");
        ServerSubtype = GetByte(fields, "server_subtype");
        Version = GetString(fields, "version");
        MaxPlayers = GetUInt16(fields, "max_players");
        HumanPlayers = GetUInt16(fields, "max_spectators");
        AiPlayers = GetUInt16(fields, "ai_players");
        // S 0048da70: occupied = max_spectators + ai_players
        Occupied = HumanPlayers + AiPlayers;
        GameMode = GetByte(fields, "game_mode");
        Hardcore = GetBool(fields, "hardcore");
        MapName = GetString(fields, "map");
        Running = GetBool(fields, "running");
        Category = "Multiplayer";
        TryParseDescription(Description);
    }

    static int ParseAtol(string s)
    {
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) { neg = s[i] == '-'; i++; }
        long acc = 0;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') { acc = acc * 10 + (s[i] - '0'); i++; }
        return unchecked((int)(neg ? -acc : acc));
    }

    static uint GetUInt32(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null ? Convert.ToUInt32(v, CultureInfo.InvariantCulture) : 0u;
    static ushort GetUInt16(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null ? Convert.ToUInt16(v, CultureInfo.InvariantCulture) : (ushort)0;
    static byte GetByte(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null ? Convert.ToByte(v, CultureInfo.InvariantCulture) : (byte)0;
    static bool GetBool(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null && Convert.ToBoolean(v, CultureInfo.InvariantCulture);
    static string GetString(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is string s ? s : "";
}
