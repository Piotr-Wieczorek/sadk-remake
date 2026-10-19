using System.Text;
using Godot;

namespace Sadk.Presentation.Ui;

/// <summary>
/// Breaks Godot's plain tooltips into lines of at most <see cref="MaxEms"/> times their font size, so a long hint (the
/// options' <c>.tip</c> texts) stays on the screen: Godot's own tooltip is one line that does not wrap, and no setting or
/// theme item changes that. Godot shows a <c>TooltipText</c> as a <c>Label</c> of the theme variation <c>TooltipLabel</c>
/// in a <c>PopupPanel</c>; <see cref="Install"/> catches that label as it enters the tree, before the panel takes its size
/// from it, and replaces its text by the translated text with line breaks. The text is translated here (<c>Atr</c>, the
/// owner's translation mode), so a tooltip given as a key still follows the language; the label then shows the result as
/// it is. Tooltips a control makes itself (<c>_MakeCustomTooltip</c>) and the game's own tips are left alone.
/// </summary>
public static class TooltipWrap
{
    /// <summary>
    /// The widest line, in multiples of the tooltip font's size (about 60 characters).
    /// </summary>
    public const float MaxEms = 32f;

    /// <summary>
    /// Wraps every plain tooltip shown under <paramref name="tree"/> from now on.
    /// </summary>
    public static void Install(SceneTree tree) => tree.NodeAdded += OnNodeAdded;

    static void OnNodeAdded(Node node)
    {
        if (node is not Label { ThemeTypeVariation: var variation } label || variation != "TooltipLabel" || label.GetParent() is not PopupPanel)
            return;
        var font = label.GetThemeFont("font");
        int size = label.GetThemeFontSize("font_size");
        if (font is null || size <= 0) return;
        string text = label.Atr(label.Text);
        label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
        label.Text = Wrap(text, size * MaxEms, s => font.GetStringSize(s, HorizontalAlignment.Left, -1, size).X);
    }

    /// <summary>
    /// <paramref name="text"/> with its paragraphs (the given line breaks) broken at spaces into lines no wider than
    /// <paramref name="maxWidth"/> by <paramref name="width"/>, greedily; a single word wider than that keeps a line of its own.
    /// </summary>
    public static string Wrap(string text, float maxWidth, Func<string, float> width)
    {
        var result = new StringBuilder(text.Length + 8);
        var paragraphs = text.Split('\n');
        for (int p = 0; p < paragraphs.Length; p++)
        {
            if (p > 0) result.Append('\n');
            var line = new StringBuilder();
            foreach (var word in paragraphs[p].Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && width(line + " " + word) > maxWidth)
                {
                    result.Append(line).Append('\n');
                    line.Clear();
                }
                if (line.Length > 0) line.Append(' ');
                line.Append(word);
            }
            result.Append(line);
        }
        return result.ToString();
    }
}
