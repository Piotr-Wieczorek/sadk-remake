using System.Text.RegularExpressions;

namespace Sadk.Engine.Text;

/// <summary>
/// The key hint at the end of one of the original's tooltips: the original writes the key of an element's hotkey into its
/// text as a trailing parenthesis (<c>Statistiken (S)</c>, <c>Toggle building sites on/off (Space)</c>). The remake's keys are
/// rebindable, so the hint is replaced by the keys bound now, or removed when none is. The text itself stays the original's.
/// <code><![CDATA[
/// KeyHints.Apply("Statistics (S)", new[] { "F5" });         // "Statistics (F5)"
/// KeyHints.Apply("Statistics (S)", Array.Empty<string>());  // "Statistics"
/// KeyHints.Apply("Statistics", new[] { "F5" });             // "Statistics": no hint to replace
/// ]]></code>
/// </summary>
public static partial class KeyHints
{
    [GeneratedRegex(@"\s*\([^()]*\)\s*$")]
    private static partial Regex Trailing();

    /// <summary>
    /// <paramref name="text"/> with its trailing parenthesis replaced by <paramref name="keys"/> (joined by <c>, </c>), or
    /// without it when there are no keys; a text that does not end in a parenthesis is returned as it is.
    /// </summary>
    public static string Apply(string text, IReadOnlyList<string> keys)
    {
        var m = Trailing().Match(text);
        if (!m.Success) return text;
        var head = text[..m.Index];
        return keys.Count == 0 ? head : $"{head} ({string.Join(", ", keys)})";
    }
}
