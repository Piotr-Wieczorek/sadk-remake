using System.Xml.Linq;
using Core.Game;
using Core.Game.Rendering.BuildMode;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The build mode's parts without a scene tree (docs/remake/renderer.md §15.3; sadk-resurrected docs/sim/rendering.md §3.14,
/// ingame-ui.md §3.8.10): the overlay's icon per construction-flag value (<c>AddCellsInRect</c> S 006b36d0) and its atlas
/// place (S 007cad30), the type test (S 0052e510), the menu's buttons per tribe from the registry
/// (<c>RebuildBuildingButtons</c> S 00634db0), its grid (S 006343f0), its layout from the original's files, and the command
/// a button sends.
/// </summary>
public sealed class BuildModeTests
{
    // ── the overlay's icons ─────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0x00u, -1)]
    // a flag fits too: row 0, columns 0..4 (large, medium, small, mine, harbour with the flag ring)
    [InlineData(0x27u, 0)]
    [InlineData(0x23u, 1)]
    [InlineData(0x21u, 2)]
    [InlineData(0x28u, 3)]
    [InlineData(0x30u, 4)]
    // military allowed, no flag: columns 5..7 (crossed swords)
    [InlineData(0x47u, 5)]
    [InlineData(0x43u, 6)]
    [InlineData(0x41u, 7)]
    // both: columns 8..10
    [InlineData(0x67u, 8)]
    [InlineData(0x63u, 9)]
    [InlineData(0x61u, 10)]
    // neither: row 1, columns 0..4
    [InlineData(0x07u, 11)]
    [InlineData(0x03u, 12)]
    [InlineData(0x01u, 13)]
    [InlineData(0x08u, 14)]
    [InlineData(0x10u, 15)]
    // no building fits: the flag icon, whatever the modifiers
    [InlineData(0x20u, 16)]
    [InlineData(0x40u, 16)]
    [InlineData(0x60u, 16)]
    // the overlapping modifier ranges of the original: a mine plot with the military bit is index 8 (large, swords, flag)
    [InlineData(0x48u, 8)]
    [InlineData(0x50u, 9)]
    public void IconIndexIsTheOriginals(uint flags, int index) => Assert.Equal(index, ConstructionIcons.IconIndex(flags));

    [Fact]
    public void EveryFlagValueHasAnIconInTheTable()
    {
        for (uint f = 1; f < 0x80; f++)
        {
            int i = ConstructionIcons.IconIndex(f);
            Assert.InRange(i, 0, ConstructionIcons.Count - 1);
            var r = ConstructionIcons.Pixels(i);
            Assert.True(r.End.X <= ConstructionIcons.AtlasSize && r.End.Y <= ConstructionIcons.AtlasSize, $"{f:x2}: {r}");
        }
    }

    [Fact]
    public void TableEntriesAreTheOriginalsFloats()
    {
        // S 007cad30: k · (88 / 1024) for k = 0..10, (k − 11) · step + 1 for k = 11..16, in single precision
        float step = 88f / 1024f;
        Assert.Equal(0f, ConstructionIcons.TableEntry(0));
        Assert.Equal(step * 3f, ConstructionIcons.TableEntry(3));
        Assert.Equal(step * 10f, ConstructionIcons.TableEntry(10));
        Assert.Equal(step * 0f + 1f, ConstructionIcons.TableEntry(11));
        Assert.Equal(step * 5f + 1f, ConstructionIcons.TableEntry(16));
        // the shader splits it back: frac = the column's u offset, the integer part the row
        var e = ConstructionIcons.TableEntry(13);
        Assert.Equal(1f, MathF.Floor(e));
        Assert.Equal(2 * step, e - MathF.Floor(e), 5);
        Assert.Equal(new Rect2(16 + 2 * 88, 808 + 88, 88, 88), ConstructionIcons.Pixels(13));
    }

    [Theory]
    [InlineData(0x27u, 4, true)]       // a large plot takes a large type
    [InlineData(0x27u, 7, true)]       // and a small one (the plot carries the smaller bits)
    [InlineData(0x23u, 4, false)]      // a medium plot no large type
    [InlineData(0x27u, 0x44, false)]   // a military type needs the military bit
    [InlineData(0x67u, 0x44, true)]
    [InlineData(0x41u, 0x47, true)]
    [InlineData(0x28u, 8, true)]       // mine
    [InlineData(0x27u, 8, false)]
    [InlineData(0x10u, 16, true)]      // harbour
    [InlineData(0x20u, 7, false)]      // a flag plot takes no building
    [InlineData(0x67u, 0, false)]      // SizeInvalid fits nowhere
    public void TypeFitsIsTheOriginalsTest(uint flags, int size, bool fits) => Assert.Equal(fits, ConstructionIcons.TypeFits(flags, size));

    // ── the menu ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TabsAreTheLowestSizeBit()
    {
        Assert.Equal(0, BuildMenuModel.Tab(7));
        Assert.Equal(0, BuildMenuModel.Tab(0x47));
        Assert.Equal(1, BuildMenuModel.Tab(6));
        Assert.Equal(2, BuildMenuModel.Tab(4));
        Assert.Equal(2, BuildMenuModel.Tab(0x44));
        Assert.Equal(3, BuildMenuModel.Tab(8));
        Assert.Equal(4, BuildMenuModel.Tab(16));
        Assert.Equal(-1, BuildMenuModel.Tab(0x40));
    }

    [Fact]
    public void ButtonsWrapOnceAsTheOriginalLaysThemOut()
    {
        // the shipped grid: offset 6 6, spread 71 64, 7 per line; the column counter is not reset at the wrap
        Vector2 o = new(6, 6), s = new(71, 64);
        Assert.Equal(new Vector2(6, 6), BuildMenuModel.ButtonPosition(0, o, s, 7));
        Assert.Equal(new Vector2(6 + 6 * 71, 6), BuildMenuModel.ButtonPosition(6, o, s, 7));
        Assert.Equal(new Vector2(6, 70), BuildMenuModel.ButtonPosition(7, o, s, 7));
        Assert.Equal(new Vector2(6 + 6 * 71, 70), BuildMenuModel.ButtonPosition(13, o, s, 7));
        Assert.Equal(new Vector2(6 + 7 * 71, 70), BuildMenuModel.ButtonPosition(14, o, s, 7));
    }

    [Fact]
    public void MenuListsEachTribesConstructibleTypesInItsOrder()
    {
        if (!MatchKit.Available) return;
        var tribes = MatchKit.Registry.Kind(BaseKinds.Tribe).Entries.Select(e => (TribeDef)e.Definition).ToList();
        Assert.Equal(3, tribes.Count);
        var lists = new List<string[]>();
        foreach (var tribe in tribes)
        {
            var expected = tribe.Buildings.Select(r => r.Entry!).Where(e => e.Definition is BuildingDef b && b.Construction.ConstructionTime > 0 && b.Size != 0).ToList();
            var menu = BuildMenuModel.For(tribe, 0);
            Assert.Equal(expected.Select(e => e.Key), menu.Select(m => m.Entry.Key));
            Assert.All(menu, m => Assert.True(m.Enabled));
            Assert.All(menu, m => Assert.Equal(BuildMenuModel.Tab(m.Building.Size), m.Tab));
            // the headquarters and the construction-site pseudo types are not in the menu
            Assert.DoesNotContain(menu, m => m.Building.Size == 0 || m.Building.Construction.ConstructionTime <= 0);
            Assert.True(menu.Count > 10, $"{tribe.Name}: {menu.Count} buttons");
            // at most two rows per tab (the original's layout wraps once, ingame-ui.md §3.8.10)
            Assert.All(menu.GroupBy(m => m.Tab), g => Assert.True(g.Count() <= 14, $"{tribe.Name} tab {g.Key}: {g.Count()}"));
            lists.Add(menu.Select(m => m.Entry.Key).ToArray());
        }
        // the tribes build different things
        Assert.NotEqual(lists[0], lists[1]);
        Assert.NotEqual(lists[1], lists[2]);
    }

    [Fact]
    public void FilterDisablesWhatDoesNotFitAndChoosesTheTab()
    {
        if (!MatchKit.Available) return;
        var tribe = (TribeDef)MatchKit.Registry.Kind(BaseKinds.Tribe).Entries[0].Definition;
        // a medium plot with a flag, no military: small and medium types, nothing large, no mine, no military type
        var menu = BuildMenuModel.For(tribe, 0x23);
        Assert.All(menu, m => Assert.Equal(ConstructionIcons.TypeFits(0x23, m.Building.Size), m.Enabled));
        Assert.Contains(menu, m => m.Enabled && m.Tab == 1);
        Assert.DoesNotContain(menu, m => m.Enabled && (m.Tab >= 2 || (m.Building.Size & 0x40) != 0));
        Assert.Equal(1, BuildMenuModel.FirstTab(menu, 0x23));
        // a large plot opens the large tab; a mine plot the mine tab; a flag plot has nothing enabled
        Assert.Equal(2, BuildMenuModel.FirstTab(BuildMenuModel.For(tribe, 0x67), 0x67));
        Assert.Equal(3, BuildMenuModel.FirstTab(BuildMenuModel.For(tribe, 0x28), 0x28));
        Assert.Equal(-1, BuildMenuModel.FirstTab(BuildMenuModel.For(tribe, 0x20), 0x20));
        // a locked type is disabled whatever the plot
        var first = menu.First(m => m.Enabled).Entry;
        Assert.False(BuildMenuModel.For(tribe, 0x23, e => e == first).First(m => m.Entry == first).Enabled);
    }

    [Fact]
    public void ButtonSendsThePlacementWithTheOriginalIdAndCell()
    {
        if (!MatchKit.Available) return;
        var tribe = (TribeDef)MatchKit.Registry.Kind(BaseKinds.Tribe).Entries[1].Definition;
        foreach (var m in BuildMenuModel.For(tribe, 0))
        {
            var p = BuildParams.For(m, new MapPos(21, 34));
            if (m.Entry.OriginalId is 0 or null) { Assert.Null(p); continue; }
            var command = p!.Command();
            Assert.Equal(new PlaceBuilding(m.Entry.OriginalId!.Value, 21, 34), command);
        }
        // the original's button ignores the id 0 (S 006340b0)
        var zero = MatchKit.Registry.Kind(BaseKinds.Building).Entries.FirstOrDefault(e => e.OriginalId == 0);
        if (zero is not null) Assert.Null(BuildParams.For(new BuildMenuEntry(zero, (BuildingDef)zero.Definition, 0, true), new MapPos(1, 1)));
    }

    // ── the layouts ─────────────────────────────────────────────────────────────────────────────────────────────

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void LayoutIsReadFromTheOriginalsFiles()
    {
        var layout = Converted(BuildMenuLayout.LayoutFile);
        if (layout is null) return;
        var l = BuildMenuLayout.Read(layout, Converted(BuildMenuLayout.TemplatesFile));
        Assert.Empty(l.Problems);
        Assert.Equal(new Vector2(518, 198), l.Size);
        Assert.Equal(new Vector2(6, 6), l.ItemsOffset);
        Assert.Equal(new Vector2(56, 56), l.ItemsSize);
        Assert.Equal(new Vector2(71, 64), l.ItemsSpread);
        Assert.Equal(7, l.ItemsPerLine);
        Assert.Equal("!CREATE BUILDING", l.Headline);
        Assert.Equal(new[] { "!SMALL", "!MEDIUM", "!BIG", "!MINE", "!SHIP_SIZE" }, l.TabButtons.Select(t => t.Caption));
        Assert.Equal(new UiPicture("game/gfx/ui_ingame.dds", new Rect2(8, 505, 512, 198), 16), l.Frame);
        Assert.Equal(new Vector2(496, 132), l.PageSize);
        Assert.NotNull(l.TabActive);
        Assert.NotNull(l.Close.Normal);
    }

    [Fact]
    public void EveryMenuBuildingHasAnIcon()
    {
        if (!MatchKit.Available || Converted(BuildingIcons.File) is not { } doc) return;
        var icons = BuildingIcons.Read(doc);
        var missing = new List<string>();
        foreach (var tribe in MatchKit.Registry.Kind(BaseKinds.Tribe).Entries.Select(e => (TribeDef)e.Definition))
            foreach (var m in BuildMenuModel.For(tribe, 0))
                if (icons.Of(m.Building) is null) missing.Add($"{tribe.Name}: {m.Building.Name} ({BuildMenuModel.IconKey(m.Building)})");
        Assert.True(missing.Count == 0, string.Join("; ", missing));
    }
}
