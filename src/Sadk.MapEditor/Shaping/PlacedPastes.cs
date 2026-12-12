using Sadk.Engine.Text;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The modes' side of <see cref="PlacedPaste"/>.
/// </summary>
static class PlacedPastes
{
    /// <summary>
    /// A paste on the open map: buildings, ships and chests only in the Remake format.
    /// </summary>
    internal static PlacedPaste For(EditorContext c) => new() { Allowed = c.Session.Format == MapFormat.Remake };

    /// <summary>
    /// What a paste left out, in the status bar: how many, and why the first.
    /// </summary>
    internal static void Say(EditorContext c, PlacedPaste placed)
    {
        if (placed.LeftOut.Count == 0) return;
        var (text, cell) = placed.LeftOut[0];
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.placed.left"), placed.LeftOut.Count, string.Format(Locale.Fetch(text), cell.X, cell.Y)));
    }
}
