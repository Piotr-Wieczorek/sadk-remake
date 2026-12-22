using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The quick save and the quick load, the remake's own (the original saves and loads only through its load and save panel,
/// save-format.md §3.7): the save key (<see cref="CurrentMatch.SaveAction"/>, F5) writes the running match as the save
/// <see cref="SaveName"/> through <c>core.game.save</c>, overwriting the last one as the autosave does, and once it is written
/// (<see cref="CurrentMatch.Saved"/>) posts <see cref="SavedKey"/> to the local player's message list; the load key
/// (<see cref="CurrentMatch.QuickLoadAction"/>, F9) starts that save as the load panel starts a save (<see cref="Hud.LoadSavePanel.LoadIntent"/>, with the match's way back), or
/// posts <see cref="NoneKey"/> when there is none. The save also in a network match (each player's game writes its own copy,
/// docs/remake/multiplayer.md §9), the load only in an offline session; both only when the game screen takes the key (<see cref="CurrentMatch.TakesKey"/>). The message is posted after the save, so the save holds only the
/// original's messages.
/// </summary>
public sealed partial class QuickSave : Node
{
    /// <summary>
    /// The quick save's name in the save folder.
    /// </summary>
    public const string SaveName = "Quicksave";

    /// <summary>
    /// The message posted after a quick save.
    /// </summary>
    public const string SavedKey = "!core.game.quicksave.saved";

    /// <summary>
    /// The message posted when the load key finds no quick save.
    /// </summary>
    public const string NoneKey = "!core.game.quickload.none";

    /// <summary>
    /// The messages' type (the autosave's, 8).
    /// </summary>
    public const int MessageType = Autosave.MessageType;

    readonly IMatchHost? host;
    readonly CurrentMatch match = null!;
    readonly Messages.MessageStore messages = null!;
    readonly IntentEmitter intents = null!;
    readonly int local;
    readonly string? back;

    public QuickSave() { }

    /// <param name="host">the match's host (whether the session is local)</param>
    /// <param name="match">the match (which keys the game screen takes)</param>
    /// <param name="messages">the local player's message list</param>
    /// <param name="intents">where the save and the load go</param>
    /// <param name="local">the local player</param>
    /// <param name="back">the match's way back, kept by the loaded match</param>
    public QuickSave(IMatchHost? host, CurrentMatch match, Messages.MessageStore messages, IntentEmitter intents, int local, string? back)
    {
        this.host = host;
        this.match = match;
        this.messages = messages;
        this.intents = intents;
        this.local = local;
        this.back = back;
        Name = "QuickSave";
        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>
    /// The quick save's file (<c>.aav</c> or <c>.aavx</c>, <see cref="SaveGame.Find"/>), or null when there is none.
    /// </summary>
    public static string? SavePath => SaveGame.Find(CurrentMatch.SaveFolder, SaveName);

    public override void _EnterTree() => match.Saved += Written;

    public override void _ExitTree() => match.Saved -= Written;

    // the save handler wrote a save: the quick save's message
    void Written(string name)
    {
        if (name == SaveName) messages.Post(new MessagePosted(local, SavedKey, MessageType, MapPos.None));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        bool save = e.IsActionPressed(InputActions.Name(CurrentMatch.SaveAction)),
             load = !save && e.IsActionPressed(InputActions.Name(CurrentMatch.QuickLoadAction));
        if (!save && !load) return;
        GetViewport().SetInputAsHandled();
        if (host is null || !match.TakesKey(save ? CurrentMatch.SaveAction : CurrentMatch.QuickLoadAction)) return;
        if (save)
        {
            intents.Emit(CurrentMatch.SaveAction, ("name", SaveName));
            return;
        }
        // the quick load only offline: a running network match loads no save (docs/remake/multiplayer.md §9)
        if (!host.Local) return;
        if (SavePath is not { } path)
        {
            messages.Post(new MessagePosted(local, NoneKey, MessageType, MapPos.None));
            return;
        }
        intents.Emit(Hud.LoadSavePanel.LoadIntent(path, back));
    }
}
