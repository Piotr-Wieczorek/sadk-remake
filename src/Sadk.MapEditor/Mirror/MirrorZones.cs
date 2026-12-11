using Core.Game.Map;
using Core.Game.Rendering;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Settings;

namespace Core.MapEditor.Mirror;

/// <summary>
/// The environment zones of a mirror (docs/remake/map-editor.md §3.4, the zones' row; the zones of §3.3): they follow the map as
/// its cells do. A zone whose centre lies on a copy's part goes (the copy replaces what the part held); a zone whose centre lies
/// on a copy's source gets a copy at its mirrored place, with its radii and values (a quarter turn's resampled plane keeps the
/// radii); every other zone stays. A part turned over in place therefore moves its zones. One step of the environment
/// (<see cref="EnvironmentState.TransformZones"/>), which joins the mirror's edit of the world when it is made inside it, so one
/// Undo takes both back (<see cref="EditHistory.Add(IHistoryStep)"/>). The remake's own: the original has no mirror.
/// </summary>
[ModApi(Since = "0.3")]
public static class MirrorZones
{
    /// <summary>
    /// Moves and copies the zones for the copies; <paramref name="place"/> gives where a point of a copy's source lands
    /// (a vertex position, fractional: columns with the odd rows' half step, rows). Returns whether a zone changed.
    /// </summary>
    public static bool Run(EnvironmentState env, MapGeometry g, int width, int height, IReadOnlyList<MirrorCopy> copies,
        Func<MirrorCopy, double, double, (double X, double Y)> place) =>
        env.TransformZones("!core.mapeditor.mode.mirror", z =>
        {
            var (vx, vy) = ZoneSpace.ToVertex(g, z.CentreX, z.CentreZ);
            var cell = CellAt(vx, vy, width, height);
            var result = new List<EnvSphere>();
            if (!copies.Any(c => c.InTarget(cell))) result.Add(z);
            foreach (var c in copies)
            {
                if (!c.InSource(cell)) continue;
                var (tx, ty) = place(c, vx, vy);
                var copy = z.Clone();
                (copy.CentreX, copy.CentreZ) = ZoneSpace.FromVertex(g, (float)tx, (float)ty);
                result.Add(copy);
            }
            return result;
        });

    /// <summary>
    /// The cell a point lies in (a vertex position, fractional), held to the map.
    /// </summary>
    public static MapPos CellAt(double vx, double vy, int width, int height)
    {
        int row = (int)Math.Round(vy);
        int col = (int)Math.Round(vx - 0.5 * (row & 1));
        var cell = HexGrid.CellOfVertex(new FinePos(col, row));
        return new MapPos(Math.Clamp(cell.X, 0, Math.Max(width - 1, 0)), Math.Clamp(cell.Y, 0, Math.Max(height - 1, 0)));
    }
}
