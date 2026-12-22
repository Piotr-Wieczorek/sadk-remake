using System.Xml.Linq;
using Core.Game.Rendering.Options;
using Core.Game.Rendering.Streets;
using Sadk.Engine;
using Sadk.Engine.Settings;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The kinds of the streets' crossings (<see cref="FlagNodes"/>, the street layer's flag nodes): kind 0 plain, kind 1 paved, by
/// the original's rule (<c>StreetSet::AttachFlagNodes</c> S 0069eeb0, <c>PromoteStreetToKind1</c> S 0067f1a0) and the look
/// setting <see cref="RenderSettings.StreetCrossings"/>, whose default is <see cref="StreetCrossingMode.Paved"/> (the
/// maintainer's decision of 2026-11-30) and stays so through a settings file without it and the options' list.
/// </summary>
public sealed class StreetCrossingTests : IDisposable
{
    static readonly MapPos A = new(10, 10), B = new(14, 10), C = new(18, 10), D = new(14, 14);

    static bool Paved(FlagNodes nodes, MapPos cell) => nodes.TryGet(cell, out var n) ? n.Kind1 : throw new Xunit.Sdk.XunitException($"no node on {cell}");

    // the base game's street looks: the upgraded street's is paved
    static readonly StreetLookTable Looks = StreetLookTable.Base(StreetLooks.Parse(XDocument.Load(Path.Combine(Repo(), "src", "Base",
        "core.game", "assets", StreetLooks.Path))));

    static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    [Theory]
    [InlineData(StreetCrossingMode.Paved, true)]
    [InlineData(StreetCrossingMode.Original, false)]
    public void AnUpgradedStreetAddedMakesBothNodesPavedOnlyWithThePavedLook(StreetCrossingMode look, bool paved)
    {
        var nodes = new FlagNodes(look);
        nodes.Add(1, A, B, paved: true);
        Assert.Equal(paved, Paved(nodes, A));
        Assert.Equal(paved, Paved(nodes, B));
        Assert.False(nodes.TryGet(A, out var a) && a.Promoted);
    }

    [Theory]
    [InlineData(StreetCrossingMode.Paved)]
    [InlineData(StreetCrossingMode.Original)]
    public void APlainStreetUpgradedPromotesBothNodesWithEitherLook(StreetCrossingMode look)
    {
        var nodes = new FlagNodes(look);
        nodes.Add(1, A, B, paved: false);
        nodes.Add(2, B, C, paved: false);
        Assert.False(Paved(nodes, A) || Paved(nodes, B) || Paved(nodes, C));
        var changed = new List<MapPos>();
        Assert.True(nodes.Upgrade(1, changed));
        Assert.Equal(new[] { A, B }, changed);
        Assert.True(Paved(nodes, A) && Paved(nodes, B));
        Assert.False(Paved(nodes, C));
        Assert.True(nodes.TryGet(B, out var b) && b.Promoted);
        // a node already paved is not reported again; an unknown street changes nothing
        changed.Clear();
        nodes.Upgrade(1, changed);
        Assert.Empty(changed);
        Assert.False(nodes.Upgrade(99, changed));
    }

    [Theory]
    [InlineData(StreetCrossingMode.Paved, true)]
    [InlineData(StreetCrossingMode.Original, false)]
    public void ANodeOfAPlainStreetTurnsPavedByALaterUpgradedStreetOnlyWithThePavedLook(StreetCrossingMode look, bool paved)
    {
        // RegisterCrossing S 006c3160 runs before the street is attached: the original leaves an existing node as it is
        var nodes = new FlagNodes(look);
        nodes.Add(1, A, B, paved: false);
        nodes.Add(2, B, C, paved: true);
        Assert.Equal(paved, Paved(nodes, B));
        Assert.Equal(paved, Paved(nodes, C));
        Assert.False(Paved(nodes, A));
        Assert.Equal(2, nodes.TryGet(B, out var b) ? b.Streets.Count : 0);
    }

    [Theory]
    [InlineData(StreetCrossingMode.Paved)]
    [InlineData(StreetCrossingMode.Original)]
    public void RemovingTheUpgradedStreetKeepsAStayingNodesKindAndTakesALoneNodeAway(StreetCrossingMode look)
    {
        var nodes = new FlagNodes(look);
        nodes.Add(1, A, B, paved: false);
        nodes.Add(2, B, C, paved: false);
        nodes.Upgrade(2, null);
        Assert.True(nodes.Remove(2));
        // the node that stays keeps its kind (DetachFlagNodes S 0069e880 leaves it); the one of the removed street alone goes
        Assert.True(Paved(nodes, B));
        Assert.False(nodes.TryGet(C, out _));
        Assert.Equal(new[] { A, B }, nodes.Cells.OrderBy(c => c.X));
        Assert.False(nodes.Remove(2));
        Assert.True(nodes.Remove(1));
        Assert.Equal(0, nodes.Count);
    }

    [Fact]
    public void ALookChangeGivesEachNodeTheKindALoadGives()
    {
        var nodes = new FlagNodes(StreetCrossingMode.Paved);
        nodes.Add(1, A, B, paved: true);   // A, B paved by the look only
        nodes.Add(2, B, C, paved: false);
        nodes.Add(3, C, D, paved: false);
        nodes.Upgrade(3, null);                    // C, D promoted
        Assert.True(Paved(nodes, A) && Paved(nodes, B) && Paved(nodes, C) && Paved(nodes, D));

        var changed = new List<MapPos>();
        nodes.SetLook(StreetCrossingMode.Original, changed);
        Assert.Equal(StreetCrossingMode.Original, nodes.Look);
        Assert.Equal(new[] { A, B }, changed.OrderBy(c => c.X));
        Assert.False(Paved(nodes, A) || Paved(nodes, B));
        Assert.True(Paved(nodes, C) && Paved(nodes, D));

        changed.Clear();
        nodes.SetLook(StreetCrossingMode.Original, changed);
        Assert.Empty(changed);

        nodes.SetLook(StreetCrossingMode.Paved, changed);
        Assert.Equal(new[] { A, B }, changed.OrderBy(c => c.X));
        Assert.True(Paved(nodes, A) && Paved(nodes, B) && Paved(nodes, C) && Paved(nodes, D));
    }

    // a net as a load hands it over: every street added with its type, none upgraded (PostLoad S 00668d60 adds them all again)
    static FlagNodes Loaded(StreetCrossingMode look)
    {
        var nodes = new FlagNodes(look);
        var source = new SimulationStreets();
        source.Apply(Added(1, StreetType.Land, A, B));
        source.Apply(Added(2, StreetType.Land, B, C));
        source.Apply(new StreetUpgraded(new EntityId(2), 0));
        source.Apply(Added(3, StreetType.Upgraded, C, D));
        source.Apply(Added(4, StreetType.Land, D, new MapPos(14, 18)));
        // the layer connects after the world stands (a load, a resync, a layer shown later): only adds, with the types as they are now
        var sink = new Sink(nodes);
        using (source.Connect(sink)) Assert.Equal(0, sink.Upgrades);
        return nodes;
    }

    [Fact]
    public void ALoadShowsPavedCrossingsWhereAnUpgradedStreetEndsWithThePavedLook()
    {
        var nodes = Loaded(StreetCrossingMode.Paved);
        Assert.False(Paved(nodes, A));
        Assert.True(Paved(nodes, B));
        Assert.True(Paved(nodes, C));
        Assert.True(Paved(nodes, D));
        Assert.False(Paved(nodes, new MapPos(14, 18)));
    }

    [Fact]
    public void ALoadShowsOnlyPlainCrossingsWithTheOriginalLook()
    {
        var nodes = Loaded(StreetCrossingMode.Original);
        Assert.All(nodes.Cells, c => Assert.False(Paved(nodes, c)));
        Assert.True(nodes.IsUpgraded(2) && nodes.IsUpgraded(3));
    }

    static StreetAdded Added(long id, StreetType type, MapPos from, MapPos to) =>
        new(new EntityId(id), 0, from, from.SampleVertex, AddReason.Placed, new[] { from, to }, type, EntityId.None, EntityId.None);

    sealed class Sink(FlagNodes nodes) : IStreetSink
    {
        public int Upgrades;
        public void Add(StreetSpawn street) => nodes.Add(street.Id, street.Path[0], street.Path[^1], Looks.Of(street.Type).Paved);
        public void Remove(long id) => nodes.Remove(id);
        public void Upgrade(long id) { Upgrades++; nodes.Upgrade(id, null); }
        public void HeightsChanged(GridRect vertices) { }
    }

    // ── the setting ──

    readonly string dir = Path.Combine(Path.GetTempPath(), "sadk-crossings-" + Guid.NewGuid().ToString("N"));

    public StreetCrossingTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Theory]
    [InlineData("<Settings />")]
    [InlineData("<Settings><Graphics><Sky style=\"Clouds\" /></Graphics></Settings>")]
    [InlineData("<Settings><Graphics><Streets crossings=\"Paved\" /></Graphics></Settings>")]
    public void ASettingsFileWithoutTheSettingOrWithPavedReadsPavedAndKeepsOnlyAChoice(string xml)
    {
        File.WriteAllText(Path.Combine(dir, GameFolderSettings.FileName), xml);
        var file = GameFolderSettings.Load(dir);
        var graphics = new RenderSettings();
        file.Bind(graphics);
        Assert.Empty(file.Problems);
        Assert.Equal(StreetCrossingMode.Paved, graphics.StreetCrossings);
        Assert.True(file.TrySave());
        // the file's Paved is the player's and stays; without it the setting is untouched and the file keeps none, so a later
        // default reaches it (docs/remake/mods.md §6.2 "What is stored")
        var written = XDocument.Load(Path.Combine(dir, GameFolderSettings.FileName));
        var crossings = (string?)written.Root!.Element("Graphics")!.Element("Streets")?.Attribute("crossings");
        Assert.Equal(xml.Contains("crossings", StringComparison.Ordinal) ? "Paved" : null, crossings);
    }

    [Fact]
    public void ASettingsFileWithOriginalKeepsOriginal()
    {
        // the value the player chose stays (a file saved between 2026-11-07 and 2026-11-30, when Original was the default, holds
        // it too: the saves of then wrote every setting, and a value the file has is kept as chosen)
        File.WriteAllText(Path.Combine(dir, GameFolderSettings.FileName), "<Settings><Graphics><Streets crossings=\"Original\" /></Graphics></Settings>");
        var graphics = new RenderSettings();
        GameFolderSettings.Load(dir).Bind(graphics);
        Assert.Equal(StreetCrossingMode.Original, graphics.StreetCrossings);
    }

    [Fact]
    public void TheOptionsListShowsAndKeepsEitherLook()
    {
        // the options' list control (OptionsControlKinds' list): its entry for a value is the choice formatted alike, and choosing
        // that entry sets that value; an untouched panel sets nothing (OptionsPanel.Load shows, writes nothing)
        var entry = EngineOptions.Sections.Entries.Single(e => e.Type == typeof(RenderSettings));
        var setting = entry.Schema.Find(nameof(RenderSettings.StreetCrossings))!;
        var item = OptionsItem.OfEngine(entry, setting, _ => true);
        Assert.Equal(new object[] { StreetCrossingMode.Original, StreetCrossingMode.Paved }, item.Choices!.Select(c => c.Value));
        Assert.Equal(StreetCrossingMode.Paved, setting.Get(new RenderSettings()));
        foreach (var look in new[] { StreetCrossingMode.Paved, StreetCrossingMode.Original })
        {
            int shown = item.Choices!.ToList().FindIndex(c => SettingValue.Format(c.Value) == SettingValue.Format(look));
            Assert.Equal(look, item.Choices![shown].Value);
        }
        // the presets leave the look alone
        foreach (var preset in GraphicsPresets.All)
            Assert.DoesNotContain(preset.Values, v => v.Setting == nameof(RenderSettings.StreetCrossings));
    }
}
