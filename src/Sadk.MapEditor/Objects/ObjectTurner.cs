using Core.Game.Map;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// Turns the object under the cursor with Shift + scroll (docs/remake/map-editor.md §4.3, Add): every notch gives it the next
/// multiple of <see cref="Step"/> as its direction (<see cref="MapDirections"/>), up clockwise seen from above, from the way it
/// stands at first. The notches on one object are one undo step until Shift is released or the wheel rests a moment.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ObjectTurner(EditorContext context)
{
    /// <summary>
    /// The degrees of a notch.
    /// </summary>
    public const int Step = 15;

    // the object being turned and the cell the cursor was on
    IEntityView? turning;
    MapPos cell;
    double rested;

    /// <summary>
    /// The object of the cell under the cursor that can have a direction (<see cref="MapDirections.Holds"/>) and stands nearest to
    /// it, or null.
    /// </summary>
    public static IEntityView? Under(EditorContext c, EditorPoint at)
    {
        IEntityView? nearest = null;
        int best = int.MaxValue;
        foreach (var kind in MapDirections.Kinds)
            foreach (var o in c.Edit.ObjectsIn(kind, new GridRect(at.Cell.X, at.Cell.Y, at.Cell.X, at.Cell.Y)))
                if (HexGrid.Distance(o.FinePos, at.Vertex) is var d && d < best) (nearest, best) = (o, d);
        return nearest;
    }

    /// <summary>
    /// Turns the object under the cursor by some notches and says its direction.
    /// </summary>
    public void Turn(EditorPoint at, int notches)
    {
        if (!context.Edit.CanTurn)
        {
            context.Say("!core.mapeditor.remakeonly");
            return;
        }
        if (turning is null || cell != at.Cell)
        {
            End();
            turning = Under(context, at);
            cell = at.Cell;
            if (turning is null)
            {
                context.Say("!core.mapeditor.turn.nothing");
                return;
            }
        }
        rested = 0;
        if (context.Edit.Open is null) context.BeginEdit("!core.mapeditor.turn.title");
        int to = Next(context.Edit.DirectionOf(turning.Id) ?? Standing(turning.Id), notches);
        context.Edit.Turn(turning.Id, to);
        Say();
    }

    /// <summary>
    /// The direction some notches on: the multiples of <see cref="Step"/> above or below.
    /// </summary>
    public static int Next(int direction, int notches) => MapDirections.Wrap(
        (int)(notches > 0 ? Math.Floor(direction / (double)Step) : Math.Ceiling(direction / (double)Step)) * Step + notches * Step);

    // the way an object without a direction stands now: a map object as it is drawn, an animal at 0
    int Standing(EntityId id) => Drawn(context, id) ?? 0;

    /// <summary>
    /// The way the view draws a map object now, in whole degrees as a direction (<see cref="MapDirections"/>): the turn of its
    /// record in the object layer (its own direction, or the renderer's draw for one without, <c>MapObjLayer::AddInstance</c>
    /// S 0068dd40); null for an object the layer does not draw (an animal, a character of its own).
    /// </summary>
    internal static int? Drawn(EditorContext c, EntityId id) => c.Renderer.Layer<ObjectLayer>()?.Get(new ObjectId(id.Value)) is { } r
        ? MapDirections.Wrap(Mathf.RoundToInt(Mathf.RadToDeg(r.Yaw))) : null;

    void Say()
    {
        if (turning is { } o && context.Edit.DirectionOf(o.Id) is { } direction)
            context.Say(string.Format(Locale.Fetch("!core.mapeditor.turn.direction"), direction));
    }

    /// <summary>
    /// Every frame: Shift released, Ctrl pressed (a shortcut follows) or the wheel at rest for a moment ends the undo step.
    /// </summary>
    public void Process(double delta)
    {
        if (turning is null) return;
        rested += delta;
        if (rested > 0.8 || !Input.IsKeyPressed(Key.Shift) || Input.IsKeyPressed(Key.Ctrl)) End();
    }

    /// <summary>
    /// Ends the undo step, if one is open.
    /// </summary>
    public void End()
    {
        if (turning is null) return;
        if (context.Edit.Open is not null)
        {
            context.EndEdit();
            Say();
        }
        turning = null;
    }
}
