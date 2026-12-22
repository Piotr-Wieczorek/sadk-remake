using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the info boxes a view keeps were built from (<see cref="InfoBoxView"/>, docs/remake/mod-api.md M12 "Kept info boxes"):
/// the world whose objects they show, the player's language, the interface's size and the registries their build reads (the
/// boxes, their extensions, the component rows' kinds, the widget kinds, the layout fonts and the button styles, each as the
/// snapshot of its entries, which a registration that comes or goes replaces). The layout and templates a box was built from
/// are its own (<see cref="UiTemplates.Element"/> gives another element once their documents changed). Kept boxes show again
/// only while all of it is the same.
/// </summary>
/// <param name="World">the world the boxes read (the match host's world; a new match, a load or a resync has another)</param>
/// <param name="Language">the player's language (<see cref="Sadk.Engine.Text.Locale.Language"/>)</param>
/// <param name="Scale">the interface's size (<see cref="UiScale.Factor"/>)</param>
/// <param name="Boxes">the entries of <see cref="InfoBoxes.Registry"/></param>
/// <param name="Extensions">the entries of <see cref="InfoBoxes.Extensions"/></param>
/// <param name="RowKinds">the entries of <see cref="ComponentRows.Registry"/></param>
/// <param name="WidgetKinds">the entries of <see cref="UiWidgetKinds.Registry"/></param>
/// <param name="Fonts">the entries of <see cref="UiLayoutFonts.Registry"/></param>
/// <param name="ButtonStyles">the entries of <see cref="UiButtonStyles.Registry"/></param>
public readonly record struct InfoBoxSources(IWorldView? World, string Language, float Scale, object Boxes, object Extensions, object RowKinds,
                                             object WidgetKinds, object Fonts, object ButtonStyles)
{
    /// <summary>
    /// The sources now, in the current registry scope (<see cref="RegistrySet.Current"/>), for the world, the language and the
    /// interface size given.
    /// </summary>
    public static InfoBoxSources Now(IWorldView? world, string language, float scale) =>
        new(world, language, scale, InfoBoxes.Registry.Current.Entries, InfoBoxes.Extensions.Current.Entries, ComponentRows.Registry.Current.Entries,
            UiWidgetKinds.Registry.Current.Entries, UiLayoutFonts.Registry.Current.Entries, UiButtonStyles.Registry.Current.Entries);

    // the registries' snapshots compare as themselves: a snapshot is made anew whenever an entry comes or goes
    public bool Equals(InfoBoxSources other) =>
        ReferenceEquals(World, other.World) && string.Equals(Language, other.Language, StringComparison.Ordinal) && Scale.Equals(other.Scale)
        && ReferenceEquals(Boxes, other.Boxes) && ReferenceEquals(Extensions, other.Extensions) && ReferenceEquals(RowKinds, other.RowKinds)
        && ReferenceEquals(WidgetKinds, other.WidgetKinds) && ReferenceEquals(Fonts, other.Fonts) && ReferenceEquals(ButtonStyles, other.ButtonStyles);

    public override int GetHashCode() => HashCode.Combine(Language, Scale);
}

/// <summary>
/// The built info boxes a view keeps (<see cref="InfoBoxView"/>, docs/remake/mod-api.md M12 "Kept info boxes"): one per info box
/// type (<see cref="IInfoBox"/>, by reference), so they are bounded by the boxes the registry has and no count is fixed. All of
/// them are dropped at once when what they were built from changes (<see cref="InfoBoxSources"/>): the view frees an idle box's
/// nodes through the drop action it passes.
/// </summary>
/// <typeparam name="T">the view's record of a built box</typeparam>
public sealed class KeptBoxes<T> where T : class
{
    readonly Dictionary<IInfoBox, T> kept = new(ReferenceEqualityComparer.Instance);
    InfoBoxSources from;
    bool started;

    /// <summary>
    /// The boxes kept.
    /// </summary>
    public int Count => kept.Count;

    /// <summary>
    /// The boxes kept, in no particular order.
    /// </summary>
    public Dictionary<IInfoBox, T>.ValueCollection All => kept.Values;

    /// <summary>
    /// The sources the kept boxes were built from.
    /// </summary>
    public InfoBoxSources From => from;

    /// <summary>
    /// The kept box of <paramref name="box"/>, null for none; every kept box is dropped first (<paramref name="drop"/>) when the
    /// sources are not those they were built from.
    /// </summary>
    public T? Find(IInfoBox box, in InfoBoxSources now, Action<T> drop)
    {
        Check(now, drop);
        return kept.GetValueOrDefault(box);
    }

    /// <summary>
    /// Keeps <paramref name="built"/> as the box of <paramref name="box"/>, built from <paramref name="now"/>: the one kept
    /// before for it is dropped (<paramref name="drop"/>), and every other one too when the sources changed.
    /// </summary>
    public void Keep(IInfoBox box, T built, in InfoBoxSources now, Action<T> drop)
    {
        Check(now, drop);
        if (kept.Remove(box, out var old) && !ReferenceEquals(old, built)) drop(old);
        kept[box] = built;
    }

    /// <summary>
    /// Whether <paramref name="built"/> is the box kept for <paramref name="box"/>.
    /// </summary>
    public bool Holds(IInfoBox? box, T built) => box is not null && kept.TryGetValue(box, out var k) && ReferenceEquals(k, built);

    /// <summary>
    /// Whether the kept boxes were built from <paramref name="now"/> (true while none is kept).
    /// </summary>
    public bool BuiltFrom(in InfoBoxSources now) => !started || from.Equals(now);

    /// <summary>
    /// Lets go of <paramref name="built"/> without dropping it, when it is the box kept for <paramref name="box"/> (its holder
    /// frees it).
    /// </summary>
    public void Forget(IInfoBox? box, T built)
    {
        if (Holds(box, built)) kept.Remove(box!);
    }

    /// <summary>
    /// Drops every kept box (<paramref name="drop"/>).
    /// </summary>
    public void DropAll(Action<T> drop)
    {
        if (kept.Count == 0) return;
        var all = kept.Values.ToArray();
        kept.Clear();
        foreach (var b in all) drop(b);
    }

    void Check(in InfoBoxSources now, Action<T> drop)
    {
        if (started && from.Equals(now)) return;
        DropAll(drop);
        from = now;
        started = true;
    }
}
