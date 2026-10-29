using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// An info box type of the in-match selection by name (mods.md §14.3; <c>nMenu::InfoBox</c> and its kinds, ingame-ui.md §3.6):
/// what the selection of its name shows. The base game's are the original's boxes (<see cref="SelectionKind"/>); a mod
/// registers its own (<see cref="InfoBoxes.Register"/>) and a choice rule that picks it (<see cref="InfoBoxes.RegisterChoice"/>).
/// <see cref="InfoBox"/> is a ready implementation to configure or derive from.
/// </summary>
[ModApi]
public interface IInfoBox
{
    /// <summary>
    /// The box's name, the key of the registry and of <see cref="MenuSelection.Kind"/>.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The layout element the box is built from (<c>menuingame.xml</c>, e.g. <c>infoboxProduction</c>; <c>CreateInfoBoxes</c>
    /// S 006167b0 for the original's), null for a selection without a box of its own (the attack slider's).
    /// </summary>
    string? Element { get; }

    /// <summary>
    /// The fixed members its constructor makes from its element, in drawing order (<see cref="BoxMember"/>); empty for a box
    /// that is the frame only.
    /// </summary>
    IReadOnlyList<BoxMember> Members { get; }

    /// <summary>
    /// The four action buttons' actions by name for the selection (<c>SetSelectionKind</c> S 00616f40), null for a hidden button;
    /// the actions mods add to the box by name (<see cref="SelectionActions.AddToBox"/>) take the hidden buttons after these.
    /// </summary>
    IReadOnlyList<string?> Actions(MenuSelection selection);

    /// <summary>
    /// The box was chosen for the selection (<c>SetSelectionKind</c> S 00616f40, after the attack slider was hidden).
    /// </summary>
    void Selected(MenuSelection selection);

    /// <summary>
    /// The box's per-frame update keeps its object (in mode 1): false closes it with <c>ResetAndRefresh(0)</c> S 00617db0, so
    /// the box of the object's new kind opens.
    /// </summary>
    bool Keeps(MenuSelection selection);

    /// <summary>
    /// The box's per-frame update chooses its object's box again every frame and switches to the new one without a reset (the
    /// sacrifice boxes, S 00637340 and S 00636d80).
    /// </summary>
    bool Rechooses { get; }

    /// <summary>
    /// A new shown instance of the box: its content from the world's views and how it writes its members; null when the info
    /// box view does not show it (the build menu shows the create-building box).
    /// </summary>
    InfoBoxPart? Open();
}

/// <summary>
/// An info box type made of its parts: <see cref="IInfoBox"/> with every member given at construction or overridden.
/// <code><![CDATA[
/// ctx.Own(InfoBoxes.Register(new InfoBox("mymod.well", "infoboxBuildingDefault", () => new MyWellPart())
/// {
///     Members = new BoxMember[] { new("contWorker", "picture", null) },
///     ActionsOf = s => new[] { GameActions.BuildingDestroy, "mymod.refill", null, null },
/// }));
/// ]]></code>
/// </summary>
[ModApi]
public class InfoBox : IInfoBox
{
    readonly Func<InfoBoxPart?> open;

    /// <param name="name">the box's name</param>
    /// <param name="element">its layout element, null for none</param>
    /// <param name="open">makes a shown instance; null: the info box view does not show the box</param>
    public InfoBox(string name, string? element, Func<InfoBoxPart?>? open)
    {
        Name = name;
        Element = element;
        this.open = open ?? (() => null);
    }

    public string Name { get; }

    public string? Element { get; }

    public IReadOnlyList<BoxMember> Members { get; init; } = Array.Empty<BoxMember>();

    /// <summary>
    /// The four buttons' actions (<see cref="IInfoBox.Actions"/>); none when null.
    /// </summary>
    public Func<MenuSelection, IReadOnlyList<string?>>? ActionsOf { get; init; }

    /// <summary>
    /// The box's own step when it is chosen (<see cref="IInfoBox.Selected"/>).
    /// </summary>
    public Action<MenuSelection>? OnSelected { get; init; }

    /// <summary>
    /// The per-frame keep test (<see cref="IInfoBox.Keeps"/>); the box stays when null.
    /// </summary>
    public Func<MenuSelection, bool>? KeepsWhen { get; init; }

    public bool Rechooses { get; init; }

    public virtual IReadOnlyList<string?> Actions(MenuSelection selection) => ActionsOf?.Invoke(selection) ?? NoActions;

    public virtual void Selected(MenuSelection selection) => OnSelected?.Invoke(selection);

    public virtual bool Keeps(MenuSelection selection) => KeepsWhen?.Invoke(selection) ?? true;

    public virtual InfoBoxPart? Open() => open();

    /// <summary>
    /// Four hidden buttons.
    /// </summary>
    public static IReadOnlyList<string?> NoActions { get; } = new string?[4];
}

/// <summary>
/// A shown info box (one per opening, <see cref="IInfoBox.Open"/>): its content read from the world's views every frame
/// (<see cref="Update"/>) into its own fields and buffers, and the members it writes from them (<see cref="Refresh"/>). The
/// common content is the headline, the help button's text and the building whose tip the help button shows; each box adds its
/// own. Without a view (<see cref="InfoBoxes.Read"/>) only the content is read.
/// </summary>
[ModApi]
public abstract class InfoBoxPart
{
    /// <summary>
    /// The box this is an instance of.
    /// </summary>
    public IInfoBox Box { get; private set; } = null!;

    /// <summary>
    /// The view that shows it, null when the content is read without one.
    /// </summary>
    public InfoBoxView? View { get; private set; }

    /// <summary>
    /// The layout's headline of the box (a text key, empty when the layout gives none).
    /// </summary>
    public string LayoutHeadline { get; private set; } = "";

    /// <summary>
    /// The headline (a text key): the layout's, a building's name, or what the box writes.
    /// </summary>
    public string Headline { get; protected set; } = "";

    /// <summary>
    /// The help button's tooltip (a text key), null for none.
    /// </summary>
    public string? Help { get; protected set; }

    /// <summary>
    /// The selected building's type, whose tip the help button shows (<c>InfoBox::UpdateHelpText</c> S 006316e0); null when the
    /// selection is no building.
    /// </summary>
    public BuildingDef? Building { get; protected set; }

    /// <summary>
    /// The panel sections of the selected building's components (mods.md §14.2, <see cref="IComponentView.SectionsOf"/>), read
    /// every frame; empty for a building without inspectable components (every building of the original's data) and for any
    /// other selection. A box whose element has the slot <c>&lt;ComponentSections/&gt;</c> shows them below its own members.
    /// </summary>
    public IReadOnlyList<ComponentSection> Sections { get; private set; } = Array.Empty<ComponentSection>();

    /// <summary>
    /// The shape of the box's members: a change builds the box again (the production box without its input column).
    /// </summary>
    public virtual int Variant => 0;

    /// <summary>
    /// The box's size from its layout size and its own element (the production box without inputs is narrower).
    /// </summary>
    public virtual Vector2 SizeOf(UiElement own, Vector2 size) => size;

    /// <summary>
    /// The selection the box sends its commands through: the view's, or the one given to <see cref="InfoBoxes.Read"/>; null
    /// when there is none.
    /// </summary>
    public MenuSelection? Selection => View?.Selection ?? readSelection;

    /// <summary>
    /// The mods' extensions of this instance (<see cref="InfoBoxes.Extend"/>), in the order they were registered.
    /// </summary>
    public IReadOnlyList<InfoBoxExtension> Extensions => extensions.ConvertAll(e => e.Extension);

    MenuSelection? readSelection;
    List<(InfoBoxes.Extender From, InfoBoxExtension Extension)> extensions = new();

    internal void Init(IInfoBox box, string layoutHeadline, InfoBoxView? view, MenuSelection? selection = null)
    {
        Box = box;
        LayoutHeadline = layoutHeadline;
        Headline = layoutHeadline;
        View = view;
        readSelection = selection;
        extensions = InfoBoxes.ExtensionsOf(this);
    }

    // the extensions whose registration still stands (a mod taken away leaves its instances behind until the box opens again)
    List<(InfoBoxes.Extender From, InfoBoxExtension Extension)> Live()
    {
        extensions.RemoveAll(e => e.From.Removed);
        return extensions;
    }

    /// <summary>
    /// <see cref="Update"/>, then every extension's.
    /// </summary>
    internal void UpdateWithExtensions(IWorldView world, SelectionTarget target, int local)
    {
        Update(world, target, local);
        foreach (var (_, e) in Live()) e.Update(world, target, local);
    }

    /// <summary>
    /// <see cref="Build"/>, then every extension's.
    /// </summary>
    internal void BuildWithExtensions(UiElement own, Vector2 size)
    {
        Build(own, size);
        foreach (var (_, e) in Live()) e.Build(own, size);
    }

    /// <summary>
    /// <see cref="Refresh"/>, then every extension's.
    /// </summary>
    internal void RefreshWithExtensions()
    {
        Refresh();
        foreach (var (_, e) in Live()) e.Refresh();
    }

    /// <summary>
    /// A click on a button of one of the box's good lists: the extensions are asked first, the last registered first; the box's
    /// own <see cref="ListClicked"/> runs when none of them takes the click.
    /// </summary>
    internal void ClickList(UiGoodList list, int index)
    {
        var live = Live();
        for (int i = live.Count - 1; i >= 0; i--)
            if (live[i].Extension.ListClicked(list, index)) return;
        ListClicked(list, index);
    }

    /// <summary>
    /// A good of the box's list <paramref name="list"/> was clicked (the store box's ware and soldier buttons): whether an
    /// extension took the click, the last registered asked first. A box calls it before its own reaction.
    /// </summary>
    protected bool GoodClickedByExtension(string list, Sadk.Engine.Registry.RegistryEntry good)
    {
        var live = Live();
        for (int i = live.Count - 1; i >= 0; i--)
            if (live[i].Extension.GoodClicked(list, good)) return true;
        return false;
    }

    /// <summary>
    /// The box's content for the selected object now: the layout's headline, no help text, and for a selected building its type,
    /// whose name is the headline when the layout gives none (or always, <see cref="HeadlineFromBuilding"/>), and its components'
    /// sections (<see cref="Sections"/>). A box adds its own
    /// content after this; it is called every frame and reuses its buffers.
    /// </summary>
    public virtual void Update(IWorldView world, SelectionTarget target, int local)
    {
        Headline = LayoutHeadline;
        Help = null;
        Building = null;
        Sections = Array.Empty<ComponentSection>();
        if (target.Kind != GameSelection.Building || !world.TryGet<IBuildingView>(target.Id, out var b)) return;
        Building = b.Type?.Definition as BuildingDef;
        Sections = world.View<IComponentView>()?.SectionsOf(target.Id) ?? Array.Empty<ComponentSection>();
        if (Building is not null && (HeadlineFromBuilding || Headline.Length == 0)) Headline = Building.Name;
    }

    /// <summary>
    /// Whether the box's per-frame update writes the selected building's type name into the headline
    /// (<c>InfoBox::SetHeadlineFromBuilding</c> S 006312f0): its headline is the building's name whatever the layout gives, and
    /// it follows the selection when another building of the same box is selected, since the box stays (<c>SetSelectionKind</c>
    /// S 00616f40 initialises a box only when the kind's box changes). The other boxes keep the layout's headline, a building's
    /// name when the layout gives none.
    /// </summary>
    public virtual bool HeadlineFromBuilding => false;

    /// <summary>
    /// Builds the box's members from its element (<see cref="IInfoBox.Members"/> by default).
    /// </summary>
    public virtual void Build(UiElement own, Vector2 size) => View?.BuildMembers(own, Box.Members, size);

    /// <summary>
    /// Writes the members from the content (every frame, after <see cref="Update"/>): the headline follows the content by
    /// default.
    /// </summary>
    public virtual void Refresh() => View?.SetHeadline(Headline);

    /// <summary>
    /// A button of one of the box's good lists was clicked (after its unit focus).
    /// </summary>
    public virtual void ListClicked(UiGoodList list, int index) { }
}

/// <summary>
/// A mod's extension of a box by name (<see cref="InfoBoxes.Extend"/>): one instance per shown instance of the box
/// (<see cref="Part"/>), called after the box's own steps, so it changes what the box shows and what a click does without copying
/// the box. Its <see cref="Update"/> may change the part's content before the part writes its members (the store box's
/// <see cref="DepotBoxPart.SetSlot"/>, the military box's <see cref="MilitaryBoxPart.Content"/>); its <see cref="Refresh"/>
/// draws over the members the part wrote; a click reaches the extensions first.
/// <code><![CDATA[
/// ctx.Own(InfoBoxes.Extend(SelectionKind.Depot, part => new MyStoreMarks()));
///
/// sealed class MyStoreMarks : InfoBoxExtension
/// {
///     public override void Update(IWorldView world, SelectionTarget target, int local)
///     {
///         var store = (DepotBoxPart)Part;
///         for (int i = 0; i < store.List.Count; i++)
///             if (Marked(world, target, store.List[i].Good)) store.SetSlot(i, store.List[i] with { NotAvailable = true });
///     }
///
///     public override bool GoodClicked(string list, RegistryEntry good) => false; // true: the click is the mod's
/// }
/// ]]></code>
/// </summary>
[ModApi]
public abstract class InfoBoxExtension
{
    /// <summary>
    /// The shown box this extends.
    /// </summary>
    public InfoBoxPart Part { get; internal set; } = null!;

    /// <summary>
    /// After the part's <see cref="InfoBoxPart.Update"/>, every frame: reads the world's views and may change the part's
    /// content before it is written.
    /// </summary>
    public virtual void Update(IWorldView world, SelectionTarget target, int local) { }

    /// <summary>
    /// After the part built its members (<see cref="InfoBoxPart.Build"/>): adds members of the extension's own.
    /// </summary>
    public virtual void Build(UiElement own, Vector2 size) { }

    /// <summary>
    /// After the part wrote its members (<see cref="InfoBoxPart.Refresh"/>), every frame.
    /// </summary>
    public virtual void Refresh() { }

    /// <summary>
    /// A button of one of the box's good lists was clicked (after its unit focus): true takes the click, so neither the
    /// extensions registered before nor the box react to it.
    /// </summary>
    public virtual bool ListClicked(UiGoodList list, int index) => false;

    /// <summary>
    /// A good of the box's list <paramref name="list"/> (a member name) was clicked, for the boxes whose click is about a good
    /// (the store box, <see cref="DepotBoxPart.ClickGood"/>): true takes the click.
    /// </summary>
    public virtual bool GoodClicked(string list, Sadk.Engine.Registry.RegistryEntry good) => false;
}

/// <summary>
/// The info box types by name (mods.md §14.3) and the rules that choose one for a selection. The base game's boxes and their
/// choice (<see cref="SelectionRules.Compute"/>) come from core.game's client entry; a mod's choice rules are asked first,
/// the last loaded first, and the original's rule answers when none of them does.
/// </summary>
public static class InfoBoxes
{
    static readonly NamedRegistry<IInfoBox> boxes = new();
    static readonly List<(object Handle, Func<IWorldView, int, SelectionTarget, string?> Choose)> choices = new();
    static readonly List<Extender> extenders = new();

    /// <summary>
    /// A registered extension of a box (<see cref="Extend"/>).
    /// </summary>
    internal sealed class Extender(string box, Func<InfoBoxPart, InfoBoxExtension?> make)
    {
        public string Box { get; } = box;
        public Func<InfoBoxPart, InfoBoxExtension?> Make { get; } = make;
        public volatile bool Removed;
    }

    /// <summary>
    /// Registers an extension of the box <paramref name="box"/> (any box by name, the base game's or a mod's): every shown
    /// instance of it makes one with <paramref name="make"/> (null: none for this instance), called after the box's own steps
    /// (<see cref="InfoBoxExtension"/>). Several extensions of a box stack in load order; a click asks the last loaded first.
    /// Dispose the result to take it away (a box shown keeps none of it after its next step).
    /// </summary>
    [ModApi]
    public static IDisposable Extend(string box, Func<InfoBoxPart, InfoBoxExtension?> make)
    {
        var extender = new Extender(box, make);
        lock (extenders) extenders.Add(extender);
        return new Unregister(() =>
        {
            extender.Removed = true;
            lock (extenders) extenders.Remove(extender);
        });
    }

    // the extensions of a new shown instance of its box
    internal static List<(Extender From, InfoBoxExtension Extension)> ExtensionsOf(InfoBoxPart part)
    {
        var made = new List<(Extender, InfoBoxExtension)>();
        Extender[] all;
        lock (extenders) all = extenders.Where(e => e.Box == part.Box.Name).ToArray();
        foreach (var e in all)
            if (e.Make(part) is { } extension)
            {
                extension.Part = part;
                made.Add((e, extension));
            }
        return made;
    }

    /// <summary>
    /// Registers a box under its name (over an earlier one of that name); dispose the result to take it away.
    /// </summary>
    [ModApi]
    public static IDisposable Register(IInfoBox box) => boxes.Register(box.Name, box);

    /// <summary>
    /// Registers a choice rule in front of the ones before it: it gives the name of the box for the local player's selected
    /// object, or null to leave the choice to the next rule (at last the original's, <see cref="SelectionRules.Compute"/>).
    /// </summary>
    [ModApi]
    public static IDisposable RegisterChoice(Func<IWorldView, int, SelectionTarget, string?> choose)
    {
        var handle = new object();
        lock (choices) choices.Insert(0, (handle, choose));
        return new Unregister(() =>
        {
            lock (choices) choices.RemoveAll(c => c.Handle == handle);
        });
    }

    /// <summary>
    /// The box of a name, null for none (no selection or an unknown name).
    /// </summary>
    public static IInfoBox? Find(string? name) => name is not null && boxes.TryGet(name, out var box) ? box : null;

    /// <summary>
    /// The layout element of the box of a name, null for none.
    /// </summary>
    public static string? ElementOf(string? name) => Find(name)?.Element;

    /// <summary>
    /// The names registered.
    /// </summary>
    public static IReadOnlyList<string> Names => boxes.Names;

    /// <summary>
    /// The box for the local player's selected object (<c>MenuSelection_ComputeSelectionKind</c> S 006156a0): the first choice
    /// rule that gives one, else the original's rule; null for none.
    /// </summary>
    public static string? Choose(IWorldView world, int local, SelectionTarget target)
    {
        lock (choices)
            foreach (var (_, choose) in choices)
                if (choose(world, local, target) is { } name)
                    return name;
        return SelectionRules.Compute(world, local, target);
    }

    /// <summary>
    /// The content of the box of <paramref name="name"/> for the selected object, read without a view (for the tests and the
    /// tools), with the extensions of the box (<see cref="Extend"/>);
    /// <paramref name="layoutHeadline"/> is the layout's headline of the box, <paramref name="selection"/> the one its clicks
    /// send through (<see cref="InfoBoxPart.Selection"/>). Null when the box is unknown or has no shown instance.
    /// </summary>
    public static InfoBoxPart? Read(IWorldView world, string? name, SelectionTarget target, string layoutHeadline = "", int local = -1,
                                    MenuSelection? selection = null)
    {
        if (Find(name) is not { } box || box.Open() is not { } part) return null;
        part.Init(box, layoutHeadline, null, selection);
        part.UpdateWithExtensions(world, target, local);
        return part;
    }

    sealed class Unregister(Action remove) : IDisposable
    {
        Action? remove = remove;

        public void Dispose() => Interlocked.Exchange(ref remove, null)?.Invoke();
    }
}
