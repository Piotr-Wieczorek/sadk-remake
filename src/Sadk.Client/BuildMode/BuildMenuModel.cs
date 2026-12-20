using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// One button of the build menu: the building type, its tab and whether it can be chosen.
/// </summary>
/// <param name="Entry">the type's registry entry (<see cref="RegistryEntry.Id"/> is what <see cref="PlaceBuilding"/> carries)</param>
/// <param name="Building">its definition</param>
/// <param name="Tab">0 small, 1 medium, 2 large, 3 mine, 4 harbour: the lowest of the type's size bits 0..4</param>
/// <param name="Enabled">the type fits the opening cell's flags and is not locked for the player</param>
public sealed record BuildMenuEntry(RegistryEntry Entry, BuildingDef Building, int Tab, bool Enabled);

/// <summary>
/// What the build menu shows (<c>nMenu::InfoBoxCreateBuilding</c>, ingame-ui.md §3.8.10), without the widgets: the buttons of
/// the local player's tribe (<c>RebuildBuildingButtons</c> S 00634db0), the tab chosen first (S 00634db0,
/// <c>EnsureEnabledTabSelected</c> S 00634160) and the grid places (<c>LayoutBuildingButtons</c> S 006343f0).
/// </summary>
public static class BuildMenuModel
{
    /// <summary>
    /// The tabs of the menu (<c>tabButton0..4</c> of <c>menuingame.xml</c>; the code indexes five, S 00634db0).
    /// </summary>
    public const int Tabs = 5;

    /// <summary>
    /// The buttons, in the tribe's building order (<c>tp_addBuilding</c>): every type with <c>constructionTime</c> &gt; 0 and a
    /// size mask other than 0, on the tab of the mask's lowest bit among 0..4. A button is enabled unless <c>filter</c> (the
    /// opening cell's construction flags; 0 = no cell) is not 0 and the type does not fit it
    /// (<see cref="ConstructionIcons.TypeFits"/>), or <c>locked</c> says the player may not build the type
    /// (<c>Player::IsLocked(0, type)</c>, set by map scripts with <c>menu.lockBuilding</c>). The tab is the placement class's
    /// (<see cref="PlotLookSet.Tab"/> of <paramref name="looks"/>, null the base game's classes alone): the original's lowest bit
    /// among 0..4. A mask with none of the bits 0..4 (only the military bit) would index a sixth tab, which the original does not
    /// check; no shipped type has one, and the remake leaves such a type, and one of a class without a tab, out
    /// (<paramref name="skipped"/>). With an opening cell, <paramref name="rulesAllow"/> answers the type's placement rules there
    /// (mods.md §14.1; none for the original's types), and a type they refuse is disabled like one that does not fit the flags.
    /// </summary>
    public static List<BuildMenuEntry> For(TribeDef tribe, uint filter, Func<RegistryEntry, bool>? locked = null, List<RegistryEntry>? skipped = null,
        Func<BuildingDef, bool>? rulesAllow = null, PlotLookSet? looks = null)
    {
        looks ??= PlotLooks.For(null);
        var list = new List<BuildMenuEntry>();
        foreach (var r in tribe.Buildings)
        {
            if (r.Entry is not { } entry || entry.Definition is not BuildingDef b) continue;
            if (b.Construction.ConstructionTime <= 0 || b.Size == 0) continue;
            int tab = looks.Tab(b.Size);
            if (tab < 0)
            {
                skipped?.Add(entry);
                continue;
            }
            bool enabled = filter == 0 || ConstructionIcons.TypeFits(filter, b.Size) && rulesAllow?.Invoke(b) != false;
            if (locked?.Invoke(entry) == true) enabled = false;
            list.Add(new BuildMenuEntry(entry, b, tab, enabled));
        }
        return list;
    }

    /// <summary>
    /// The tab of a size mask, or −1: the tab of its lowest placement class that has one (<see cref="PlotLookSet.Tab"/>;
    /// <paramref name="looks"/> null: the base game's classes alone), for the base game's classes its lowest set bit among 0..4.
    /// </summary>
    public static int Tab(int size, PlotLookSet? looks = null) => (looks ?? PlotLooks.For(null)).Tab(size);

    /// <summary>
    /// The tabs shown: <c>RebuildBuildingButtons</c> S 00634db0 counts the enabled buttons per tab and calls each tab button's
    /// <c>SetVisible(count != 0)</c> (vtable slot 9, <c>nUi::Object::SetVisible</c> S 004a1090, read in the disassembly at
    /// 0x00634fce): a tab without an enabled button is hidden, not disabled. So a cell where only small buildings fit shows the
    /// small tab alone, and the mine and harbour tabs appear only on cells where a mine or a harbour fits.
    /// </summary>
    public static bool[] VisibleTabs(IReadOnlyList<BuildMenuEntry> entries)
    {
        var visible = new bool[Tabs];
        foreach (var e in entries)
            if (e.Enabled && e.Tab >= 0 && e.Tab < Tabs) visible[e.Tab] = true;
        return visible;
    }

    /// <summary>
    /// The tab buttons' x places (<c>nUi::TabControl::LayoutTabButtonsHorizontally</c> S 004ba3f0, which
    /// <c>EnsureEnabledTabSelected</c> S 00634160 calls on every rebuild): from the first button's x, each button gets the
    /// running x, which grows by the button's width only when the button is visible; hidden tabs leave no gap. (The template's
    /// own places, 90 apart, are never seen: the buttons are 82 wide, so the shown tabs touch.)
    /// </summary>
    public static float[] TabX(float firstX, IReadOnlyList<float> widths, IReadOnlyList<bool> visible)
    {
        var x = new float[widths.Count];
        float cur = firstX;
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = cur;
            if (i < visible.Count && visible[i]) cur += widths[i];
        }
        return x;
    }

    /// <summary>
    /// The tab selected when the menu opens: the tab of the filter's highest placement class that has one
    /// (<see cref="PlotLookSet.OpeningTab"/>; for the base game's, the highest bit among 4..0: 0x10 harbour first, then mine,
    /// large, medium, small), if any (<c>TabControl::SelectTab</c>, S 00634db0); then <c>EnsureEnabledTabSelected</c>
    /// S 00634160: unless that tab (or the one selected before, <paramref name="current"/>) is visible (slot 11,
    /// <c>nUi::Object::IsVisible</c> S 004a0100: it has an enabled button, <see cref="VisibleTabs"/>), the first visible tab;
    /// −1 when none is.
    /// </summary>
    public static int FirstTab(IReadOnlyList<BuildMenuEntry> entries, uint filter, int current = -1, PlotLookSet? looks = null)
    {
        int tab = (looks ?? PlotLooks.For(null)).OpeningTab(filter) is >= 0 and var opening ? opening : current;
        bool Enabled(int t) => entries.Any(e => e.Tab == t && e.Enabled);
        if (tab >= 0 && Enabled(tab)) return tab;
        for (int t = 0; t < Tabs; t++)
            if (Enabled(t)) return t;
        return -1;
    }

    /// <summary>
    /// The place of the <paramref name="index"/>-th button of a tab, in pixels from the tab's corner
    /// (<c>LayoutBuildingButtons</c> S 006343f0): <c>itemsOffset</c> plus <c>itemsSpread</c> per column, the next row after
    /// <c>numItemsPerLine</c> buttons. The original resets x but never its column counter at the wrap, so it wraps once:
    /// every button after the first row stays on the second row, running on to the right.
    /// </summary>
    public static Vector2 ButtonPosition(int index, Vector2 offset, Vector2 spread, int perLine)
    {
        if (perLine <= 0 || index < perLine) return offset + new Vector2(spread.X * index, 0);
        return offset + new Vector2(spread.X * (index - perLine), spread.Y);
    }

    /// <summary>
    /// The key of a building's icon in <c>iconconfig.xml &lt;Buildings&gt;</c>: its name (<c>bp_setName</c>) in lower case with
    /// spaces as underscores (<c>IconConfig::LoadFromXml</c> S 0061236d).
    /// </summary>
    public static string IconKey(BuildingDef building) => building.Name.ToLowerInvariant().Replace(' ', '_');

    /// <summary>
    /// The help text key of the menu's help button by its filter [known]: <c>InfoBoxCreateBuilding::UpdateHelpText</c> S 00634a90
    /// tests the box's filter <c>+0x1638</c>, the cell build flags that <c>MenuSelection::BeginBuildPlacement</c> S 006176d0
    /// stores (0 from the constructor): bit 0x10 first gives <c>!Infobox_Anchor_Help</c> (the harbour help), else bit 0x08 <c>!Infobox_Mine_Help</c>,
    /// else <c>!Infobox_CreateBuilding_Help</c>, each through <c>InfoBox::SetHelpText</c> S 006314d0; executable constants. The
    /// keys are the placement classes' (<see cref="PlotLookSet.HelpKey"/>; <paramref name="looks"/> null: the base game's alone).
    /// </summary>
    public static string HelpKey(uint filter, PlotLookSet? looks = null) => (looks ?? PlotLooks.For(null)).HelpKey(filter);
}
