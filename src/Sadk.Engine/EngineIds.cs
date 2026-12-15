namespace Sadk.Engine;

/// <summary>
/// The engine's own ids: the owner name of what the engine itself defines (record kinds, systems and commands, intents,
/// asset loaders, options tabs) and its intents (mods.md §11a), which a mod emits, routes to or replaces by these names.
/// </summary>
[ModApi]
public static class EngineIds
{
    /// <summary>
    /// The owner of everything the engine defines.
    /// </summary>
    public const string Owner = "engine";

    /// <summary>
    /// The event of the game's start, of the return from the mods screen and of a set loaded for a map: a mod adds its menus and
    /// enters its first mode on it (for a map, the mode of the map is entered instead, <c>IntentBus.StartInto</c>).
    /// </summary>
    public const string Start = "engine.start";

    /// <summary>
    /// Quits the game (<c>code</c>: the exit code).
    /// </summary>
    public const string Quit = "engine.quit";

    /// <summary>
    /// Closes an overlay (<c>overlay</c>: its id).
    /// </summary>
    public const string Close = "engine.close";

    /// <summary>
    /// The mods screen.
    /// </summary>
    public const string Mods = "engine.mods";

    /// <summary>
    /// Switches the language (<c>code</c>: the language code).
    /// </summary>
    public const string Language = "engine.language";

    /// <summary>
    /// The engine's own mode when no mod's mode runs (<c>reason</c>: why).
    /// </summary>
    public const string Shell = "engine.shell";

    /// <summary>
    /// The options over any mode (<c>tab</c>: the tab shown first).
    /// </summary>
    public const string Options = "engine.options";

    /// <summary>
    /// The question before a map's code runs (docs/remake/map-editor.md §6.3), opened by the engine when a mode of the map is
    /// entered.
    /// </summary>
    public const string MapCode = "engine.mapcode";

    /// <summary>
    /// A message box over any mode (<c>title</c>, <c>text</c>: each a text key or a text).
    /// </summary>
    public const string Message = "engine.message";

    /// <summary>
    /// The question whether to install a newer release (<c>tag</c>: its tag; docs/development.md "Releases"), opened by the
    /// engine in the main menu when the game is a release and a newer one is out.
    /// </summary>
    public const string Update = "engine.update";
}
