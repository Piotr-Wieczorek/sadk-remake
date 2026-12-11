using Core.MapEditor.Resize;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// Edit, Resize map (docs/remake/map-editor.md §3.5): the dialog <c>core.mapeditor.resize</c> (<see cref="ResizeDialog"/>), opened
/// again on the new map after an Apply with what was left out, and <c>core.mapeditor.resize.set</c> for script flows.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadResize(List<IDisposable> registrations)
    {
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(ResizeDialog.DialogId, "!core.mapeditor.item.edit.resize", 500,
            c => new ResizeDialog(c, () => View))));
        registrations.Add(new ResizeReopen());
    }

    /// <summary>
    /// <c>core.mapeditor.resize.set {width?, height?, stretch?, place?, x?, y?, odd?, heights?, total?, density?, seed?, ground?,
    /// elevation?, blend?}</c>: the open Resize map dialog's values, as its rows and its canvas set them (a value left out stays).
    /// <c>place</c> is one of the nine places (<c>topleft</c> … <c>centre</c> … <c>bottomright</c>, the top the map's far side), <c>x</c>
    /// and <c>y</c> the centre point (the cell the old map's centre lands on), <c>ground</c> a pattern's key.
    /// </summary>
    [Handler("core.mapeditor.resize.set")]
    void ResizeSet(ResizeSetParams p)
    {
        if (View?.Dialog(ResizeDialog.DialogId) is not ResizeDialog d) return;
        d.Done = null;
        if (p.Odd is { } odd) d.OddRows = odd;
        var plan = d.Plan with
        {
            Width = p.Width ?? d.Plan.Width, Height = p.Height ?? d.Plan.Height, Stretch = p.Stretch ?? d.Plan.Stretch,
            ScaleHeights = p.Heights ?? d.Plan.ScaleHeights,
            Resources = p.Total is { } total ? (total ? ResourceRule.Total : ResourceRule.PerCell) : d.Plan.Resources,
            Objects = p.Density is { } density ? (density ? ObjectRule.Density : ObjectRule.Number) : d.Plan.Objects,
            Seed = p.Seed ?? d.Plan.Seed, FillHeight = p.Elevation ?? d.Plan.FillHeight, Blend = p.Blend ?? d.Plan.Blend,
        };
        if (p.Ground is { Length: > 0 } key && d.Context.Registry.TryGet(Sadk.Engine.Content.BaseKinds.Pattern, key, out var ground))
            plan = plan with { FillPattern = ground.Id };
        if (p.Place is { Length: > 0 } place && Enum.TryParse<ResizePlace>(place, true, out var at)) plan = plan.At(at, d.OddRows);
        if (p.X is not null || p.Y is not null) plan = plan.WithCentre(new MapPos(p.X ?? plan.Centre.X, p.Y ?? plan.Centre.Y)) with { Stretch = false };
        d.Plan = plan;
    }

    /// <summary>
    /// Opens Resize map again on the map a resize made, with what it left out (<see cref="ResizeDialogs.Pending"/>), once the new
    /// view is in the tree.
    /// </summary>
    sealed class ResizeReopen : IDisposable
    {
        public ResizeReopen() => MapEditorParts.Opened += Opened;

        static void Opened(EditorContext c)
        {
            if (ResizeDialogs.Pending is not { } notes) return;
            ResizeDialogs.Pending = null;
            Callable.From(() =>
            {
                if (c.OpenDialog(ResizeDialog.DialogId) is ResizeDialog d)
                {
                    d.Done = notes;
                    d.Plan = d.Plan;
                }
            }).CallDeferred();
        }

        public void Dispose()
        {
            MapEditorParts.Opened -= Opened;
            ResizeDialogs.Pending = null;
        }
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.resize.set</c>.
/// </summary>
public sealed record ResizeSetParams(int? Width = null, int? Height = null, bool? Stretch = null, string? Place = null, int? X = null, int? Y = null,
    bool? Odd = null, bool? Heights = null, bool? Total = null, bool? Density = null, int? Seed = null, string? Ground = null, int? Elevation = null,
    int? Blend = null);
