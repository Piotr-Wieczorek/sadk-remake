using Godot;
using Sadk.Engine.Text;
using Sadk.Presentation.Text;

namespace Sadk.Game;

/// <summary>
/// The run's texts (docs/remake/assets.md §8): the engine's <see cref="TextService"/> over the game's file system,
/// published as <see cref="Locale.Current"/> and handed to every mod's context, and its Godot half
/// (<see cref="GodotTranslations"/>). The tables are read again whenever the mod set changes, since mods bring tables
/// of their own.
/// </summary>
public static class GameText
{
    static GodotTranslations? translations;

    public static TextService? Service { get; private set; }

    /// <summary>
    /// Starts the engine's own texts before the installation is known, for the screens that find and convert it: the
    /// engine layer's tables alone, in the player's language when the engine has a table for it, else the system's,
    /// else English. <see cref="Start"/> replaces them once the conversion is mounted.
    /// </summary>
    /// <param name="language">the player's choice (<c>--language</c> or <c>settings.xml</c>); may be empty</param>
    public static void StartEngine(string? language)
    {
        var code = new[] { language, OS.GetLocaleLanguage(), "en" }
            .FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && GameAssets.Vfs.Find($"game/language/{c.Trim().ToLowerInvariant()}/engine.txt") is not null)
            ?.Trim().ToLowerInvariant() ?? "en";
        translations?.Dispose();
        Service = new TextService(GameAssets.Vfs, code, code);
        Locale.Current = Service;
        translations = new GodotTranslations(Service);
        GD.Print($"texts: the engine's own in {code} until the installation is mounted");
    }

    /// <summary>
    /// Starts the texts once the converted installation is mounted.
    /// </summary>
    /// <param name="baseLanguage">the installation's language folder</param>
    /// <param name="language">the player's choice; the base language when null or empty</param>
    public static void Start(string baseLanguage, string? language)
    {
        translations?.Dispose();
        Service = new TextService(GameAssets.Vfs, baseLanguage, language);
        if (Service.BaseLanguage.Length == 0) GD.PrintErr("texts: the installation's language is not known and the converted tables do not name a single one; every key shows as itself");
        Locale.Current = Service;
        translations = new GodotTranslations(Service);
        GD.Print($"texts: language {Service.Language} (base {Service.BaseLanguage}); tables: {string.Join(", ", translations.Counts.Select(c => $"{c.Key} {c.Value}"))}");
    }

    /// <summary>
    /// Reads the tables again (after a mod set was loaded or unloaded).
    /// </summary>
    public static void Reload()
    {
        if (Service is null) return;
        Service.Reload();
        GD.Print($"texts: tables read again; {string.Join(", ", Service.Languages.Select(l => $"{l} {Service.GameTable(l).Count} keys"))}");
    }

    /// <summary>
    /// Switches the language; every translated control follows at once.
    /// </summary>
    public static void SetLanguage(string code) => Service?.SetLanguage(code);
}
