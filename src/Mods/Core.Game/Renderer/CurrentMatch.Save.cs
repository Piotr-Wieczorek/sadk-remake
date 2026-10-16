using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

public sealed partial class CurrentMatch
{
    /// <summary>
    /// The input action of the save key (the remake's own: the original saves only through its load and save panel,
    /// save-format.md §3.7); it emits <c>core.game.save</c>.
    /// </summary>
    public const string SaveAction = "core.game.save";

    /// <summary>
    /// The save key with its default key (F5), rebindable in <c>settings.xml &lt;Input&gt;</c>.
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> SaveActions => new (string, InputEvent[])[]
    {
        (SaveAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.F5 } }),
    };

    /// <summary>
    /// The folder the game's saves go into: <c>saves</c> in the user's data folder (<see cref="UserData.Root"/>, where the
    /// settings and the logs are), as the original's <c>&lt;My Documents&gt;\SAdK\saves\</c> (save-format.md §2.6).
    /// </summary>
    public static string SaveFolder => Path.Combine(UserData.Root, "saves");

    /// <summary>
    /// The original's default save name (<c>SaveGame_BuildDefaultSaveName</c> S 0060dd90): the local time as
    /// <c>YYYY-MM-DD hh-mm-ss</c> and the map's name, with each of <c>* / : &lt; &gt; ? \</c> replaced by <c>_</c> as
    /// <c>GameFile_Save</c> S 005aa260 does.
    /// </summary>
    public static string DefaultSaveName(string mapName, DateTime now)
    {
        var name = $"{now:yyyy-MM-dd HH-mm-ss} {mapName}";
        foreach (char c in "*/:<>?\\") name = name.Replace(c, '_');
        return name;
    }

    /// <summary>
    /// Writes the running match into the save folder under the default name, between two ticks (the handler runs from the
    /// input, outside the tick driver's advance; docs/remake/sim-boundary.md §9). Also while paused.
    /// </summary>
    [Handler("core.game.save")]
    void SaveMatch()
    {
        if (Host is not SimHost host) return;
        try
        {
            var map = host.World.TryGetSystem<MapSystem>(out var ms) ? ms.Info.Name : "match";
            var path = Path.Combine(SaveFolder, DefaultSaveName(map, DateTime.Now) + SaveGame.FileExtension);
            host.SaveFile(path);
            GD.Print($"core.game.save: tick {host.World.Tick} saved to {path}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            GD.PrintErr($"core.game.save: {e.Message}");
        }
    }
}
