using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The players' start positions drawn on the map (docs/remake/map-editor.md §4.3, Start positions): each start position's cell
/// in its player's colour with the player's number above it. Start positions mode draws them; the View menu's overlay of start
/// positions can draw them the same way.
/// </summary>
[ModApi(Since = "0.3")]
public static class StartMarks
{
    /// <summary>
    /// The original's number of player colours (<c>g_PlayerColors</c> S 0087ead8: eight entries in the program image,
    /// <c>menu.cfg</c> sets them). The colours are the palette's since 0.3.1: <see cref="Core.Game.Rendering.PlayerPalette.Count"/>.
    /// </summary>
    [Obsolete("the colours are the palette's: Core.Game.Rendering.PlayerPalette.Of(render context).Count; removed in 0.4", DiagnosticId = "SADK0004")]
    public const int Colours = 8;

    /// <summary>
    /// A node with the start positions: a hexagon on each start's cell in its player's colour and the number above it; the
    /// selected one (−1: none) with a white ring.
    /// </summary>
    public static Node3D Draw(EditorContext c, Func<int, Color> palette, int selected = -1)
    {
        var node = new Node3D { Name = "StartPositions" };
        var starts = c.Edit.StartPositions;
        var slots = c.Edit.PlayerSlots;
        Color ColourOf(int i) => i < slots.Count ? palette(slots[i].Colour) : Colors.White;
        if (starts.Count > 0)
        {
            node.AddChild(GroundMarks.CellHexagons(c, starts.Select((s, i) => (s, ColourOf(i) with { A = 0.55f })), onTop: true));
            if (selected >= 0 && selected < starts.Count)
                node.AddChild(GroundMarks.VertexHexagon(c, starts[selected].SampleVertex, 2, Colors.White, onTop: true));
        }
        for (int i = 0; i < starts.Count; i++)
        {
            var at = GroundMarks.At(c, starts[i].SampleVertex);
            node.AddChild(new Label3D
            {
                Text = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Position = at + new Vector3(0, c.Geometry.StepX * 3, 0),
                Modulate = ColourOf(i),
                OutlineModulate = Colors.Black,
                FontSize = 96,
                OutlineSize = 18,
                PixelSize = c.Geometry.StepX * 0.02f,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                NoDepthTest = true,
                AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            });
        }
        return node;
    }

    /// <summary>
    /// The start position on or next to a cell (the nearest within one step), or −1.
    /// </summary>
    public static int At(EditorContext c, MapPos cell)
    {
        var starts = c.Edit.StartPositions;
        int best = -1, bestD = 2;
        for (int i = 0; i < starts.Count; i++)
        {
            int d = HexGrid.Distance(starts[i], cell);
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return best;
    }
}
