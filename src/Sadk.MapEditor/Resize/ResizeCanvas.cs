using Godot;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Resize;

/// <summary>
/// Resize map's canvas (docs/remake/map-editor.md §3.5): the new map with the old one on it, drawn as the minimap draws the map (its
/// top the map's far side, the largest row): the new map's frame, the old map's picture (stretched over the new map, or placed),
/// the added land in the fill's colour, what the new edge cuts reddened, the start positions with their numbers where they land, and
/// the old map's centre. The new map's edges and corners are dragged to set the size; the old map is dragged to place it (rows two
/// at a time unless odd moves are allowed; the nine places of DnG's buttons pull it in when it comes near). The scale stays while a
/// drag lasts.
/// </summary>
internal sealed partial class ResizeCanvas : Control
{
    static readonly Color Frame = new(1f, 0.85f, 0.2f);
    static readonly Color Cut = new(0.9f, 0.15f, 0.1f, 0.45f);
    static readonly Color Land = new(0.35f, 0.55f, 0.25f);
    static readonly Color Sea = new(0.15f, 0.3f, 0.6f);
    static readonly Color Old = new(0.45f, 0.45f, 0.45f);

    readonly Func<ResizePlan> plan = null!;
    readonly Action<ResizePlan> set = null!;
    readonly Func<bool> oddRows = null!;
    readonly Func<bool> fillUnderWater = null!;
    readonly Func<IReadOnlyList<MapPos>> starts = null!;

    // the view: screen = origin + (x · scale, (top − y) · scale · RowStep), x and y in cells
    float scale = 1, top;
    Vector2 origin;
    Drag drag;
    Vector2 dragFrom;
    ResizePlan? dragPlan;

    enum Drag { None, Left, Right, Bottom, Top, BottomLeft, BottomRight, TopLeft, TopRight, Map }

    public ResizeCanvas() { }

    public ResizeCanvas(Func<ResizePlan> plan, Action<ResizePlan> set, Func<bool> oddRows, Func<bool> fillUnderWater,
        Func<IReadOnlyList<MapPos>> starts)
    {
        this.plan = plan;
        this.set = set;
        this.oddRows = oddRows;
        this.fillUnderWater = fillUnderWater;
        this.starts = starts;
        CustomMinimumSize = new Vector2(0, 240);
        SizeFlagsVertical = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.None;
        ClipContents = true;
    }

    /// <summary>
    /// The old map's picture from above (<see cref="MapPicture"/>), once it is rendered.
    /// </summary>
    public Texture2D? Picture { get; set; }

    // the old map's lattice box on the new map, in cells: x from x0 to x0 + W₀, y from y0 to y0 + H₀ (stretched: the new map)
    static (float X0, float Y0, float X1, float Y1) OldBox(ResizePlan p)
    {
        if (p.Stretch) return (0, 0, p.Width, p.Height);
        var o = p.VertexOffset;
        float x0 = o.X / 4f, y0 = o.Y / 4f;
        return (x0, y0, x0 + p.OldWidth, y0 + p.OldHeight);
    }

    void Fit(ResizePlan p)
    {
        var (x0, y0, x1, y1) = OldBox(p);
        float minX = Math.Min(0, x0), minY = Math.Min(0, y0), maxX = Math.Max(p.Width, x1), maxY = Math.Max(p.Height, y1);
        float w = Math.Max(maxX - minX, 1), h = Math.Max((maxY - minY) * (float)ResizePlan.RowStep, 1);
        float margin = 16;
        scale = Math.Max(0.01f, Math.Min((Size.X - 2 * margin) / w, (Size.Y - 2 * margin) / h));
        top = maxY;
        origin = new Vector2(margin + ((Size.X - 2 * margin) - w * scale) / 2 - minX * scale, margin + ((Size.Y - 2 * margin) - h * scale) / 2);
    }

    Vector2 At(float x, float y) => origin + new Vector2(x * scale, (top - y) * scale * (float)ResizePlan.RowStep);

    (float X, float Y) Cells(Vector2 screen) =>
        ((screen.X - origin.X) / scale, top - (screen.Y - origin.Y) / (scale * (float)ResizePlan.RowStep));

    Rect2 Box(float x0, float y0, float x1, float y1)
    {
        var a = At(x0, y1);
        var b = At(x1, y0);
        return new Rect2(a, b - a);
    }

    public override void _Draw()
    {
        var p = plan();
        if (drag == Drag.None) Fit(p);
        var newBox = Box(0, 0, p.Width, p.Height);
        var (x0, y0, x1, y1) = OldBox(p);
        var oldBox = Box(x0, y0, x1, y1);
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.08f, 0.08f, 0.1f));
        if (!p.Stretch) DrawRect(newBox, fillUnderWater() ? Sea : Land);
        // the picture spans the corner cells' centres: the old map's box less half a cell at the far ends
        if (Picture is not null)
        {
            float fx = p.Stretch ? (float)p.Width / p.OldWidth : 1, fy = p.Stretch ? (float)p.Height / p.OldHeight : 1;
            var pic = Box(x0, y0, x0 + (p.OldWidth - 0.5f) * fx, y0 + (p.OldHeight - 1) * fy);
            DrawTextureRect(Picture, pic, false);
        }
        else DrawRect(oldBox, Old);
        // what the new edge cuts off
        if (!p.Stretch)
        {
            var clip = oldBox.Intersection(newBox);
            foreach (var r in Outside(oldBox, clip)) DrawRect(r, Cut);
        }
        DrawRect(oldBox, Colors.White with { A = 0.6f }, false, 1);
        DrawRect(newBox, Frame, false, 2);
        foreach (var h in Handles(newBox)) DrawRect(new Rect2(h.Value - new Vector2(4, 4), new Vector2(8, 8)), Frame);
        // the start positions where they land, with their numbers
        var font = GetThemeDefaultFont();
        var list = starts();
        for (int i = 0; i < list.Count; i++)
        {
            var to = p.CellToNew(list[i]);
            var (gx, gy) = ResizePlan.Lattice(to.SampleVertex);
            var at = At((float)gx / 4, (float)gy / 4);
            bool inside = p.InNew(to);
            DrawCircle(at, 6, inside ? new Color(1, 1, 1) : new Color(1, 0.2f, 0.1f));
            DrawString(font, at + new Vector2(8, 5), (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), HorizontalAlignment.Left, -1, 13,
                inside ? Colors.White : new Color(1, 0.3f, 0.2f));
        }
        // the old map's centre
        var centre = p.Centre;
        var (cx, cy) = ResizePlan.Lattice(centre.SampleVertex);
        var c = At((float)cx / 4, (float)cy / 4);
        DrawLine(c - new Vector2(9, 0), c + new Vector2(9, 0), Frame, 2);
        DrawLine(c - new Vector2(0, 9), c + new Vector2(0, 9), Frame, 2);
    }

    static IEnumerable<Rect2> Outside(Rect2 box, Rect2 inner)
    {
        if (inner.Size.X <= 0 || inner.Size.Y <= 0)
        {
            yield return box;
            yield break;
        }
        if (inner.Position.Y > box.Position.Y) yield return new Rect2(box.Position, new Vector2(box.Size.X, inner.Position.Y - box.Position.Y));
        if (inner.End.Y < box.End.Y) yield return new Rect2(box.Position.X, inner.End.Y, box.Size.X, box.End.Y - inner.End.Y);
        if (inner.Position.X > box.Position.X) yield return new Rect2(box.Position.X, inner.Position.Y, inner.Position.X - box.Position.X, inner.Size.Y);
        if (inner.End.X < box.End.X) yield return new Rect2(inner.End.X, inner.Position.Y, box.End.X - inner.End.X, inner.Size.Y);
    }

    static Dictionary<Drag, Vector2> Handles(Rect2 b) => new()
    {
        [Drag.TopLeft] = b.Position, [Drag.Top] = new(b.GetCenter().X, b.Position.Y), [Drag.TopRight] = new(b.End.X, b.Position.Y),
        [Drag.Left] = new(b.Position.X, b.GetCenter().Y), [Drag.Right] = new(b.End.X, b.GetCenter().Y),
        [Drag.BottomLeft] = new(b.Position.X, b.End.Y), [Drag.Bottom] = new(b.GetCenter().X, b.End.Y), [Drag.BottomRight] = b.End,
    };

    public override void _GuiInput(InputEvent e)
    {
        var p = plan();
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b)
        {
            if (b.Pressed)
            {
                Fit(p);
                drag = Hit(p, b.Position);
                dragFrom = b.Position;
                dragPlan = p;
            }
            else
            {
                drag = Drag.None;
                dragPlan = null;
                QueueRedraw();
            }
            AcceptEvent();
            return;
        }
        if (e is InputEventMouseMotion m)
        {
            if (drag == Drag.None || dragPlan is not { } start)
            {
                MouseDefaultCursorShape = Hit(p, m.Position) switch
                {
                    Drag.Left or Drag.Right => CursorShape.Hsize,
                    Drag.Top or Drag.Bottom => CursorShape.Vsize,
                    Drag.TopLeft or Drag.BottomRight => CursorShape.Fdiagsize,
                    Drag.TopRight or Drag.BottomLeft => CursorShape.Bdiagsize,
                    Drag.Map => CursorShape.Move,
                    _ => CursorShape.Arrow,
                };
                return;
            }
            var (ax, ay) = Cells(dragFrom);
            var (bx, by) = Cells(m.Position);
            int dx = (int)MathF.Round(bx - ax), dy = (int)MathF.Round(by - ay);
            set(Dragged(start, drag, dx, oddRows() ? dy : dy - dy % 2));
            QueueRedraw();
            AcceptEvent();
        }
    }

    // the plan after a drag by (dx, dy) cells: an edge or corner of the new map (the old map stays where it lies, so a move of the
    // left or bottom edge moves it on the new map the other way), or the old map placed (pulled to the nearest of the nine places)
    ResizePlan Dragged(ResizePlan s, Drag what, int dx, int dy)
    {
        int Grow(int size, int by) => Math.Max(1, size + by);
        switch (what)
        {
            case Drag.Map:
                if (s.Stretch) return s;
                var moved = s with { OffsetX = s.OffsetX + dx, OffsetY = s.OffsetY + dy };
                foreach (ResizePlace place in Enum.GetValues<ResizePlace>())
                {
                    var at = moved.At(place, oddRows());
                    if (Math.Abs(at.OffsetX - moved.OffsetX) <= 2 && Math.Abs(at.OffsetY - moved.OffsetY) <= 2) return at;
                }
                return moved;
            default:
                var r = s;
                if (what is Drag.Right or Drag.TopRight or Drag.BottomRight) r = r with { Width = Grow(s.Width, dx) };
                if (what is Drag.Top or Drag.TopLeft or Drag.TopRight) r = r with { Height = Grow(s.Height, dy) };
                if (what is Drag.Left or Drag.TopLeft or Drag.BottomLeft)
                {
                    int by = Math.Min(dx, s.Width - 1);
                    r = r with { Width = s.Width - by, OffsetX = s.OffsetX - by };
                }
                if (what is Drag.Bottom or Drag.BottomLeft or Drag.BottomRight)
                {
                    int by = Math.Min(dy, s.Height - 1);
                    if (!oddRows()) by -= by % 2;
                    r = r with { Height = s.Height - by, OffsetY = s.OffsetY - by };
                }
                return r;
        }
    }

    Drag Hit(ResizePlan p, Vector2 at)
    {
        var newBox = Box(0, 0, p.Width, p.Height);
        foreach (var (what, h) in Handles(newBox))
            if (at.DistanceTo(h) <= 8) return what;
        if (Math.Abs(at.X - newBox.Position.X) <= 5 && at.Y >= newBox.Position.Y && at.Y <= newBox.End.Y) return Drag.Left;
        if (Math.Abs(at.X - newBox.End.X) <= 5 && at.Y >= newBox.Position.Y && at.Y <= newBox.End.Y) return Drag.Right;
        if (Math.Abs(at.Y - newBox.Position.Y) <= 5 && at.X >= newBox.Position.X && at.X <= newBox.End.X) return Drag.Top;
        if (Math.Abs(at.Y - newBox.End.Y) <= 5 && at.X >= newBox.Position.X && at.X <= newBox.End.X) return Drag.Bottom;
        var (x0, y0, x1, y1) = OldBox(p);
        return !p.Stretch && Box(x0, y0, x1, y1).HasPoint(at) ? Drag.Map : Drag.None;
    }
}
