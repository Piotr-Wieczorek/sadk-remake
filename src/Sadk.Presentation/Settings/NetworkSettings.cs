using Sadk.Engine.Settings;

namespace Sadk.Presentation.Settings;

/// <summary>
/// The network options (<c>&lt;Network&gt;</c> of the game folder's <c>settings.xml</c>): the engine's, since the network session is
/// the engine's (<c>Sadk.Session</c>). The original's options panel sets the line in its group <c>!NETWORK</c>
/// (<c>cConnectionType</c>, frontend-screens.md §3.7).
/// </summary>
[SettingsSection("Network", "!engine.network")]
public sealed class NetworkSettings : SettingsSection
{
    /// <summary>
    /// The game's network settings (bound to the game folder's <c>settings.xml</c> at the start).
    /// </summary>
    public static NetworkSettings Current { get; } = new();

    /// <summary>
    /// <c>cConnectionType</c> (<c>UserProfile +0x94</c>, 0..4: none, modem, ISDN, DSL, LAN; 3 by default, S 00579c00): the line the
    /// network session tunes its sending to (network-session.md §3.5). Stored only: the remake has no network session yet.
    /// </summary>
    [Setting("connection", Min = 0, Max = 4)]
    public int ConnectionType { get; set; } = 3;
}
