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

    readonly SimHost? host;
    readonly CurrentMatch match = null!;
    readonly Messages.MessageStore messages = null!;
    readonly int local;
    readonly Action save = null!;
    readonly AutosaveTimer timer = new();

    public Autosave() { }

    /// <param name="host">the match's session</param>
    /// <param name="match">the match (whether a cinematic runs)</param>
    /// <param name="messages">the local player's message list</param>
    /// <param name="local">the local player</param>
    /// <param name="save">writes the save <see cref="SaveName"/></param>
    public Autosave(SimHost? host, CurrentMatch match, Messages.MessageStore messages, int local, Action save)
    {
        this.host = host;
        this.match = match;
        this.messages = messages;
        this.local = local;
        this.save = save;
        Name = "Autosave";
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Process(double delta)
    {
        if (host is null || match.CinematicOpen) return;
        float now = (float)(Time.GetTicksMsec() / 1000.0);
        if (!timer.Due(CoreGameSettings.AutosaveSeconds, host.Local, now)) return;
        messages.Post(new MessagePosted(local, MessageKey, MessageType, MapPos.None));
        save();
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
