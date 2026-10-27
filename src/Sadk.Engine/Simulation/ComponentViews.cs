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
/// The panel sections of an entity's components (mods.md §14.2): one per state that is <see cref="IInspectable"/>, in the
/// order its definition lists them, evaluated when asked. Core.game's village offers it for the buildings.
/// </summary>
[ModApi]
public interface IComponentView
{
    /// <summary>
    /// The sections of the entity's components; empty for an entity without inspectable components or no entity.
    /// </summary>
    IReadOnlyList<ComponentSection> SectionsOf(EntityId entity);
}
