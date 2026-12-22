using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The kinds of a component section's rows (docs/remake/mods.md §14.2, docs/remake/mod-api.md §5.6): each entry draws the rows
/// of one row record type (<see cref="ComponentRowKind.Row"/>), the four base rows core.game's entries. A mod's component that
/// describes a row of its own (a record deriving from <see cref="ComponentRow"/>) registers its kind here; a row whose type has
/// no entry is drawn by the entry of its nearest base type that has one, else stands as an empty line of the slot's
/// <c>rowHeight</c>. The info boxes, the player's panel and the world's beside the quest log draw their sections through it
/// (<see cref="ComponentSectionsView"/>).
/// <code><![CDATA[
/// public sealed record ComponentStars(int Count) : ComponentRow;
/// sealed class StarsRow() : ComponentRowKind(typeof(ComponentStars))
/// {
///     public override Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row)
///     {
///         var text = place.Label("text", 0, place.Rect.Size.X, HorizontalAlignment.Left);
///         return r => text.Text = new string('*', ((ComponentStars)r).Count);
///     }
/// }
/// ctx.Register(ComponentRows.Registry, "mymod.stars", new StarsRow());
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class ComponentRows
{
    /// <summary>
    /// The row kinds by name.
    /// </summary>
    public static readonly RegistryKey<ComponentRowKind> Registry = new("core.game.componentRows", RegistryTie.Registration);

    /// <summary>The text row (<see cref="ComponentText"/>).</summary>
    public const string Text = "core.game.text";
    /// <summary>The bar row (<see cref="ComponentBar"/>).</summary>
    public const string Bar = "core.game.bar";
    /// <summary>The good row (<see cref="ComponentGood"/>).</summary>
    public const string Good = "core.game.good";
    /// <summary>The button row (<see cref="ComponentButton"/>).</summary>
    public const string Button = "core.game.button";

    /// <summary>
    /// Registers the base game's row kinds (core.game's client entry).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(Registry, Text, new TextRow(), 100);
        to.Register(Registry, Bar, new BarRow(), 200);
        to.Register(Registry, Good, new GoodRow(), 300);
        to.Register(Registry, Button, new ButtonRow(), 400);
    }

    /// <summary>
    /// The kind that draws rows of <paramref name="row"/>'s type: the entry of that type, else of its nearest base type that has
    /// one (the latest registration of a type wins); null for none.
    /// </summary>
    public static ComponentRowKind? KindOf(IReadOnlyList<RegistryEntry<ComponentRowKind>> kinds, Type row)
    {
        for (var t = row; t is not null && t != typeof(object); t = t.BaseType)
            for (int i = kinds.Count - 1; i >= 0; i--)
                if (kinds[i].Value.Row == t) return kinds[i].Value;
        return null;
    }

    sealed class TextRow() : ComponentRowKind(typeof(ComponentText))
    {
        public override Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row)
        {
            var text = place.Label("text", 0, place.Rect.Size.X, HorizontalAlignment.Left);
            return r => text.Text = ((ComponentText)r).Text;
        }
    }

    // a label with "value/maximum" and a bar at the right end
    sealed class BarRow() : ComponentRowKind(typeof(ComponentBar))
    {
        public override Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row)
        {
            var (rect, slot) = (place.Rect, place.Slot);
            var bar = (UiProgress)place.Ui.Build(slot.Child("bar"), place.Body, place.Size, "progressbar");
            bar.Position = new Vector2(rect.End.X - bar.Size.X, rect.Position.Y + (rect.Size.Y - bar.Size.Y) / 2f);
            float labels = rect.Size.X - bar.Size.X - slot.Float("gap", 6f);
            var text = place.Label("text", 0, labels, HorizontalAlignment.Left);
            var value = place.Label("value", 0, labels, HorizontalAlignment.Right);
            return r =>
            {
                var b = (ComponentBar)r;
                text.Text = b.Label;
                value.Text = $"{b.Value}/{b.Maximum}";
                bar.Value = b.Maximum > 0 ? (float)b.Value / b.Maximum : 0f;
            };
        }
    }

    // a good's picture with its count
    sealed class GoodRow() : ComponentRowKind(typeof(ComponentGood))
    {
        public override float Height(UiElement slot, ComponentRow row) => slot.Float("goodHeight", 30f);

        public override Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row)
        {
            var rect = place.Rect;
            var size = place.Slot.Child("good").Rect(place.Size, place.Ui.Screen).Size;
            var picture = new TextureRect
            {
                Name = "good", MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, Size = size,
                Position = new Vector2(rect.Position.X, rect.Position.Y + (rect.Size.Y - size.Y) / 2f),
            };
            place.Body.AddChild(picture);
            float x = size.X + place.Slot.Float("gap", 6f);
            var value = place.Label("value", x, rect.Size.X - x, HorizontalAlignment.Left);
            return r =>
            {
                var g = (ComponentGood)r;
                value.Text = g.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                picture.Texture = place.GoodPicture(g.Good);
            };
        }
    }

    // a button that sends the component's action for the holder shown
    sealed class ButtonRow() : ComponentRowKind(typeof(ComponentButton))
    {
        public override float Height(UiElement slot, ComponentRow row) => slot.Float("buttonHeight", 26f);

        public override Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row)
        {
            var rect = place.Rect;
            var button = (UiButton)place.Ui.Build(place.Slot.Child("button"), place.Body, place.Size, "button");
            button.Position = new Vector2(rect.Position.X + (rect.Size.X - button.Size.X) / 2f, rect.Position.Y + (rect.Size.Y - button.Size.Y) / 2f);
            button.MouseFilter = Control.MouseFilterEnum.Stop;
            int action = ((ComponentButton)row).Action;
            button.Pressed += () => place.Send(action);
            return r =>
            {
                if (button.Label is { } label) label.Text = ((ComponentButton)r).Text;
            };
        }
    }
}

/// <summary>
/// A kind of a component section's row (<see cref="ComponentRows"/>): how high a row of its record type stands and how it is
/// built. <see cref="Build"/> makes the row's nodes under <see cref="ComponentRowPlace.Body"/> in its place and returns what
/// writes a row of the same kind into them, which the view calls with every frame's row (the sections' shape, the rows' types
/// in order, builds them anew when it changes): the row of whichever object the box shows, also another object of the box
/// (the selection moved, or a kept box shown again, docs/remake/mod-api.md M12 "Kept info boxes").
/// </summary>
/// <param name="row">the row record type it draws</param>
[ModApi(Since = "0.4")]
public abstract class ComponentRowKind(Type row)
{
    /// <summary>
    /// The row record type it draws (a <see cref="ComponentRow"/>).
    /// </summary>
    public Type Row { get; } = row;

    /// <summary>
    /// The row's height in the slot's element (merged with its template): the slot's <c>rowHeight</c> unless the kind says more.
    /// </summary>
    public virtual float Height(UiElement slot, ComponentRow row) => slot.Float("rowHeight", 22f);

    /// <summary>
    /// Builds the row at its place and returns what writes a row of this kind into the nodes built (called at once with
    /// <paramref name="row"/>, then with every frame's).
    /// </summary>
    public abstract Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row);
}

/// <summary>
/// Where a row is built (<see cref="ComponentRowKind.Build"/>): the layout's builder, the slot's element with the template's
/// elements of a row (<c>title</c>, <c>text</c>, <c>value</c>, <c>bar</c>, <c>good</c>, <c>button</c>, and a mod's own), the
/// node the rows go under with its size, the row's rectangle in it, the section the row belongs to, the holder shown and how a
/// row sends its component's action for it.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ComponentRowPlace
{
    /// <summary>The layout's builder.</summary>
    public required UiBuilder Ui { get; init; }

    /// <summary>The slot's element, merged with its template.</summary>
    public required UiElement Slot { get; init; }

    /// <summary>The node the rows are built under.</summary>
    public required Control Body { get; init; }

    /// <summary>The size of the box or panel the rows stand in (what the elements' rectangles are measured in).</summary>
    public required Vector2 Size { get; init; }

    /// <summary>The row's rectangle in <see cref="Body"/>.</summary>
    public required Rect2 Rect { get; init; }

    /// <summary>The section the row is a row of.</summary>
    public required ComponentSection Section { get; init; }

    /// <summary>The holder shown now (asked when a row sends: a box may show another holder of the same shape later).</summary>
    public required Func<ComponentHolder> Holder { get; init; }

    /// <summary>A good's picture (the icon configuration's), null when it has none.</summary>
    public required Func<RegistryEntry, Texture2D?> GoodPicture { get; init; }

    /// <summary>
    /// Sends the action of the section's component for the holder shown (<see cref="Core.Game.Village.ComponentAction"/>).
    /// </summary>
    public required Action<int> Send { get; init; }

    /// <summary>
    /// A label in the row, <paramref name="x"/> from its left and <paramref name="width"/> wide, at its height, in the font of
    /// the slot's element <paramref name="element"/> (its <c>text</c>'s <c>font</c>).
    /// </summary>
    public Label Label(string element, float x, float width, HorizontalAlignment align)
    {
        var label = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center,
            Position = new Vector2(Rect.Position.X + x, Rect.Position.Y), Size = new Vector2(width, Rect.Size.Y), ClipText = true,
        };
        UiFonts.StyleLayout(label, Slot.Child(element).Child("text").Attr("font"));
        Body.AddChild(label);
        return label;
    }
}
