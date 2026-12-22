using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// An info box type of the in-match selection by name (mods.md §14.3; <c>nMenu::InfoBox</c> and its kinds, ingame-ui.md §3.6):
/// what the selection of its name shows. The base game's are the original's boxes (<see cref="SelectionKind"/>); a mod
/// registers its own (<see cref="InfoBoxes.Registry"/>) and a layer of <c>selection.box</c> that picks it
/// (<see cref="ISelectionBoxRule"/>).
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
    /// the actions mods add to the box by name (<see cref="SelectionActions.Add"/>) take the hidden buttons after these.
    /// It runs on the thread that holds the world, with a copy of the selection whose <see cref="MenuSelection.World"/> is the
    /// live world (docs/remake/sim-boundary.md §4.4): it reads the selection and the world and returns names, nothing else.
    /// </summary>
    [ReadsWorld]
    IReadOnlyList<string?> Actions(MenuSelection selection);

    /// <summary>
    /// The box was chosen for the selection (<c>SetSelectionKind</c> S 00616f40, after the attack slider was hidden).
    /// </summary>
    void Selected(MenuSelection selection);

    /// <summary>
    /// The box's per-frame update keeps its object (in mode 1): false closes it with <c>ResetAndRefresh(0)</c> S 00617db0, so
    /// the box of the object's new kind opens. It runs on the thread that holds the world, as <see cref="Actions"/> does.
    /// </summary>
    [ReadsWorld]
    bool Keeps(MenuSelection selection);

    /// <summary>
    /// The box's per-frame update chooses its object's box again every frame and switches to the new one without a reset (the
    /// sacrifice boxes, S 00637340 and S 00636d80).
    /// </summary>
    bool Rechooses { get; }

    /// <summary>
    /// A new shown instance of the box: how it builds and writes its members from its content (<see cref="BoxContent"/>); null
    /// when the info box view does not show it (the build menu shows the create-building box). The view asks for one when it
    /// keeps no built box of this type to show again (<see cref="InfoBoxPart"/>, docs/remake/mod-api.md M12 "Kept info boxes").
    /// </summary>
    InfoBoxPart? Open();
}

/// <summary>
/// An info box type made of its parts: <see cref="IInfoBox"/> with every member given at construction or overridden.
/// <code><![CDATA[
/// ctx.Register(InfoBoxes.Registry, "mymod.well", new InfoBox("mymod.well", "infoboxBuildingDefault", () => new MyWellPart())
/// {
///     Members = new BoxMember[] { new("contWorker", "picture", null) },
///     ActionsOf = s => new[] { GameActions.BuildingDestroy, "mymod.refill", null, null },
/// });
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
    [ReadsWorld]
    public Func<MenuSelection, IReadOnlyList<string?>>? ActionsOf { get; init; }

    /// <summary>
    /// The box's own step when it is chosen (<see cref="IInfoBox.Selected"/>).
    /// </summary>
    public Action<MenuSelection>? OnSelected { get; init; }

    /// <summary>
    /// The per-frame keep test (<see cref="IInfoBox.Keeps"/>); the box stays when null.
    /// </summary>
    [ReadsWorld]
    public Func<MenuSelection, bool>? KeepsWhen { get; init; }

    public bool Rechooses { get; init; }

    [ReadsWorld]
    public virtual IReadOnlyList<string?> Actions(MenuSelection selection) => ActionsOf?.Invoke(selection) ?? NoActions;

    public virtual void Selected(MenuSelection selection) => OnSelected?.Invoke(selection);

    [ReadsWorld]
    public virtual bool Keeps(MenuSelection selection) => KeepsWhen?.Invoke(selection) ?? true;

    public virtual InfoBoxPart? Open() => open();

    /// <summary>
    /// Four hidden buttons.
    /// </summary>
    public static IReadOnlyList<string?> NoActions { get; } = new string?[4];
}

/// <summary>
/// What an info box shows of the selected object (docs/remake/sim-boundary.md §4.4): plain data, read from the world's views by
/// the thread that holds the world (<see cref="Read"/>) and handed to the main thread with a frame, where the box's shown
/// instance writes its members from it (<see cref="InfoBoxPart.Refresh"/>). The common content is the headline, the help
/// button's text, the building whose tip the help button shows and its components' sections; a box derives its own
/// (<see cref="InfoBoxPart{TContent}"/>). A content object is filled again every frame and keeps its buffers; it holds values
/// and registry entries, never a view of the world.
/// <code><![CDATA[
/// sealed class WellContent : BoxContent
/// {
///     public int Water { get; private set; }
///
///     public override void Read(IWorldView world, SelectionTarget target, int local)
///     {
///         base.Read(world, target, local);
///         Water = world.View<IWellView>()?.WaterOf(target.Id) ?? 0;
///     }
/// }
///
/// sealed class WellPart : InfoBoxPart<WellContent>
/// {
///     public override void Refresh()
///     {
///         base.Refresh();
///         if (View?.Member("water") is UiNode { Label: { } label }) label.Text = Shown.Water.ToString();
///     }
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public class BoxContent
{
    Dictionary<Type, object>? extras;

    /// <summary>
    /// The layout's headline of the box (a text key, empty when the layout gives none).
    /// </summary>
    public string LayoutHeadline { get; internal set; } = "";

    /// <summary>
    /// The headline (a text key): the layout's, a building's name, or what the box writes.
    /// </summary>
    public string Headline { get; set; } = "";

    /// <summary>
    /// The help button's tooltip (a text key), null for none.
    /// </summary>
    public string? Help { get; set; }

    /// <summary>
    /// The selected building's type, whose tip the help button shows (<c>InfoBox::UpdateHelpText</c> S 006316e0); null when the
    /// selection is no building.
    /// </summary>
    public BuildingDef? Building { get; protected set; }

    /// <summary>
    /// The panel sections of the selected entity's components, whatever its kind (mods.md §14.2, docs/remake/mod-api.md §5.6,
    /// <see cref="IComponentView.SectionsOf(ComponentHolder)"/>); empty for an entity without inspectable components (every one
    /// of the original's data) and for a selection of no entity. A box whose element has the slot
    /// <c>&lt;ComponentSections/&gt;</c> shows them below its own members.
    /// </summary>
    public IReadOnlyList<ComponentSection> Sections { get; private set; } = Array.Empty<ComponentSection>();

    /// <summary>
    /// The holder <see cref="Sections"/> belong to (the selected entity of its kind), whose components a section's button acts on.
    /// </summary>
    [ModApi(Since = "0.4")]
    public ComponentHolder Holder { get; private set; }

    /// <summary>
    /// The selected object the content was read for.
    /// </summary>
    public SelectionTarget Target { get; private set; } = SelectionTarget.None;

    /// <summary>
    /// The local player the content was read for.
    /// </summary>
    public int Local { get; private set; } = -1;

    /// <summary>
    /// Whether the selected building's type name is the headline whatever the layout gives
    /// (<c>InfoBox::SetHeadlineFromBuilding</c> S 006312f0): it follows the selection when another building of the same box is
    /// selected, since the box stays (<c>SetSelectionKind</c> S 00616f40 initialises a box only when the kind's box changes). The
    /// other boxes keep the layout's headline, a building's name when the layout gives none.
    /// </summary>
    public virtual bool HeadlineFromBuilding => false;

    /// <summary>
    /// Reads the content for the selected object now, on the thread that holds the world: the layout's headline, no help text,
    /// and for a selected building its type, whose name is the headline when the layout gives none (or always,
    /// <see cref="HeadlineFromBuilding"/>), and its components' sections. A box adds its own content after this; it is called
    /// for every frame and reuses its buffers.
    /// </summary>
    [ReadsWorld]
    public virtual void Read(IWorldView world, SelectionTarget target, int local)
    {
        Target = target;
        Local = local;
        Headline = LayoutHeadline;
        Help = null;
        Building = null;
        Sections = Array.Empty<ComponentSection>();
        Holder = default;
        // the selected entity's components, whatever its kind: a building's, a flag's, a street's, a ship's, a settler's
        if (target.Id.IsValid && world.TryGet<IEntityView>(target.Id, out var entity))
        {
            Holder = ComponentHolder.Entity(entity.Kind, target.Id);
            Sections = world.View<IComponentView>()?.SectionsOf(Holder) ?? Array.Empty<ComponentSection>();
        }
        if (target.Kind != GameSelection.Building || !world.TryGet<IBuildingView>(target.Id, out var b)) return;
        Building = b.Type?.Definition as BuildingDef;
        if (Building is not null && (HeadlineFromBuilding || Headline.Length == 0)) Headline = Building.Name;
    }

    /// <summary>
    /// A mod's own data beside the box's content, one object per type: an extension's reader
    /// (<see cref="InfoBoxes.Extensions"/>) fills it on the thread that holds the world, and its shown part
    /// (<see cref="InfoBoxExtension"/>) reads it on the main thread. The object stays with the content and is filled again every
    /// frame, so it keeps its buffers.
    /// </summary>
    public T Extra<T>() where T : class, new()
    {
        extras ??= new Dictionary<Type, object>();
        if (!extras.TryGetValue(typeof(T), out var extra)) extras[typeof(T)] = extra = new T();
        return (T)extra;
    }

    /// <summary>
    /// <see cref="Read"/> for the box of a name with its layout's headline, then every content reader of the box
    /// (<see cref="InfoBoxes.Extensions"/>) in the order they were registered.
    /// </summary>
    [ReadsWorld]
    public void ReadFor(IWorldView world, string box, string layoutHeadline, SelectionTarget target, int local)
    {
        LayoutHeadline = layoutHeadline;
        Read(world, target, local);
        foreach (var read in InfoBoxes.ContentReadersOf(box)) read(world, target, local, this);
    }
}

/// <summary>
/// A mod's reader of a box's content (<see cref="InfoBoxes.Extensions"/>): after the box's own <see cref="BoxContent.Read"/>,
/// on the thread that holds the world, it may change the content (the store box's <see cref="DepotBoxContent.SetSlot"/>, the
/// military box's <see cref="MilitaryShown.Content"/>) and fill data of its own (<see cref="BoxContent.Extra{T}"/>).
/// </summary>
[ModApi(Since = "0.3")]
public delegate void BoxContentReader(IWorldView world, SelectionTarget target, int local, BoxContent content);

/// <summary>
/// The standing question of a shown info box (docs/remake/sim-boundary.md §4.4): its content for the selected object, read by
/// the thread that holds the world with every frame and filled into the content object the frame's slot had before.
/// </summary>
/// <param name="Box">the box's name</param>
/// <param name="Target">the selected object</param>
/// <param name="Local">the local player</param>
/// <param name="LayoutHeadline">the layout's headline of the box</param>
/// <param name="Make">makes an empty content object of the box (<see cref="InfoBoxPart.NewContent"/>)</param>
[ModApi(Since = "0.3")]
public sealed record BoxContentQuery(string Box, SelectionTarget Target, int Local, string LayoutHeadline, Func<BoxContent> Make) : IWorldRefill<BoxContent>
{
    public BoxContent Answer(IWorldView live, BoxContent? into)
    {
        var content = into ?? Make();
        content.ReadFor(live, Box, LayoutHeadline, Target, Local);
        return content;
    }
}

/// <summary>
/// A shown info box (<see cref="IInfoBox.Open"/>) on the main thread: the members it builds (<see cref="Build"/>) and writes
/// every frame (<see cref="Refresh"/>) from its content (<see cref="Shown"/>), which the thread that holds the world read
/// (<see cref="BoxContent"/>). A box with content of its own derives from <see cref="InfoBoxPart{TContent}"/>. Without a view
/// (<see cref="InfoBoxes.Read"/>) only the content is read.
/// <para>
/// A mod's instance, and an instance a mod extends (<see cref="InfoBoxes.Extensions"/>), is one per opening: made, built and
/// written for the opening, and dropped when the box closes. The view keeps core.game's own instances with their members
/// (<see cref="InfoBoxView"/>, docs/remake/mod-api.md M12 "Kept info boxes") and shows such an instance again for the next
/// object of its box: the same instance is written by <see cref="Refresh"/> for the new object, as when the selection moves to
/// another object of the box while it shows.
/// </para>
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
    /// The content shown now: the one read for the frame that is drawn (it changes with every frame, so nothing keeps it past
    /// the frame); an empty one before the first was read.
    /// </summary>
    [ModApi(Since = "0.3")]
    public BoxContent Shown { get; private set; } = new();

    /// <summary>
    /// An empty content object of this box (<see cref="BoxContent"/> for a box without content of its own). It only makes the
    /// object: it is also called by the thread that holds the world.
    /// </summary>
    [ModApi(Since = "0.3")]
    public virtual BoxContent NewContent() => new();

    /// <summary>
    /// The layout's headline of the box (a text key, empty when the layout gives none).
    /// </summary>
    public string LayoutHeadline { get; private set; } = "";

    /// <summary>
    /// The headline (a text key): the content's (<see cref="BoxContent.Headline"/>).
    /// </summary>
    public string Headline => Shown.Headline;

    /// <summary>
    /// The help button's tooltip (a text key), null for none: the content's.
    /// </summary>
    public string? Help => Shown.Help;

    /// <summary>
    /// The selected building's type (<see cref="BoxContent.Building"/>); null when the selection is no building.
    /// </summary>
    public BuildingDef? Building => Shown.Building;

    /// <summary>
    /// The panel sections of the selected entity's components (<see cref="BoxContent.Sections"/>).
    /// </summary>
    public IReadOnlyList<ComponentSection> Sections => Shown.Sections;

    /// <summary>
    /// The holder of <see cref="Sections"/> (<see cref="BoxContent.Holder"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public ComponentHolder Holder => Shown.Holder;

    /// <summary>
    /// Whether the headline is the selected building's type name (<see cref="BoxContent.HeadlineFromBuilding"/>).
    /// </summary>
    public bool HeadlineFromBuilding => Shown.HeadlineFromBuilding;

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
    /// The mods' extensions of this instance (<see cref="InfoBoxes.Extensions"/>), in the order they were registered.
    /// </summary>
    public IReadOnlyList<InfoBoxExtension> Extensions => extensions.ConvertAll(e => e.Extension);

    MenuSelection? readSelection;
    List<(RegistryEntry<BoxExtension> From, InfoBoxExtension Extension)> extensions = new();

    /// <summary>
    /// Whether a view built members for the instance (<see cref="InfoBoxView"/>): a further build, or the kept instance shown
    /// again, first resets what the instance remembers of them (<see cref="Reopened"/>).
    /// </summary>
    internal bool BuiltOnce { get; set; }

    /// <summary>
    /// Whether mods extend the instance (<see cref="InfoBoxes.Extensions"/>, extensions made when it opened).
    /// </summary>
    internal bool Extended => extensions.Count > 0;

    /// <summary>
    /// After the instance and its extensions built their members, before the first <see cref="Refresh"/>: the base game's boxes
    /// note here how their build left the members that their refresh writes only for some objects.
    /// </summary>
    internal virtual void AfterBuild() { }

    /// <summary>
    /// The view shows this kept instance again for another object (or builds it new members): what the instance remembers of
    /// its members, and the members its refresh writes only for some objects, go back to how their build left them, so the next
    /// <see cref="Refresh"/> writes them as for a box built anew (docs/remake/mod-api.md M12 "Kept info boxes").
    /// </summary>
    internal virtual void Reopened() { }

    /// <summary>
    /// Whether the kept instance can show the content read now in the members built before: false when its refresh leaves a
    /// member as the last object wrote it for this content (a box without its object, a member the content has no value for);
    /// the view then builds the box anew.
    /// </summary>
    internal virtual bool ShowsAgain => true;

    internal void Init(IInfoBox box, string layoutHeadline, InfoBoxView? view, MenuSelection? selection = null)
    {
        Box = box;
        LayoutHeadline = layoutHeadline;
        Shown = NewContent();
        Shown.LayoutHeadline = layoutHeadline;
        Shown.Headline = layoutHeadline;
        View = view;
        readSelection = selection;
        extensions = InfoBoxes.ExtensionsOf(this);
    }

    /// <summary>
    /// The content the part shows from now on (the frame's answer of <see cref="BoxContentQuery"/>).
    /// </summary>
    internal void Show(BoxContent content) => Shown = content;

    /// <summary>
    /// Reads the part's own content for the selected object now, with the box's content readers; on the thread that holds the
    /// world (the tests and the tools, <see cref="InfoBoxes.Read"/>).
    /// </summary>
    [ReadsWorld]
    public void Read(IWorldView world, SelectionTarget target, int local) => Shown.ReadFor(world, Box.Name, LayoutHeadline, target, local);

    // the extensions whose registration still stands (a mod taken away leaves its instances behind until the box opens again)
    List<(RegistryEntry<BoxExtension> From, InfoBoxExtension Extension)> Live()
    {
        extensions.RemoveAll(e => !InfoBoxes.Stands(e.From));
        return extensions;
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
    /// Builds the box's members from its element (<see cref="IInfoBox.Members"/> by default).
    /// </summary>
    public virtual void Build(UiElement own, Vector2 size) => View?.BuildMembers(own, Box.Members, size);

    /// <summary>
    /// Writes the members from the content (every frame, <see cref="Shown"/>): the headline follows the content by default.
    /// </summary>
    public virtual void Refresh() => View?.SetHeadline(Headline);

    /// <summary>
    /// A button of one of the box's good lists was clicked (after its unit focus).
    /// </summary>
    public virtual void ListClicked(UiGoodList list, int index) { }
}

/// <summary>
/// A shown info box with content of its own: <see cref="Shown"/> is the box's content type, of which
/// <see cref="NewContent"/> makes an empty one.
/// </summary>
[ModApi(Since = "0.3")]
public abstract class InfoBoxPart<TContent> : InfoBoxPart where TContent : BoxContent, new()
{
    /// <summary>
    /// The content shown now (<see cref="InfoBoxPart.Shown"/>).
    /// </summary>
    public new TContent Shown => (TContent)base.Shown;

    public override BoxContent NewContent() => new TContent();
}

/// <summary>
/// A mod's extension of a box by name (<see cref="InfoBoxes.Extensions"/>): one instance per shown instance of the box
/// (<see cref="Part"/>), on the main thread, called after the box's own steps, so it changes what the box shows and what a
/// click does without copying the box. Its <see cref="Refresh"/> draws over the members the part wrote; a click reaches the
/// extensions first. What it shows of the world comes with the box's content: a content reader of the mod
/// (<see cref="InfoBoxes.Extensions"/>) runs on the thread that holds the world after the box's own
/// <see cref="BoxContent.Read"/>, changes the content there (the store box's <see cref="DepotBoxContent.SetSlot"/>, the
/// military box's <see cref="MilitaryShown.Content"/>) and fills the mod's own data (<see cref="BoxContent.Extra{T}"/>), which
/// the extension reads from <c>Part.Shown</c>. An extension never reads the world itself.
/// <code><![CDATA[
/// ctx.Register(InfoBoxes.Extensions, "mymod.storeMarks", new BoxExtension(SelectionKind.Depot, part => new MyStoreMarks(), (world, target, local, content) =>
/// {
///     var store = (DepotBoxContent)content;
///     var marks = content.Extra<MyMarks>();
///     marks.Depot = target.Id;
///     for (int i = 0; i < store.List.Count; i++)
///         if (Marked(world, target, store.List[i].Good)) store.SetSlot(i, store.List[i] with { NotAvailable = true });
/// }));
///
/// sealed class MyStoreMarks : InfoBoxExtension
/// {
///     // true: the click is the mod's
///     public override bool GoodClicked(string list, RegistryEntry good) => Part.Shown.Extra<MyMarks>().Depot.IsValid && false;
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
    /// The box opened and the extension has its <see cref="Part"/> (with the selection, <see cref="InfoBoxPart.Selection"/>),
    /// before the box's content is asked for the first time: what the mod's content reader needs from the main thread is set
    /// here.
    /// </summary>
    [ModApi(Since = "0.3")]
    public virtual void Opened() { }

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
/// An extension of the info box of a name (<see cref="InfoBoxes.Extensions"/>): what it shows in every shown instance of the
/// box, and what it reads for that on the thread that holds the world; either may be left out.
/// </summary>
/// <param name="Box">the box's name, the base game's or a mod's</param>
/// <param name="Make">makes the extension of a shown instance (null result: none for this instance), called after the box's
/// own steps (<see cref="InfoBoxExtension"/>); null for a reader alone</param>
/// <param name="Read">runs after the box's own <see cref="BoxContent.Read"/> on the thread that holds the world, every frame
/// the box is shown, and may change the content and fill the mod's own data (<see cref="BoxContentReader"/>); null for none</param>
[ModApi(Since = "0.4")]
public sealed record BoxExtension(string Box, Func<InfoBoxPart, InfoBoxExtension?>? Make = null, [ReadsWorld] BoxContentReader? Read = null);

/// <summary>
/// An action added to the box of a name (<see cref="SelectionActions.BoxActions"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record BoxAction(string Box, string Action);

/// <summary>
/// The info box types by name (mods.md §14.3, §14.5) and their extensions: two registries. The base game's boxes
/// (<see cref="OriginalInfoBoxes"/>) come from core.game's client entry; which box a selected object opens is the presentation
/// rule <c>selection.box</c> (<see cref="ISelectionBoxRule"/>), whose base is the original's rule
/// (<see cref="SelectionRules.Compute"/>).
/// <code><![CDATA[
/// ctx.Register(InfoBoxes.Registry, box.Name, box);
/// ctx.Register(InfoBoxes.Extensions, "mymod.depotRefusals", new BoxExtension(SelectionKind.Depot, _ => new RefusalBox(), Read));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class InfoBoxes
{
    /// <summary>
    /// The boxes by name: an entry under a registered name replaces that box while it stands.
    /// </summary>
    public static readonly RegistryKey<IInfoBox> Registry = new("core.game.infoBoxes");

    /// <summary>
    /// The extensions of the boxes, by a name of the mod's (<see cref="BoxExtension"/>). Several extensions of a box stack in
    /// the order registered; a click asks the last registered first, and the content readers run in the order registered. An
    /// extension taken away is gone from a shown box after its next step.
    /// </summary>
    public static readonly RegistryKey<BoxExtension> Extensions = new("core.game.infoBoxExtensions", RegistryTie.Registration);

    static Registry<IInfoBox> boxes => RegistrySet.Current.Get(Registry);

    // per snapshot of the extensions, each box's content readers in registration order: the thread that holds the world reads
    // them every frame without a lock or an allocation
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<string, BoxContentReader[]>> readersOf = new();

    // the content readers of a box, in registration order
    internal static BoxContentReader[] ContentReadersOf(string box)
    {
        var entries = RegistrySet.Current.Get(Extensions).Entries;
        var byBox = readersOf.GetValue(entries, _ => entries.Where(e => e.Value.Read is not null).GroupBy(e => e.Value.Box, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Value.Read!).ToArray(), StringComparer.Ordinal));
        return byBox.GetValueOrDefault(box) ?? Array.Empty<BoxContentReader>();
    }

    // whether an extension a shown box made its part from is still registered: the name's entry in effect has the same
    // extension (an entry record is made anew whenever the registry changes, so it is compared by its value)
    internal static bool Stands(RegistryEntry<BoxExtension> extension) =>
        RegistrySet.Current.Get(Extensions).Find(extension.Name) is { } now && Equals(now.Value, extension.Value);

    // the extensions of a new shown instance of its box
    internal static List<(RegistryEntry<BoxExtension> From, InfoBoxExtension Extension)> ExtensionsOf(InfoBoxPart part)
    {
        var made = new List<(RegistryEntry<BoxExtension>, InfoBoxExtension)>();
        foreach (var e in RegistrySet.Current.Get(Extensions).Entries)
            if (e.Value.Box == part.Box.Name && e.Value.Make?.Invoke(part) is { } extension)
            {
                extension.Part = part;
                extension.Opened();
                made.Add((e, extension));
            }
        return made;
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
    /// The content of the box of <paramref name="name"/> for the selected object, read without a view on the thread that holds
    /// the world (for the tests and the tools), with the content readers and the extensions of the box
    /// (<see cref="Extensions"/>);
    /// <paramref name="layoutHeadline"/> is the layout's headline of the box, <paramref name="selection"/> the one its clicks
    /// send through (<see cref="InfoBoxPart.Selection"/>). Null when the box is unknown or has no shown instance.
    /// </summary>
    [ReadsWorld]
    public static InfoBoxPart? Read(IWorldView world, string? name, SelectionTarget target, string layoutHeadline = "", int local = -1,
                                    MenuSelection? selection = null)
    {
        if (Find(name) is not { } box || box.Open() is not { } part) return null;
        part.Init(box, layoutHeadline, null, selection);
        part.Read(world, target, local);
        return part;
    }

}
