using Sadk.Net.TinCat;

namespace Sadk.Net.Lobby;

/// <summary>
/// Parsed <c>lobby/config/LobbySettings.ini</c> (<c>[LobbyServer]</c> <c>Host</c> and <c>Port</c>).
/// Never hardcodes a remote host address; callers read the file from VFS or user overrides.
/// </summary>
public sealed record LobbyServerConfig(string Host, int Port)
{
    /// <summary>Default VFS logical path of the lobby configuration file.</summary>
    public const string DefaultConfigPath = "lobby/config/LobbySettings.ini";

    /// <summary>Default TinCat main lobby port when omitted (<c>LOBBY_PORT = 7070</c>).</summary>
    public const int DefaultPort = 7070;

    /// <summary>Formats as <c>host:port</c> (or empty when <see cref="Host"/> is empty).</summary>
    public string FormatEndpoint() =>
        string.IsNullOrWhiteSpace(Host) ? "" : (Host.Contains(':') ? $"[{Host}]:{Port}" : $"{Host}:{Port}");

    /// <summary>
    /// Parses a user-entered <c>host</c>, <c>host:port</c>, or <c>[ipv6]:port</c> string into host and port
    /// (defaulting to <see cref="DefaultPort"/> when no port is specified).
    /// </summary>
    public static bool TryParseEndpoint(string? text, out string host, out int port)
    {
        host = "";
        port = DefaultPort;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = StripQuotes(text);

        if (s.StartsWith('['))
        {
            int close = s.IndexOf(']');
            if (close <= 1) return false;
            host = StripQuotes(s[1..close]);
            string rest = s[(close + 1)..].Trim();
            if (rest.Length == 0) return host.Length > 0;
            if (!rest.StartsWith(':') || !int.TryParse(rest[1..], out port) || port <= 0 || port > 65535) return false;
            return host.Length > 0;
        }

        int colon = s.LastIndexOf(':');
        if (colon > 0 && s.IndexOf(':') == colon)
        {
            host = StripQuotes(s[..colon]);
            if (!int.TryParse(StripQuotes(s[(colon + 1)..]), out port) || port <= 0 || port > 65535) return false;
            return host.Length > 0;
        }

        host = s;
        return host.Length > 0;
    }

    static string StripQuotes(string s) => s.Trim().Trim('"', '\'').Trim();

    /// <summary>Parses <c>[LobbyServer]</c> <c>Host</c> and <c>Port</c> from INI text.</summary>
    public static LobbyServerConfig Parse(string iniContent)
    {
        string host = "";
        int port = DefaultPort;
        bool inLobbyServer = false;

        using var reader = new StringReader(iniContent);
        string? raw;
        while ((raw = reader.ReadLine()) is not null)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inLobbyServer = string.Equals(line[1..^1].Trim(), "LobbyServer", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inLobbyServer) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string val = StripQuotes(line[(eq + 1)..]);
            if (string.Equals(key, "Host", StringComparison.OrdinalIgnoreCase))
                host = val;
            else if (string.Equals(key, "Port", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int p) && p > 0)
                port = p;
        }
        return new LobbyServerConfig(host, port);
    }

    /// <summary>Parses <c>LobbySettings.ini</c> from raw bytes using the TinCat wire encoding.</summary>
    public static LobbyServerConfig Parse(ReadOnlySpan<byte> bytes) =>
        Parse(TinCatConstants.WireEncoding.GetString(bytes));
}
