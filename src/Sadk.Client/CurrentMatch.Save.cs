using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

public sealed partial class CurrentMatch
{
    /// <summary>
    /// The input action of the quick save key (the remake's own: the original saves only through its load and save panel,
    /// save-format.md §3.7; <see cref="QuickSave"/>), and the intent that writes a save.
    /// </summary>
    public const string SaveAction = "core.game.save";

    /// <summary>
    /// The input action of the quick load key (the remake's own, <see cref="QuickSave"/>).
    /// </summary>
    public const string QuickLoadAction = "core.game.quickload";

    /// <summary>
    /// The quick save and quick load keys with their default keys (F5, F9), rebindable in <c>settings.xml &lt;Input&gt;</c>.
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> SaveActions => new (string, InputEvent[])[]
    {
        (SaveAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.F5 } }),
        (QuickLoadAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.F9 } }),
    };

    /// <summary>
    /// A save was written (<see cref="SaveMatch"/>): its name as written.
    /// </summary>
    public event Action<string>? Saved;

    /// <summary>
    /// The folder the game's saves go into: <c>saves</c> in the user's data folder (<see cref="UserData.Root"/>, where the
    /// settings and the logs are), as the original's <c>&lt;My Documents&gt;\SAdK\saves\</c> (save-format.md §2.6).
    /// </summary>
    public static string SaveFolder => Path.Combine(UserData.Root, "saves");

    /// <summary>
    /// The original's default save name (<c>SaveGame_BuildDefaultSaveName</c> S 0060dd90, the save panel's edit line): the
    /// local time as <c>YYYY-MM-DD hh-mm-ss</c> (each field after the year two digits) and the map's name as given (the
    /// caller translates it: the original passes it through the text tables).
    /// </summary>
    public static string DefaultSaveText(string mapName, DateTime now) => $"{now:yyyy-MM-dd HH-mm-ss} {mapName}";

    /// <summary>
    /// The default save name as written (<see cref="DefaultSaveText"/>, made safe by <see cref="SafeSaveName"/> as
    /// <c>GameFile_Save</c> S 005aa260 does).
    /// </summary>
    public static string DefaultSaveName(string mapName, DateTime now) => SafeSaveName(DefaultSaveText(mapName, now));

    /// <summary>
    /// A save's name as <c>GameFile_Save</c> S 005aa260 writes it: each of <c>* / : &lt; &gt; ? \</c> replaced by <c>_</c>.
    /// </summary>
    public static string SafeSaveName(string name)
    {
        foreach (char c in "*/:<>?\\") name = name.Replace(c, '_');
        return name;
    }

    /// <summary>
    /// The map's name of the running match, translated (a text key in the original's maps), which the default save name ends
    /// in (S 0060dd90).
    /// </summary>
    public string MapName => MapInfo is { Name: { Length: > 0 } name } ? TranslationServer.Translate(name).ToString() : "match";

    /// <summary>
    /// Writes the running match into the save folder, as it stands between two ticks (docs/remake/sim-boundary.md §9), also
    /// while paused: under <see cref="SaveParams.Name"/> made safe
    /// (<see cref="SafeSaveName"/>; the save panel's, <c>GameFile_Save(0x6e, name)</c> S 005aa260; the autosave's and the quick
    /// save's), or under the default name without one; with the local player's message list (<see cref="MessageArchive"/>, §7).
    /// The file is <c>.aav</c>, or <c>.aavx</c> when a mod of the match changes the simulation (<see cref="SaveGame.FileExtensionFor(Sadk.Engine.Simulation.World)"/>);
    /// the name's file under the other extension is removed.
    /// <para>
    /// The busy cursor shows while the file is written (<see cref="Sadk.Presentation.Ui.UiCursors.BusyWhile"/>, S 005aa260).
    /// A written save becomes the profile's last save (<c>UserProfile::SetLastSaveName</c> S 00579d60, called from S 005aa478
    /// offline and as the host; the remake records every save, a network match's too: the main menu's <c>BtContinue</c> loads it
    /// offline, with the other humans as computer players, docs/remake/multiplayer.md §9).
    /// </para>
    /// </summary>
    [Handler("core.game.save")]
    void SaveMatch(SaveParams p) => SaveNow(p.Name);

    /// <summary>
    /// The intent with which the host of a network match loads a save into the running match (the match menu's <c>!Load</c> there,
    /// docs/remake/multiplayer.md §9).
    /// </summary>
    public const string LoadIntoMatchAction = "core.game.net.load";

    /// <summary>
    /// <c>core.game.net.load {path}</c>: the save file at the path loaded into the running network match by its host
    /// (<see cref="MatchView.LoadIntoMatch"/>): every player is held, the host's match is built again from the save and every player's
    /// from the host's loaded world. Nothing happens outside a network match or on a player who does not host it but a message.
    /// </summary>
    [Handler("core.game.net.load")]
    void LoadIntoMatch(LoadIntoMatchParams p)
    {
        if (p.Path is { Length: > 0 } path) View.Target?.LoadIntoMatch(path);
    }

    /// <summary>
    /// <see cref="SaveMatch"/>, asked for from the caller's frame: the name the save is written under, or null when none could be
    /// asked for. The simulation's thread captures the world between two ticks and a worker writes the file
    /// (<see cref="SimHost.RequestSave"/>, docs/remake/sim-boundary.md §9), so neither the frame nor a tick waits for the disk;
    /// when the file stands, the name's file under the other extension goes, the save becomes the profile's last and
    /// <see cref="Saved"/> tells it. In a network match each player's game writes its own copy; the autosave every game takes
    /// after the same tick names that tick as <paramref name="gate"/>, and the ticks go on once the world is captured
    /// (docs/remake/multiplayer.md §9).
    /// </summary>
    public string? SaveNow(string? saveName, int? gate = null)
    {
        if (Host is not SimHost host) return null;
        // the busy cursor until the file is written (GameFile_Save S 005aa260 selects 1, then 0)
        var busy = Sadk.Presentation.Ui.UiCursors.BusyWhile();
        var name = saveName is null ? DefaultSaveName(MapName, DateTime.Now) : SafeSaveName(saveName);
        // .aavx when a mod of the match changes the simulation (SimulationCatalog.ExtendedBy, World.SimulationPatches), .aav
        // otherwise; the name's file under the other extension goes, so a name stands for one save
        var extension = SaveGame.FileExtensionFor(host.World);
        var path = Path.Combine(SaveFolder, name + extension);
        host.RequestSave(path, MessageArchive.Target, ticket =>
        {
            using (busy) Written(ticket, name, extension);
        }, gate);
        return name;
    }

    // a save asked for is complete, or failed
    void Written(SaveTicket ticket, string name, string extension)
    {
        if (ticket.Error is { } error)
        {
            GD.PrintErr($"core.game.save: {error.Message}");
            return;
        }
        try
        {
            foreach (var other in SaveGame.FileExtensions)
                if (other != extension && Path.Combine(SaveFolder, name + other) is var stale && File.Exists(stale)) File.Delete(stale);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PrintErr($"core.game.save: {e.Message}");
        }
        GD.Print($"core.game.save: tick {ticket.Tick} saved to {ticket.Path}");
        Sadk.Presentation.Campaign.UserProfile.Current.LastSaveName = name;
        Saved?.Invoke(name);
    }
}

/// <summary>
/// The save's name (null: the default name; an empty name is written as it is, as the original's save panel does).
/// </summary>
public sealed record SaveParams(string? Name = null);

/// <summary>
/// The save file the host loads into the running network match.
/// </summary>
public sealed record LoadIntoMatchParams(string? Path = null);
