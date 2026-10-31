using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A component state that shows itself in its building's info box (mods.md §14.2, architecture §6 "Panels are generic"): it
/// describes a section of rows, which the simulation evaluates and the presentation reads as plain records
/// (<see cref="IComponentView.SectionsOf"/>), so the presentation reads only views. A button row sends the component's command
/// with its action id, which the component type validates and executes (<see cref="IComponentType.Validate"/>).
/// <code><![CDATA[
/// public string Title => "!YEAST!";
/// public void Describe(in ComponentContext c, List<ComponentRow> rows)
/// {
///     rows.Add(new ComponentBar("!YEAST_STOCK!", Yeast, Limit));
///     rows.Add(new ComponentButton("!EMPTY!", EmptyAction));
/// }
/// ]]></code>
/// <para>
/// A section written as data for the component (<see cref="ComponentSectionDef"/>) shows in place of these rows; a state
/// whose section is written so needs no <c>IInspectable</c>.
/// </para>
/// </summary>
[ModApi]
public interface IInspectable
{
    /// <summary>
    /// The section's headline, a text key; empty for none.
    /// </summary>
    string Title { get; }

    /// <summary>
    /// Adds the section's rows, top to bottom, as the state is now. It reads; it changes nothing.
    /// </summary>
    void Describe(in ComponentContext component, List<ComponentRow> rows);
}

/// <summary>
/// One row of a component's panel section (<see cref="IInspectable"/>).
/// </summary>
[ModApi]
public abstract record ComponentRow;

/// <summary>
/// A line of text, a text key.
/// </summary>
[ModApi]
public sealed record ComponentText(string Text) : ComponentRow;

/// <summary>
/// A value with its maximum, drawn as a bar with the label (a text key) and <c>value/maximum</c>.
/// </summary>
[ModApi]
public sealed record ComponentBar(string Label, int Value, int Maximum) : ComponentRow;

/// <summary>
/// A good with a count, drawn as the good's button with the count.
/// </summary>
[ModApi]
public sealed record ComponentGood(RegistryEntry Good, int Count) : ComponentRow;

/// <summary>
/// A button with a text key that sends the component's command with <paramref name="Action"/> (core.game's
/// <c>ComponentAction</c>: the entity, the component's name, the action).
/// </summary>
[ModApi]
public sealed record ComponentButton(string Text, int Action) : ComponentRow;

/// <summary>
/// The panel section of one component of an entity: the component's name (the use that names its type), the headline and
/// the rows.
/// </summary>
[ModApi]
public sealed record ComponentSection(string Component, string Title, IReadOnlyList<ComponentRow> Rows);

/// <summary>
/// A component state that shows the presentation its state in a type of its own (mods.md §14.2): a read-only snapshot
/// <typeparamref name="TView"/>, made when asked (<see cref="IComponentView.StateOf{TView}"/>), for a renderer or a panel that
/// needs more than the rows of <see cref="IInspectable"/>. The snapshot holds values only (numbers, text, ids, registry
/// entries), never the state or another simulation object, so the presentation still reads only views.
/// <code><![CDATA[
/// public sealed record YeastView(int Yeast, int Limit);
/// sealed class YeastState : ComponentState, IComponentStateView<YeastView>
/// {
///     public YeastView View(in ComponentContext c) => new(Yeast, Limit);
/// }
/// // the presentation: world.View<IComponentView>()?.StateOf<YeastView>(building, "brewery.yeast")
/// ]]></code>
/// </summary>
[ModApi]
public interface IComponentStateView<out TView> where TView : class
{
    /// <summary>
    /// The state as it is now, as a new snapshot. It reads; it changes nothing.
    /// </summary>
    TView View(in ComponentContext component);
}

/// <summary>
/// The presentation's read of an entity's components (mods.md §14.2): the panel sections, one per state that is
/// <see cref="IInspectable"/>, in the order its definition lists them, and a component's typed snapshot
/// (<see cref="IComponentStateView{TView}"/>), each evaluated when asked. Core.game's village offers it for the buildings.
/// </summary>
[ModApi]
public interface IComponentView
{
    /// <summary>
    /// The sections of the entity's components; empty for an entity without inspectable components or no entity.
    /// </summary>
    IReadOnlyList<ComponentSection> SectionsOf(EntityId entity);

    /// <summary>
    /// The snapshot <typeparamref name="TView"/> of the entity's component named <paramref name="component"/> (the use that
    /// names its type), or with null of its first component whose state offers one; null when there is none. A
    /// <typeparamref name="TView"/> that is a <see cref="ComponentState"/> is refused (an <c>ArgumentException</c>): the
    /// presentation never gets the state itself.
    /// </summary>
    TView? StateOf<TView>(EntityId entity, string? component = null) where TView : class;
}
