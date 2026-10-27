using Godot;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The components' panel sections in a building's info box (docs/remake/mods.md §14.2), a remake addition to the original's
/// boxes: a box element with the slot <c>&lt;ComponentSections template="componentSection"/&gt;</c> (core.game's patch of
/// <c>menuingame.xml</c>, <c>src/Base/core.game/patches/component-sections.xml</c>, which also puts the template into
/// <c>templates.xml</c>) grows by the sections of the selected building (<see cref="InfoBoxPart.Sections"/>) below its own
/// members. Each section is its title and its rows: a text, a label with <c>value/maximum</c> and a bar, a good's picture
/// with its count, a button that sends the component's command (<see cref="ComponentAction"/>). The template gives the
/// margins, the line heights and the elements (fonts, the bar, the good picture, the button); a mod restyles them by
/// patching the template. A box without sections is built as before.
/// </summary>
sealed class ComponentSectionsView
{
    /// <summary>
    /// The slot's element name in a box's element.
    /// </summary>
    public const string Slot = "ComponentSections";

    readonly UiElement slot;
    readonly List<(ComponentRow Row, Label? Value, Control? Widget, Label? Text)> rows = new();
    readonly List<Label> titles = new();

    ComponentSectionsView(UiElement slot) => this.slot = slot;

    /// <summary>
    /// The slot of a box's element (merged with its template), null when the box has none.
    /// </summary>
    public static UiElement? SlotOf(UiBuilder ui, System.Xml.Linq.XElement own) =>
        own.Element(Slot) is { } e ? ui.Templates.Element(e) : null;

    /// <summary>
    /// The shape of the sections: a change builds the box again; 0 for none.
    /// </summary>
    public static int Shape(IReadOnlyList<ComponentSection> sections)
    {
        if (sections.Count == 0) return 0;
        var h = new HashCode();
        foreach (var s in sections)
        {
            h.Add(s.Component);
            foreach (var r in s.Rows) h.Add(r.GetType());
        }
        return h.ToHashCode() | 1;
    }

    /// <summary>
    /// The height the sections add to the box.
    /// </summary>
    public static float Height(UiElement slot, IReadOnlyList<ComponentSection> sections)
    {
        if (sections.Count == 0) return 0f;
        float h = slot.Float("top", 0f) + slot.Float("bottom", 0f);
        foreach (var s in sections)
        {
            if (s.Title.Length > 0) h += slot.Float("titleHeight", 22f);
            foreach (var r in s.Rows) h += RowHeight(slot, r);
        }
        return h;
    }

    static float RowHeight(UiElement slot, ComponentRow row) => row switch
    {
        ComponentButton => slot.Float("buttonHeight", 26f),
        ComponentGood => slot.Float("goodHeight", 30f),
        _ => slot.Float("rowHeight", 22f),
    };

    /// <summary>
    /// Builds the sections under <paramref name="body"/> from <paramref name="top"/> (the box's own height) down, in a box of
    /// <paramref name="size"/>; a button sends its action for the building <paramref name="entity"/> gives (the selected one) through <paramref name="send"/>.
    /// </summary>
    public static ComponentSectionsView Build(InfoBoxView view, UiBuilder ui, UiElement slot, Control body, IReadOnlyList<ComponentSection> sections,
                                              float top, Vector2 size, Func<EntityId> entity, Action<IGameCommand> send)
    {
        var v = new ComponentSectionsView(slot);
        float left = slot.Float("left", 20f), right = slot.Float("right", 20f);
        float width = size.X - left - right;
        float y = top + slot.Float("top", 0f);
        foreach (var s in sections)
        {
            if (s.Title.Length > 0)
            {
                float th = slot.Float("titleHeight", 22f);
                var title = v.Label(body, "title", left, y, width, th, HorizontalAlignment.Left);
                title.Text = s.Title;
                v.titles.Add(title);
                y += th;
            }
            foreach (var row in s.Rows)
            {
                float h = RowHeight(slot, row);
                switch (row)
                {
                    case ComponentText:
                        v.rows.Add((row, null, null, v.Label(body, "text", left, y, width, h, HorizontalAlignment.Left)));
                        break;
                    case ComponentBar:
                    {
                        var bar = (UiProgress)ui.Build(slot.Child("bar"), body, size, "progressbar");
                        bar.Position = new Vector2(left + width - bar.Size.X, y + (h - bar.Size.Y) / 2f);
                        float labels = width - bar.Size.X - slot.Float("gap", 6f);
                        var text = v.Label(body, "text", left, y, labels, h, HorizontalAlignment.Left);
                        var value = v.Label(body, "value", left, y, labels, h, HorizontalAlignment.Right);
                        v.rows.Add((row, value, bar, text));
                        break;
                    }
                    case ComponentGood:
                    {
                        var e = slot.Child("good");
                        var r = e.Rect(size, ui.Screen);
                        var picture = new TextureRect
                        {
                            Name = "good", MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, Size = r.Size, Position = new Vector2(left, y + (h - r.Size.Y) / 2f),
                        };
                        body.AddChild(picture);
                        float x = left + r.Size.X + slot.Float("gap", 6f);
                        var value = v.Label(body, "value", x, y, width - (x - left), h, HorizontalAlignment.Left);
                        v.rows.Add((row, value, picture, null));
                        break;
                    }
                    case ComponentButton:
                    {
                        var section = s;
                        var button = (UiButton)ui.Build(slot.Child("button"), body, size, "button");
                        button.Position = new Vector2(left + (width - button.Size.X) / 2f, y + (h - button.Size.Y) / 2f);
                        button.MouseFilter = Control.MouseFilterEnum.Stop;
                        int action = ((ComponentButton)row).Action;
                        button.Pressed += () => send(new ComponentAction(entity().Value, section.Component, action));
                        v.rows.Add((row, null, button, button.Label));
                        break;
                    }
                    default:
                        v.rows.Add((row, null, null, null));
                        break;
                }
                y += h;
            }
        }
        v.Refresh(view, sections);
        return v;
    }

    Label Label(Control body, string element, float x, float y, float width, float height, HorizontalAlignment align)
    {
        var label = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center,
            Position = new Vector2(x, y), Size = new Vector2(width, height), ClipText = true,
        };
        UiFonts.StyleLayout(label, slot.Child(element).Child("text").Attr("font"));
        body.AddChild(label);
        return label;
    }

    /// <summary>
    /// Writes the rows from the sections of this frame (of the shape the view was built with).
    /// </summary>
    public void Refresh(InfoBoxView view, IReadOnlyList<ComponentSection> sections)
    {
        int i = 0, t = 0;
        foreach (var s in sections)
        {
            if (s.Title.Length > 0 && t < titles.Count) titles[t++].Text = s.Title;
            foreach (var row in s.Rows)
            {
                if (i >= rows.Count) return;
                var (_, value, widget, text) = rows[i++];
                switch (row)
                {
                    case ComponentText r:
                        if (text is not null) text.Text = r.Text;
                        break;
                    case ComponentBar r:
                        if (text is not null) text.Text = r.Label;
                        if (value is not null) value.Text = $"{r.Value}/{r.Maximum}";
                        if (widget is UiProgress bar) bar.Value = r.Maximum > 0 ? (float)r.Value / r.Maximum : 0f;
                        break;
                    case ComponentGood r:
                        if (value is not null) value.Text = r.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (widget is TextureRect picture && r.Good.Definition is GoodDef good)
                            picture.Texture = view.Picture(view.Goods.Of(good.Name));
                        break;
                    case ComponentButton r:
                        if (text is not null) text.Text = r.Text;
                        break;
                }
            }
        }
    }
}
