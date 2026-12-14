using System.Text;
using Sadk.Net.TinCat;

namespace Sadk.Session.Net;

/// <summary>
/// The integer keys of <c>data/game/settings/network.ini</c> the LAN game reads, as <c>NComm_NetworkConfig_LoadFromIni</c>
/// S 0041ede0 reads them with <c>GetPrivateProfileIntA</c> (lan-and-transport.md §6.1, network-session.md §6) [known]:
/// <c>[Basics] gamePort</c> (the TCP port a host listens on and a client connects to by default), <c>[Broadcast]
/// broadcastPort</c> (the LAN search's UDP base port: a client binds it, a host binds the next) and <c>[Broadcast]
/// broadcastTimeout</c> (ms, one refresh cycle of the LAN list). A key the file does not have keeps the code default.
/// <para>
/// The lookup is <c>GetPrivateProfileIntA</c>'s: a section line is a line that starts with <c>[</c>; the first section of a
/// name (case-insensitive) is searched, in it the first key of the name; the value is its leading integer. The install's file
/// starts with a UTF-8 byte order mark directly before <c>[Basics]</c>, so that line is no section line and its
/// <c>gamePort = 5478</c> is not found: the effective port is the code default 5479 [live, 2026-10-14, network-session.md §6].
/// The bytes are read as Latin-1 so the mark stays three characters in front of the bracket, as the ANSI function sees it.
/// </para>
/// </summary>
public sealed record NetworkIni
{
    /// <summary>
    /// The file's logical path in the virtual file system.
    /// </summary>
    public const string FileName = "game/settings/network.ini";

    /// <summary>
    /// <c>[Basics] gamePort</c> (code default 5479, S 0041ede0).
    /// </summary>
    public int GamePort { get; init; } = TinCatConstants.DefaultGamePort;

    /// <summary>
    /// <c>[Broadcast] broadcastPort</c> (code default 6582, S 0041ede0): the client binds it, the host <c>+ 1</c>.
    /// </summary>
    public int BroadcastPort { get; init; } = TinCatConstants.DefaultBroadcastPort;

    /// <summary>
    /// <c>[Broadcast] broadcastTimeout</c> in ms (code default 10000, S 0041ede0): one refresh cycle of the LAN list.
    /// </summary>
    public int BroadcastTimeoutMs { get; init; } = TinCatConstants.DefaultBroadcastTimeoutMs;

    /// <summary>
    /// <c>[Reconnector]</c>: the waits of a host change (network-session.md §3.9, §6; code defaults S 0040a390).
    /// </summary>
    public ReconnectorTimes Reconnector { get; init; } = new();

    /// <summary>
    /// The values of the file's bytes <paramref name="bytes"/>, each key the file lacks at its code default.
    /// </summary>
    public static NetworkIni Parse(ReadOnlySpan<byte> bytes)
    {
        var lines = Encoding.Latin1.GetString(bytes).Split('\n');
        var d = new NetworkIni();
        return new NetworkIni
        {
            GamePort = GetInt(lines, "Basics", "gamePort", d.GamePort),
            BroadcastPort = GetInt(lines, "Broadcast", "broadcastPort", d.BroadcastPort),
            BroadcastTimeoutMs = GetInt(lines, "Broadcast", "broadcastTimeout", d.BroadcastTimeoutMs),
            Reconnector = new ReconnectorTimes
            {
                HostWaitForClients = GetFloat(lines, "Reconnector", "timeHostWaitForClients", "30.0"),
                ClientWaits = GetFloat(lines, "Reconnector", "timeClientWaits", "3.0"),
                ClientRetries = GetInt(lines, "Reconnector", "timesClientRetries", 5),
                ClientWaitsFailed = GetFloat(lines, "Reconnector", "timeClientWaitsFailed", "4.0"),
            },
        };
    }

    /// <summary>
    /// A float key as the original reads it (<c>GetPrivateProfileStringA</c> with a text fallback, then the C library's <c>atof</c>
    /// [inferred]): the value's leading number, 0 when it has none.
    /// </summary>
    public static double GetFloat(IReadOnlyList<string> lines, string section, string key, string fallback)
    {
        bool inSection = false, sectionSeen = false;
        string? text = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('['))
            {
                if (inSection) break;
                int close = line.IndexOf(']');
                var name = (close > 0 ? line[1..close] : line[1..]).Trim();
                inSection = !sectionSeen && name.Equals(section, StringComparison.OrdinalIgnoreCase);
                sectionSeen |= inSection;
                continue;
            }
            if (!inSection) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0 || !line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            text = line[(eq + 1)..];
            break;
        }
        return LeadingFloat(text ?? fallback);
    }

    static double LeadingFloat(string text)
    {
        var s = text.TrimStart();
        int end = 0;
        if (end < s.Length && s[end] is '-' or '+') end++;
        while (end < s.Length && (char.IsAsciiDigit(s[end]) || s[end] == '.')) end++;
        for (; end > 0; end--)
            if (double.TryParse(s.AsSpan(0, end), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v)) return v;
        return 0;
    }

    /// <summary>
    /// <c>GetPrivateProfileIntA(section, key, fallback)</c> over the file's lines: the first section of the name, its first key
    /// of the name, the value's leading integer (an optional sign, then digits; 0 when it has none).
    /// </summary>
    public static int GetInt(IReadOnlyList<string> lines, string section, string key, int fallback)
    {
        bool inSection = false, sectionSeen = false;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('['))
            {
                if (inSection) return fallback;
                int close = line.IndexOf(']');
                var name = (close > 0 ? line[1..close] : line[1..]).Trim();
                inSection = !sectionSeen && name.Equals(section, StringComparison.OrdinalIgnoreCase);
                sectionSeen |= inSection;
                continue;
            }
            if (!inSection) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0 || !line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            return LeadingInt(line[(eq + 1)..]);
        }
        return fallback;
    }

    static int LeadingInt(string text)
    {
        var s = text.TrimStart();
        int i = 0;
        bool negative = false;
        if (i < s.Length && s[i] is '-' or '+') negative = s[i++] == '-';
        long v = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i]) && v <= int.MaxValue) v = v * 10 + (s[i++] - '0');
        v = Math.Min(v, int.MaxValue);
        return (int)(negative ? -v : v);
    }
}

/// <summary>
/// <c>[Reconnector]</c> of <c>network.ini</c> (network-session.md §3.9, §6): how long a new host waits for the others, how long a
/// player waits before it rejoins, how often it tries and how long it waits after a failed try.
/// </summary>
public sealed record ReconnectorTimes
{
    /// <summary><c>timeHostWaitForClients</c> (s, 30.0).</summary>
    public double HostWaitForClients { get; init; } = 30.0;

    /// <summary><c>timeClientWaits</c> (s, 3.0).</summary>
    public double ClientWaits { get; init; } = 3.0;

    /// <summary><c>timesClientRetries</c> (5).</summary>
    public int ClientRetries { get; init; } = 5;

    /// <summary><c>timeClientWaitsFailed</c> (s, 4.0).</summary>
    public double ClientWaitsFailed { get; init; } = 4.0;
}
