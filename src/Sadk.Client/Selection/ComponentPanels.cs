using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The component sections of one holder (<see cref="IComponentView.SectionsOf(ComponentHolder)"/>): the question a panel of a
/// holder's components watches while it is open (docs/remake/mod-api.md §5.6).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record ComponentSectionsQuery(ComponentHolder Holder) : IWorldQuery<IReadOnlyList<ComponentSection>>
{
    public IReadOnlyList<ComponentSection> Answer(IWorldView live) =>
        live.View<IComponentView>()?.SectionsOf(Holder) ?? Array.Empty<ComponentSection>();
}

/// <summary>
/// Whether a holder has a component that shows a section, asked again after each change of its components
/// (<paramref name="Change"/> counts them, so the question after a change is another one).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record ComponentPresenceQuery(ComponentHolder Holder, int Change) : IWorldQuery<bool>
{
    public bool Answer(IWorldView live) => live.View<IComponentView>()?.SectionsOf(Holder).Count > 0;
}

/// <summary>
/// What a panel of one holder's components shows (docs/remake/mod-api.md §5.6, the maintainer's choices of 2026-12-21: a
/// player's components in a panel of the top bar, the world's beside the quest log; a component is asked while a panel reads
/// it): main thread, without Godot. While the panel is open its sections are a standing question answered every frame
/// (<see cref="ComponentSectionsQuery"/>); while it is closed nothing is asked but, once after a world's build (a new match, a
/// load, a resync) and once after each change of the holder's components (<see cref="ComponentAttached"/>,
/// <see cref="ComponentDetached"/>), whether there is anything to show (<see cref="HasSections"/>, for the panel's opener).
/// <code><![CDATA[
/// var panel = new ComponentPanelModel(ComponentHolder.Player(c.Local));
/// // each record's events: panel.Note(e); each frame: panel.Update(c.Host, c.World); then draw panel.Sections
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ComponentPanelModel(ComponentHolder holder) : IDisposable
{
    readonly WatchedAnswer<ComponentSectionsQuery, IReadOnlyList<ComponentSection>> sections = new();
    readonly AskedAnswer<ComponentPresenceQuery, bool> presence = new();
    // a presence question is due (a world was built, the holder's components changed, another holder is shown); the changes
    // counted, so each question after a change is a new one
    bool checkDue = true;
    int changes;
    // the question watched while open, kept from frame to frame (a new one only for another holder)
    ComponentSectionsQuery? question;

    /// <summary>
    /// The holder shown.
    /// </summary>
    public ComponentHolder Holder { get; private set; } = holder;

    /// <summary>
    /// Whether the panel is open (its sections watched).
    /// </summary>
    public bool IsOpen { get; private set; }

    /// <summary>
    /// The sections shown: the frame's while open, none while closed.
    /// </summary>
    public IReadOnlyList<ComponentSection> Sections { get; private set; } = Array.Empty<ComponentSection>();

    /// <summary>
    /// Whether the holder has a component that shows a section, as last answered (the open panel's sections, or the closed
    /// panel's presence question).
    /// </summary>
    public bool HasSections { get; private set; }

    /// <summary>
    /// Whether the open panel's sections are answered for the holder shown (false until the first answer after an opening or a
    /// change of the holder).
    /// </summary>
    public bool Answered { get; private set; }

    /// <summary>
    /// The questions made so far: each standing question of the open panel (one per holder shown while open) and each
    /// presence question of the closed one.
    /// </summary>
    public int Questions { get; private set; }

    /// <summary>
    /// Shows another holder (the shown player changed): its sections from the next frame on.
    /// </summary>
    public void Show(ComponentHolder holder)
    {
        if (holder == Holder) return;
        Holder = holder;
        Sections = Array.Empty<ComponentSection>();
        HasSections = Answered = false;
        checkDue = true;
    }

    /// <summary>
    /// Opens the panel: its sections are watched from the next <see cref="Update"/> on.
    /// </summary>
    public void Open() => IsOpen = true;

    /// <summary>
    /// Closes the panel: its question is dropped, nothing is shown.
    /// </summary>
    public void Close()
    {
        IsOpen = false;
        Answered = false;
        question = null;
        sections.Dispose();
        Sections = Array.Empty<ComponentSection>();
    }

    /// <summary>
    /// An event of a record the match applies: a world's build and a change of the holder's components make the presence
    /// question due.
    /// </summary>
    public void Note(SimEvent e)
    {
        switch (e)
        {
            case WorldBuildEnd:
            case ComponentAttached a when a.Holder == Holder:
            case ComponentDetached d when d.Holder == Holder:
                checkDue = true;
                break;
        }
    }

    /// <summary>
    /// Once a frame: while open, the frame's answer of the sections (the last one stands until it comes); while closed, the
    /// presence question if one is due.
    /// </summary>
    public void Update(IMatchHost? host, IWorldView world)
    {
        if (IsOpen)
        {
            if (question is null || question.Holder != Holder)
            {
                question = new ComponentSectionsQuery(Holder);
                Questions++;
            }
            if (sections.TryAnswer(host, world, question, out var answer))
            {
                Sections = answer;
                HasSections = answer.Count > 0;
                Answered = true;
            }
            return;
        }
        if (checkDue)
        {
            checkDue = false;
            Questions++;
            presence.Ask(host, world, new ComponentPresenceQuery(Holder, ++changes));
        }
        if (presence.Take() && presence.Answered?.Holder == Holder) HasSections = presence.Last;
    }

    public void Dispose() => Close();
}
