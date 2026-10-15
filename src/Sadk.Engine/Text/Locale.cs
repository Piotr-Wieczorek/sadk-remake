namespace Sadk.Engine.Text;

/// <summary>
/// The game's text lookup from anywhere: a static front of the run's <see cref="TextService"/>, which the game (or a
/// headless runner) sets at start. Mods may also take the service from <c>ModContext.Text</c>.
/// <code><![CDATA[
/// var title = Locale.Fetch("!SINGLE PLAYER");   // "Einzelspieler"
/// var label = Locale.Localize(layoutText);      // a "!KEY" is looked up, other text stays
/// ]]></code>
/// <para>
/// Godot controls need no call at all: the presentation loads the same tables into Godot's <c>TranslationServer</c>, so a
/// <c>Button</c> whose text is <c>!EXIT</c> shows the translation and follows a language switch by itself. Fetch texts
/// only where no control translates them (a window title, a log line, a server message).
/// </para>
/// <para>
/// The name avoids <c>Engine</c>, which every client file that uses Godot already has (<c>Godot.Engine</c>).
/// </para>
/// </summary>
public static class Locale
{
    /// <summary>
    /// The run's text service; null before the game has set it, when every lookup returns the key.
    /// </summary>
    public static TextService? Current { get; set; }

    /// <summary>
    /// The player's language (the base language before the service exists: empty).
    /// </summary>
    public static string Language => Current?.Language ?? "";

    /// <summary>
    /// A game-scope text (<see cref="TextService.Fetch"/>): the player's language, the installation's, else the key.
    /// </summary>
    public static string Fetch(string key) => Current?.Fetch(key) ?? key;

    /// <summary>
    /// A text for a map's script or briefing (<see cref="TextService.FetchMap"/>).
    /// </summary>
    public static string FetchMap(string key) => Current?.FetchMap(key) ?? key;

    /// <summary>
    /// A layout's text: a <c>!KEY</c> is looked up, other text stays as it is.
    /// </summary>
    public static string Localize(string text) => Current?.Localize(text) ?? text;

    /// <summary>
    /// A file of the language folder, with the language's fallback (<see cref="TextService.LanguageFile"/>); only once the
    /// service exists.
    /// </summary>
    public static string LanguageFile(string relative) =>
        (Current ?? throw new InvalidOperationException("no text service yet")).LanguageFile(relative);
}
