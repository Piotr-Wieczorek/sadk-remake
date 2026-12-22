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
    [ModApi(Since = "0.4")]
    public static string Language => Current?.Language ?? "";

    /// <summary>
    /// A game-scope text (<see cref="TextService.Fetch"/>): the player's language, the installation's, else the key.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static string Fetch(string key) => Current?.Fetch(key) ?? key;

    /// <summary>
    /// A game-scope text with values put in for its <c>{0}</c>, <c>{1}</c>, … (.NET composite formatting, numbers in the
    /// player's language: <c>{0:F1}</c> is 1.3 in English and 1,3 in German), for texts that carry numbers or names:
    /// <code><![CDATA[
    /// // mymod.txt:  !mymod.found	{0} maps found
    /// status.Text = Locale.Format("!mymod.found", maps.Count);
    /// ]]></code>
    /// A table text whose braces do not fit the values is shown unformatted rather than failing.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static string Format(string key, params object?[] values)
    {
        var text = Fetch(key);
        try { return string.Format(Culture(), text, values); }
        catch (FormatException) { return text; }
    }

    // the language's number format; the invariant one for a language .NET does not know
    static System.Globalization.CultureInfo Culture()
    {
        try { return Language.Length == 0 ? System.Globalization.CultureInfo.InvariantCulture : System.Globalization.CultureInfo.GetCultureInfo(Language); }
        catch (System.Globalization.CultureNotFoundException) { return System.Globalization.CultureInfo.InvariantCulture; }
    }

    /// <summary>
    /// A text for a map's script or briefing (<see cref="TextService.FetchMap"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static string FetchMap(string key) => Current?.FetchMap(key) ?? key;

    /// <summary>
    /// A layout's text: a <c>!KEY</c> is looked up, other text stays as it is.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static string Localize(string text) => Current?.Localize(text) ?? text;

    /// <summary>
    /// A file of the language folder, with the language's fallback (<see cref="TextService.LanguageFile"/>); only once the
    /// service exists.
    /// </summary>
    public static string LanguageFile(string relative) =>
        (Current ?? throw new InvalidOperationException("no text service yet")).LanguageFile(relative);
}
