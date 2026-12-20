using System.Numerics;
using System.Runtime.CompilerServices;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// Which of the three lifts of the info overlay's building template (<c>offsetSmall</c>, <c>offsetMedium</c>,
/// <c>offsetLarge</c>, <see cref="InfoMaps.InfoMapRules.Lift"/>) a placement class's buildings take.
/// </summary>
[ModApi(Since = "0.4")]
public enum PlotLift
{
    /// <summary>The class gives no lift (the next class of the mask decides; none at all: no lift).</summary>
    None,

    /// <summary><c>offsetSmall</c>.</summary>
    Small,

    /// <summary><c>offsetMedium</c>.</summary>
    Medium,

    /// <summary><c>offsetLarge</c>.</summary>
    Large,
}

/// <summary>
/// The presentation of a placement class (<see cref="IPlacementClass"/>, docs/remake/mods.md §14.6), an entry of
/// <see cref="PlotLooks.Registry"/> under the class's name: what the build menu, the construction overlay, the info overlay, the
/// demolition and the selection show of a building or a cell of the class. A building type's size mask, or a cell's
/// construction flags, carry the bits of several classes; each value says how the classes of one mask are weighed
/// (<see cref="PlotLookSet"/>), which for the base game's five gives the original's tests of the bits. A value left unset
/// (−1, null, <see cref="PlotLift.None"/>) leaves the choice to the mask's other classes.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record PlotLook
{
    /// <summary>
    /// The build menu's tab (<c>tabButton0..4</c>, <see cref="BuildMenuModel.Tabs"/>) a type of the class is listed on, −1 for
    /// none: a type's tab is the one of its lowest class that has one (<see cref="PlotLookSet.Tab"/>); the menu opens on the
    /// tab of the cell's highest class that has one (<see cref="PlotLookSet.OpeningTab"/>).
    /// </summary>
    public int Tab { get; init; } = -1;

    /// <summary>
    /// The construction overlay's icon (<see cref="ConstructionIcons.IconIndex(uint, PlotLookSet)"/>: 0 large, 1 medium, 2
    /// small, 3 mine, 4 harbour, before the flag's and the military's modifiers) a cell of the class shows, −1 for none: of a
    /// cell's classes the one with the lowest icon wins.
    /// </summary>
    public int Icon { get; init; } = -1;

    /// <summary>
    /// The build menu's help text key while it is opened on a cell of the class, null for none: the cell's highest class that
    /// names one gives it (<see cref="PlotLookSet.HelpKey"/>), else <see cref="PlotLooks.CreateBuildingHelp"/>.
    /// </summary>
    public string? HelpKey { get; init; }

    /// <summary>
    /// The info overlay's lift for a building of the class: a type's is the one of its lowest class that gives one.
    /// </summary>
    public PlotLift Lift { get; init; }

    /// <summary>
    /// The particle effect of the demolition of a building of the class, null for none: a type's is the one of its lowest class
    /// that names one, else <see cref="PlotLooks.SmallDust"/>.
    /// </summary>
    public string? Dust { get; init; }

    /// <summary>
    /// Whether a click on a cell of a building's extent next to its anchor (directions 0, 1 and 2) picks a building of the
    /// class (<see cref="Selection.SelectionRules.BuildingAtOrAdjacent"/>); null leaves it to the mask's next class: a type's
    /// is the one of its lowest class that says it, else false.
    /// </summary>
    public bool? PickedFromExtent { get; init; }
}

/// <summary>
/// The presentation of the placement classes (<see cref="PlotLook"/>) by the class's name: a registry. core.game registers the
/// base game's five (<see cref="Register"/>), the values of the original's tests of the size mask's bits; a mod gives its own
/// class a look under the class's name, or replaces one of the base game's:
/// <code><![CDATA[
/// ctx.Register(PlotLooks.Registry, "terraces.class.terrace", new PlotLook { Tab = 1, Icon = 1, Lift = PlotLift.Medium });
/// ]]></code>
/// A class without a look shows nothing of its own: its types are listed on the tab of their other classes or on none.
/// </summary>
[ModApi(Since = "0.4")]
public static class PlotLooks
{
    /// <summary>
    /// The looks by the placement class's name (<see cref="PlacementClassNames"/>, a mod's class).
    /// </summary>
    public static readonly RegistryKey<PlotLook> Registry = new("core.game.plotLooks");

    /// <summary>
    /// The help text key when no class of the cell names one (<c>InfoBoxCreateBuilding::UpdateHelpText</c> S 00634a90, an
    /// executable constant).
    /// </summary>
    public const string CreateBuildingHelp = "!Infobox_CreateBuilding_Help";

    /// <summary>
    /// The demolition's dust when no class of the type names one (<c>Building::StartDemolition</c> S 006ab840, an executable
    /// constant).
    /// </summary>
    public const string SmallDust = "SmallDemolitionDust";

    /// <summary>
    /// Registers the base game's looks for <paramref name="to"/> (core.game's client entry point; a test or a tool without a client
    /// mod set for an owner of its choice): the original's tests of the size mask's bits 0..4, each the class of its bit.
    /// <list type="bullet">
    /// <item><description>the tab: the mask's lowest bit among 0..4 (<c>RebuildBuildingButtons</c> S 00634db0); the opening tab
    /// the filter's highest (<c>TabControl::SelectTab</c>);</description></item>
    /// <item><description>the icon: 0x4 first, then 0x2, 0x1, 0x8, 0x10 (S 006b36d0);</description></item>
    /// <item><description>the help key: 0x10 <c>!Infobox_Anchor_Help</c>, else 0x08 <c>!Infobox_Mine_Help</c> (S 00634a90);</description></item>
    /// <item><description>the lift: the first of bits 0, 1, 2 (S 0063e770);</description></item>
    /// <item><description>the dust: <c>DemolitionDust</c> with bit 0x4 (S 006ab840);</description></item>
    /// <item><description>picked from the extent: bit 2 set and bit 1 clear (<c>FindBuildingAtOrAdjacentCell</c> S 00558990):
    /// the medium class says no, the large class yes, the others nothing.</description></item>
    /// </list>
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(Registry, PlacementClassNames.Small, new PlotLook { Tab = 0, Icon = 2, Lift = PlotLift.Small });
        to.Register(Registry, PlacementClassNames.Medium, new PlotLook { Tab = 1, Icon = 1, Lift = PlotLift.Medium, PickedFromExtent = false });
        to.Register(Registry, PlacementClassNames.Large,
            new PlotLook { Tab = 2, Icon = 0, Lift = PlotLift.Large, Dust = "DemolitionDust", PickedFromExtent = true });
        to.Register(Registry, PlacementClassNames.Mine, new PlotLook { Tab = 3, Icon = 3, HelpKey = "!Infobox_Mine_Help" });
        to.Register(Registry, PlacementClassNames.Ship, new PlotLook { Tab = 4, Icon = 4, HelpKey = "!Infobox_Anchor_Help" });
    }

    // the base game's classes under their fixed ids (PlacementClassSet.Resolve keeps them at 0..4)
    static readonly string[] BaseNames =
        { PlacementClassNames.Small, PlacementClassNames.Medium, PlacementClassNames.Large, PlacementClassNames.Mine, PlacementClassNames.Ship };

    sealed record Resolved(IReadOnlyList<RegistryEntry<PlotLook>> Entries, PlotLookSet Set);

    static readonly ConditionalWeakTable<object, Resolved> cache = new();
    static readonly object baseKey = new();

    /// <summary>
    /// The looks of the classes of a world's mod set (<see cref="World.Named"/>, the host's <c>Named</c>) in the current
    /// scope's registry, made once per set and registry snapshot; null, or a set without placement classes (a test, a tool):
    /// the base game's five classes alone. Asking again with the same set allocates nothing.
    /// </summary>
    public static PlotLookSet For(NamedImplementations? named)
    {
        var entries = RegistrySet.Current.Get(Registry).Entries;
        object key = named?.Registry(PlacementClassNames.Registry) is null ? baseKey : named;
        if (cache.TryGetValue(key, out var r) && ReferenceEquals(r.Entries, entries)) return r.Set;
        var set = new PlotLookSet(ReferenceEquals(key, baseKey) ? null : PlacementClassSet.Resolve(named!), entries);
        cache.AddOrUpdate(key, new Resolved(entries, set));
        return set;
    }

    /// <summary>
    /// The looks of the classes of a host's world (<see cref="SimHost.Named"/>; another host, or none: the base game's classes).
    /// </summary>
    internal static PlotLookSet OfHost(ISimHost? host) => For((host as SimHost)?.Named);

    internal static int BaseBit(string name) => Array.IndexOf(BaseNames, name);
}

/// <summary>
/// The looks of one set of placement classes (<see cref="PlotLooks.For"/>), read by a size mask or a cell's construction flags:
/// each answer walks the mask's class bits, allocating nothing.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class PlotLookSet
{
    readonly PlotLook?[] byBit = new PlotLook?[32];
    readonly uint bits;

    internal PlotLookSet(PlacementClassSet? classes, IReadOnlyList<RegistryEntry<PlotLook>> entries)
    {
        foreach (var e in entries)
        {
            int bit = classes?.Named(e.Name)?.Id ?? PlotLooks.BaseBit(e.Name);
            if (bit < 0 || bit > 31) continue;
            byBit[bit] = e.Value;
            bits |= 1u << bit;
        }
    }

    /// <summary>
    /// The look of the class with the id <paramref name="bit"/>, null for none.
    /// </summary>
    public PlotLook? Of(int bit) => bit is >= 0 and < 32 ? byBit[bit] : null;

    /// <summary>
    /// The build menu's tab of a type's size mask: the tab of its lowest class that has one (below <see cref="BuildMenuModel.Tabs"/>),
    /// −1 for none.
    /// </summary>
    public int Tab(int size)
    {
        for (uint m = (uint)size & bits; m != 0; m &= m - 1)
            if (byBit[BitOperations.TrailingZeroCount(m)]!.Tab is >= 0 and < BuildMenuModel.Tabs and var tab) return tab;
        return -1;
    }

    /// <summary>
    /// The tab the build menu opens on for a cell's construction flags: the tab of the highest class that has one, −1 for none.
    /// </summary>
    public int OpeningTab(uint filter)
    {
        for (uint m = filter & bits; m != 0; m &= ~(1u << (31 - BitOperations.LeadingZeroCount(m))))
            if (byBit[31 - BitOperations.LeadingZeroCount(m)]!.Tab is >= 0 and < BuildMenuModel.Tabs and var tab) return tab;
        return -1;
    }

    /// <summary>
    /// The build menu's help key for a cell's construction flags: the highest class that names one, else
    /// <see cref="PlotLooks.CreateBuildingHelp"/>.
    /// </summary>
    public string HelpKey(uint filter)
    {
        for (uint m = filter & bits; m != 0; m &= ~(1u << (31 - BitOperations.LeadingZeroCount(m))))
            if (byBit[31 - BitOperations.LeadingZeroCount(m)]!.HelpKey is { } key) return key;
        return PlotLooks.CreateBuildingHelp;
    }

    /// <summary>
    /// The construction overlay's base icon of a cell's flags: the lowest icon of its classes, −1 for none.
    /// </summary>
    public int Icon(uint flags)
    {
        int icon = -1;
        for (uint m = flags & bits; m != 0; m &= m - 1)
            if (byBit[BitOperations.TrailingZeroCount(m)]!.Icon is >= 0 and var i && (icon < 0 || i < icon)) icon = i;
        return icon;
    }

    /// <summary>
    /// The info overlay's lift of a type's size mask: the lift of its lowest class that gives one.
    /// </summary>
    public PlotLift Lift(int size)
    {
        for (uint m = (uint)size & bits; m != 0; m &= m - 1)
            if (byBit[BitOperations.TrailingZeroCount(m)]!.Lift is not PlotLift.None and var lift) return lift;
        return PlotLift.None;
    }

    /// <summary>
    /// The demolition's dust of a type's size mask: the dust of its lowest class that names one, else
    /// <see cref="PlotLooks.SmallDust"/>.
    /// </summary>
    public string Dust(int size)
    {
        for (uint m = (uint)size & bits; m != 0; m &= m - 1)
            if (byBit[BitOperations.TrailingZeroCount(m)]!.Dust is { } dust) return dust;
        return PlotLooks.SmallDust;
    }

    /// <summary>
    /// Whether a click on a cell of the extent next to the anchor picks a building of the size mask: what its lowest class that
    /// says it says, else false.
    /// </summary>
    public bool PickedFromExtent(int size)
    {
        for (uint m = (uint)size & bits; m != 0; m &= m - 1)
            if (byBit[BitOperations.TrailingZeroCount(m)]!.PickedFromExtent is { } picked) return picked;
        return false;
    }
}
