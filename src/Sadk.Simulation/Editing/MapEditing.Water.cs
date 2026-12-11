using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    int deferWater;
    readonly List<MapPos> pendingWater = new();
    readonly HashSet<MapPos> pendingOutside = new();
    byte[] waterMarks = [];

    // the marks of a flush: the cells captured, the water pass's, the shore pass's
    const byte MarkPending = 1, MarkCapture = 2, MarkWater = 4, MarkShore = 8;

    /// <summary>
    /// Defers the water and shore bits of the heights written until the scope ends (a remake addition for writes over large
    /// areas: a whole-map flip in the logical editor, a generator, a heightmap, a paste). Inside it a height that crosses the
    /// water level only marks its cell; the scope's end (the outermost, or <see cref="FlushWater"/>) captures the cells for the
    /// undo, runs the water pass over the union of the cells the vertex-by-vertex writes would refresh (each crossing vertex's
    /// cell ± 2, half-open, <see cref="GridBitPasses.RefreshWaterAround"/>) and then the shore pass over the union of their
    /// shore rings, each cell once. The bits come out as the vertex-by-vertex writes leave them, for a map whose water and shore
    /// bits follow its heights; a ground resource is emptied when its cell's water bit differs at the end, not when it flipped
    /// twice on the way.
    /// <para>
    /// Every other operation of this class brings the bits up to date first, and so do its tests that read them
    /// (<see cref="IsWalkable"/>, the placement tests). A caller that reads <see cref="MapSystem"/>'s grid bits or ground
    /// resources directly inside the scope calls <see cref="FlushWater"/> before.
    /// </para>
    /// <code><![CDATA[
    /// using (edit.DeferWater())
    ///     foreach (var v in vertices) edit.SetHeight(v, heights[v]);
    /// ]]></code>
    /// </summary>
    public IDisposable DeferWater()
    {
        OpenRecord();
        deferWater++;
        return new WaterScope(this);
    }

    sealed class WaterScope(MapEditing edit) : IDisposable
    {
        bool done;

        public void Dispose()
        {
            if (done) return;
            done = true;
            if (--edit.deferWater == 0) edit.FlushWater();
        }
    }

    /// <summary>
    /// The water and shore bits of the heights written inside <see cref="DeferWater"/> brought up to date now; nothing when
    /// none is pending.
    /// </summary>
    public void FlushWater()
    {
        if (pendingWater.Count == 0) return;
        int w = Map.Width, h = Map.Height;
        if (waterMarks.Length != w * h) waterMarks = new byte[w * h];
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        void Mark(GridRect r, byte mark)
        {
            r = r.Clamp(w, h);
            if (r.IsEmpty) return;
            x0 = Math.Min(x0, r.X0); y0 = Math.Min(y0, r.Y0); x1 = Math.Max(x1, r.X1); y1 = Math.Max(y1, r.Y1);
            for (int y = r.Y0; y <= r.Y1; y++)
                for (int x = r.X0; x <= r.X1; x++) waterMarks[y * w + x] |= mark;
        }
        foreach (var c in pendingWater)
        {
            Mark(WaterCapture(c), MarkCapture);
            // RefreshWaterAround's rectangles, half-open there: [c − 2, c + 2) and [c − 3, c + 3)
            Mark(new GridRect(c.X - 2, c.Y - 2, c.X + 1, c.Y + 1), MarkWater);
            Mark(new GridRect(c.X - 3, c.Y - 3, c.X + 2, c.Y + 2), MarkShore);
        }
        pendingWater.Clear();
        pendingOutside.Clear();
        // as the writes one by one: the cells kept before any bit changes, then the water pass, then the shore pass
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                if ((waterMarks[y * w + x] & MarkCapture) != 0) CaptureCell(new MapPos(x, y));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                if ((waterMarks[y * w + x] & MarkWater) != 0) Bits.RefreshWaterAt(new MapPos(x, y));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if ((waterMarks[y * w + x] & MarkShore) != 0) Bits.RefreshShoreAt(new MapPos(x, y));
                waterMarks[y * w + x] = 0;
            }
    }

    // a crossing vertex's cell, once (a vertex of the grid's last column or row can lie in a cell outside the map)
    void Defer(MapPos c)
    {
        if (!Map.InMap(c))
        {
            if (pendingOutside.Add(c)) pendingWater.Add(c);
            return;
        }
        int w = Map.Width;
        if (waterMarks.Length != w * Map.Height) waterMarks = new byte[w * Map.Height];
        ref byte m = ref waterMarks[c.Y * w + c.X];
        if ((m & MarkPending) != 0) return;
        m |= MarkPending;
        pendingWater.Add(c);
    }

    // the cells a crossing at a cell captures: the water pass's and the shore pass's, with the neighbours the shore pass marks
    static GridRect WaterCapture(MapPos c) => new(c.X - 4, c.Y - 4, c.X + 3, c.Y + 3);

    // the deferred bits brought up to date before a test reads them; true, to stand in an expression
    bool Settle()
    {
        FlushWater();
        return true;
    }
}
