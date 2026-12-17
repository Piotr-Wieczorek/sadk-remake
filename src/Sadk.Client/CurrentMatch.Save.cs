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
    public string MapName => Host?.World.View<IMapInfoView>() is { } info ? TranslationServer.Translate(info.Name).ToString() : "match";

    /// <summary>
    /// Writes the running match into the save folder, between two ticks (the handler runs from the input, outside the tick
    /// driver's advance; docs/remake/sim-boundary.md §9), also while paused: under <see cref="SaveParams.Name"/> made safe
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
    /// <see cref="SaveMatch"/> at once, from the caller's frame (the autosave of a network match writes the tick its driver stands
    /// at before it lets the ticks go on, docs/remake/multiplayer.md §9): the name as written, or null when nothing was written. In a
    /// network match each player's game writes its own copy; nobody else stops (the world is taken between two ticks).
    /// </summary>
    public string? SaveNow(string? saveName)
    {
        if (Host is not SimHost host) return null;
        // the busy cursor while the file is written (GameFile_Save S 005aa260 selects 1, then 0)
        using var busy = Sadk.Presentation.Ui.UiCursors.BusyWhile();
        try
        {
            var name = saveName is null ? DefaultSaveName(MapName, DateTime.Now) : SafeSaveName(saveName);
            // .aavx when a mod of the match changes the simulation (SimulationCatalog.ExtendedBy, World.SimulationPatches), .aav
            // otherwise; the name's file under the other extension goes, so a name stands for one save
            var extension = SaveGame.FileExtensionFor(host.World);
            var path = Path.Combine(SaveFolder, name + extension);
            host.SaveFile(path, MessageArchive.Target);
            foreach (var other in SaveGame.FileExtensions)
                if (other != extension && Path.Combine(SaveFolder, name + other) is var stale && File.Exists(stale)) File.Delete(stale);
            GD.Print($"core.game.save: tick {host.Clock.Tick} saved to {path}");
            Sadk.Presentation.Campaign.UserProfile.Current.LastSaveName = name;
            Saved?.Invoke(name);
            return name;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            GD.PrintErr($"core.game.save: {e.Message}");
            return null;
        }
    }
}

/// <summary>
/// The save's name (null: the default name; an empty name is written as it is, as the original's save panel does).
/// </summary>
public sealed record SaveParams(string? Name = null);
