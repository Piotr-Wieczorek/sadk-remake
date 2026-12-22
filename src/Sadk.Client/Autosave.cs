using Godot;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The autosave of a match (<c>nGame::Autosave</c>, app-shell.md §3.9; reset with every world build, <c>BuildWorld</c>
/// S 00784d40): every frame in real time, also while the game is paused or stopped (<c>nGame::System::Update</c> S 00780d20 ticks
/// it, but not while a cinematic runs), <c>Autosave::Update</c> S 0078b040: only in an offline session (network role 0) and with
/// an interval (core.game's user setting <see cref="CoreGameSettings.AutosaveName"/>, the options' <c>cAutosave</c>) that is not
/// 0; its first call only stores the time; afterwards, once the time since the last save is greater than the interval (the
/// interval as an unsigned number in single precision), it posts <c>!Autosave...</c> (message type 8) to the local player's
/// list, stores the time and writes the save <c>Autosave</c> (<c>nGame_Autosave_WriteSave</c> S 0078af30, <c>GameFile_Save(0x6e,
/// "Autosave")</c> again offline only; the name is the global S 0087e920, the literal S 007eaac8).
/// <para>
/// In a network match (the remake's, docs/remake/multiplayer.md §9; the mpsave mod's rule for the original) every game saves after
/// the same ticks instead: the host's interval in seconds of game time (<see cref="Sadk.Session.Net.NetSession.AutosaveSeconds"/>)
/// as ticks, the driver's gate (<see cref="SimHost.SaveEvery"/>) holds the world after each multiple of it, and this node writes
/// <see cref="NetworkName"/> into the player's own saves folder before the ticks go on, so whoever hosts the match again has the
/// file; the newest <see cref="NetworkKeep"/> of them stay. Also while a cinematic runs: the gate holds the ticks until the save
/// is taken.
/// </para>
/// </summary>
public sealed partial class Autosave : Node
{
    /// <summary>
    /// The save's name (S 007eaac8).
    /// </summary>
    public const string SaveName = "Autosave";

    /// <summary>
    /// The message posted (S 0078b040).
    /// </summary>
    public const string MessageKey = "!Autosave...";

    /// <summary>
    /// The message's type (the first argument of <c>PlayerMessages_SendToPlayer</c>, 8).
    /// </summary>
    public const int MessageType = 8;

    /// <summary>
    /// The beginning of a network match's autosave names (<see cref="NetworkName"/>).
    /// </summary>
    public const string NetworkPrefix = "Autosave ";

    /// <summary>
    /// How many network autosaves stay (the mpsave mod's <c>AutosaveKeep</c> default), by write time, of any match.
    /// </summary>
    public const int NetworkKeep = 6;

    /// <summary>
    /// A network match's autosave name: <see cref="NetworkPrefix"/>, the map's name and the game time of the state as
    /// <c>&lt;h&gt;h&lt;mm&gt;</c> (the mpsave mod's <c>mpsave_auto &lt;map&gt; &lt;h&gt;h&lt;mm&gt;</c>); a save of the same name
    /// from an earlier match is replaced.
    /// </summary>
    public static string NetworkName(string mapName, int tick, double tickSeconds)
    {
        long minutes = (long)Math.Floor(tick * tickSeconds / 60.0);
        return $"{NetworkPrefix}{mapName} {minutes / 60}h{minutes % 60:00}";
    }

    /// <summary>
    /// Deletes all but the newest <paramref name="keep"/> network autosaves (<see cref="NetworkPrefix"/>) of a folder, by write time.
    /// </summary>
    public static void Prune(string folder, int keep)
    {
        if (!Directory.Exists(folder)) return;
        var old = SaveGame.FileExtensions.SelectMany(e => Directory.GetFiles(folder, NetworkPrefix + "*" + e))
            .OrderByDescending(File.GetLastWriteTimeUtc).Skip(keep);
        foreach (var file in old) File.Delete(file);
    }

    readonly IMatchHost? host;
    readonly Func<IMatchDriver?> driver = null!;
    readonly CurrentMatch match = null!;
    readonly Messages.MessageStore messages = null!;
    readonly int local;
    readonly Action<string, int?> save = null!;
    // the tick of the network save asked for last (the ticks go on when the world is captured)
    int asked = -1;
    readonly AutosaveTimer timer = new();

    public Autosave() { }

    /// <param name="host">the match's host</param>
    /// <param name="driver">the match's driver service (<see cref="IMatchDriver.SaveDue"/>), asked for when the autosave looks</param>
    /// <param name="match">the match (whether a cinematic runs)</param>
    /// <param name="messages">the local player's message list</param>
    /// <param name="local">the local player</param>
    /// <param name="save">asks for the save of the name; with a tick, the save every game of a network match takes after that
    /// tick (<see cref="IMatchDriver.SaveDue"/>)</param>
    public Autosave(IMatchHost? host, Func<IMatchDriver?> driver, CurrentMatch match, Messages.MessageStore messages, int local, Action<string, int?> save)
    {
        this.host = host;
        this.driver = driver;
        this.match = match;
        this.messages = messages;
        this.local = local;
        this.save = save;
        Name = "Autosave";
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (host is null) return;
        if (!host.Local)
        {
            // the world stands after the tick until its save is captured (the save's gate lets the ticks go on)
            if (driver()?.SaveDue is not int due || due == asked) return;
            asked = due;
            messages.Post(new MessagePosted(local, MessageKey, MessageType, MapPos.None));
            save(NetworkName(match.MapName, due, host.Clock.TickInterval), due);
            return;
        }
        if (match.CinematicOpen) return;
        float now = (float)(Time.GetTicksMsec() / 1000.0);
        if (!timer.Due(CoreGameSettings.AutosaveSeconds, host.Local, now)) return;
        messages.Post(new MessagePosted(local, MessageKey, MessageType, MapPos.None));
        save(SaveName, null);
    }

    public override void _EnterTree()
    {
        if (match is not null) match.Saved += Written;
    }

    public override void _ExitTree()
    {
        if (match is not null) match.Saved -= Written;
    }

    // a network autosave stands: the older ones beyond the newest few go
    void Written(string name)
    {
        if (!name.StartsWith(NetworkPrefix, StringComparison.Ordinal)) return;
        try { Prune(CurrentMatch.SaveFolder, NetworkKeep); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PrintErr($"core.game.autosave: {e.Message}"); }
    }
}

/// <summary>
/// <c>nGame::Autosave::Update</c> S 0078b040 as a rule: the time of the last save (<c>+0xc</c>, 0 after a world build) and when the
/// next is due.
/// </summary>
public sealed class AutosaveTimer
{
    /// <summary>
    /// The time stored by the first call or the last save; 0 for none.
    /// </summary>
    public float LastSave { get; private set; }

    /// <summary>
    /// Whether a save is due at <paramref name="now"/> (the frame timer's total seconds): nothing without an interval or in a
    /// network session; the first call stores the time; then due when the interval (unsigned, as a float) is less than the time
    /// since the last, which then becomes now.
    /// </summary>
    public bool Due(int intervalSeconds, bool offline, float now)
    {
        if (intervalSeconds == 0 || !offline) return false;
        if (LastSave == 0f)
        {
            LastSave = now;
            return false;
        }
        float interval = intervalSeconds;
        if (intervalSeconds < 0) interval += 4294967296f;
        if (!(interval < now - LastSave)) return false;
        LastSave = now;
        return true;
    }
}
