using Godot;
using Core.Game.Village;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The components' panel sections of one holder (docs/remake/mods.md §14.2, docs/remake/mod-api.md §5.6), a remake addition to
/// the original's boxes and panels: an element with the slot <c>&lt;ComponentSections template="componentSection"/&gt;</c>
/// (core.game's patches of <c>menuingame.xml</c>: the info boxes, <c>src/Base/core.game/patches/component-sections.xml</c>,
/// which also puts the template into <c>templates.xml</c>; the player's panel and the world's beside the quest log,
/// <c>component-panels.xml</c>) grows by the holder's sections below its own members. Each section is its title and its rows,
/// each row drawn by the kind of its record type (<see cref="ComponentRows"/>): the base game's a text, a label with
/// <c>value/maximum</c> and a bar, a good's picture with its count, a button that sends the component's command
/// (<see cref="ComponentAction"/> for the holder shown). The template gives the margins, the line heights and the elements
/// (fonts, the bar, the good picture, the button); a mod restyles them by patching the template. An element without sections
/// is built as before.
/// </summary>
public sealed class ComponentSectionsView
{
    /// <summary>
    /// The slot's element name in a box's element.
    /// </summary>
    public const string Slot = "ComponentSections";

    readonly UiElement slot;
    readonly List<Action<ComponentRow>?> rows = new();
    readonly List<Label> titles = new();

    ComponentSectionsView(UiElement slot) => this.slot = slot;

    /// <summary>
    /// The rows built.
    /// </summary>
    public int Rows => rows.Count;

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
            h.Add(s.Title.Length > 0);
            foreach (var r in s.Rows) h.Add(r.GetType());
        }
        return h.ToHashCode() | 1;
    }

    /// <summary>
    /// The row kinds of the registry in place (<see cref="ComponentRows.Registry"/> of the current scope).
    /// </summary>
    public static IReadOnlyList<RegistryEntry<ComponentRowKind>> Kinds => RegistrySet.Current.Get(ComponentRows.Registry).Entries;

    /// <summary>
    /// The height the sections add to the box.
    /// </summary>
    public static float Height(UiElement slot, IReadOnlyList<ComponentSection> sections) => Height(slot, sections, Kinds);

    /// <summary>
    /// The height the sections add, their rows drawn by <paramref name="kinds"/>.
    /// </summary>
    public static float Height(UiElement slot, IReadOnlyList<ComponentSection> sections, IReadOnlyList<RegistryEntry<ComponentRowKind>> kinds)
    {
        if (sections.Count == 0) return 0f;
        float h = slot.Float("top", 0f) + slot.Float("bottom", 0f);
        foreach (var s in sections)
        {
            if (s.Title.Length > 0) h += slot.Float("titleHeight", 22f);
            foreach (var r in s.Rows) h += RowHeight(slot, r, kinds);
        }
        return h;
    }

    static float RowHeight(UiElement slot, ComponentRow row, IReadOnlyList<RegistryEntry<ComponentRowKind>> kinds) =>
        ComponentRows.KindOf(kinds, row.GetType())?.Height(slot, row) ?? slot.Float("rowHeight", 22f);

    /// <summary>
    /// Builds the sections under <paramref name="body"/> from <paramref name="top"/> (the box's own height) down, in a box of
    /// <paramref name="size"/>; a row sends its component's action for the holder <paramref name="holder"/> gives (the one shown
    /// when it is pressed) through <paramref name="send"/>; <paramref name="goodPicture"/> gives a good's picture.
    /// </summary>
    public static ComponentSectionsView Build(UiBuilder ui, UiElement slot, Control body, IReadOnlyList<ComponentSection> sections, float top,
                                              Vector2 size, Func<ComponentHolder> holder, Func<RegistryEntry, Texture2D?> goodPicture,
                                              Action<IGameCommand> send)
    {
        var kinds = Kinds;
        var v = new ComponentSectionsView(slot);
        float left = slot.Float("left", 20f), right = slot.Float("right", 20f);
        float width = size.X - left - right;
        float y = top + slot.Float("top", 0f);
        foreach (var s in sections)
        {
            if (s.Title.Length > 0)
            {
                float th = slot.Float("titleHeight", 22f);
                var title = new ComponentRowPlace
                {
                    Ui = ui, Slot = slot, Body = body, Size = size, Rect = new Rect2(left, y, width, th), Section = s, Holder = holder,
                    GoodPicture = goodPicture, Send = _ => { },
                }.Label("title", 0, width, HorizontalAlignment.Left);
                title.Text = s.Title;
                v.titles.Add(title);
                y += th;
            }
            var section = s;
            foreach (var row in s.Rows)
            {
                var kind = ComponentRows.KindOf(kinds, row.GetType());
                float h = kind?.Height(slot, row) ?? slot.Float("rowHeight", 22f);
                var place = new ComponentRowPlace
                {
                    Ui = ui, Slot = slot, Body = body, Size = size, Rect = new Rect2(left, y, width, h), Section = section, Holder = holder,
                    GoodPicture = goodPicture, Send = action => send(ComponentAction.Of(holder(), section.Component, action)),
                };
                var write = kind?.Build(place, row);
                write?.Invoke(row);
                v.rows.Add(write);
                y += h;
            }
        }
        return v;
    }

    /// <summary>
    /// Writes the rows from the sections of this frame (of the shape the view was built with).
    /// </summary>
    public void Refresh(IReadOnlyList<ComponentSection> sections)
    {
        int i = 0, t = 0;
        foreach (var s in sections)
        {
            if (s.Title.Length > 0 && t < titles.Count) titles[t++].Text = s.Title;
            foreach (var row in s.Rows)
            {
                if (i >= rows.Count) return;
                rows[i++]?.Invoke(row);
            }
        }
    }
}
