using Core.Game.Rendering;
using Core.MainMenu;
using Core.MapEditor;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The dump of every open registry as the base game fills it (mods.md §14.5; mod-api.md §7): each registry's entries with
/// their owners and orders, in the order they are listed, equal to the kept file <c>Mods/registries.txt</c>. The names and
/// orders are those the static registries had before they moved onto <see cref="Registry{T}"/>; a change of the base game's
/// entries shows here as a difference. After them the engine's own entries of the registries whose engine part is fixed
/// (asset kinds, conversion kinds, ignore rules, importers, <c>vfs://</c> resource types). Run with <c>SADK_REGISTRY_DUMP=&lt;file&gt;</c> it writes the dump to that file
/// (copy it over the kept one when the change is meant).
/// </summary>
public sealed class RegistryDumpTests
{
    /// <summary>
    /// The base game's entries in registries of the test's own: core.game's (<see cref="RendererMod.RegisterEntries"/>),
    /// core.mainmenu's condition and entries (<see cref="MainMenuMod.RegisterEntries"/>) and core.mapeditor's
    /// (<see cref="MapEditorMod.RegisterEntries"/>), as their entry points register them.
    /// </summary>
    internal static IReadOnlyList<string> Dump()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        RendererMod.RegisterEntries(scope.For("core.game"));
        scope.Register(MainMenuConditions.Registry, MainMenuConditions.LastSave, () => false, "core.mainmenu");
        MainMenuMod.RegisterEntries(scope.For("core.mainmenu"));
        new MapEditorMod().RegisterEntries(scope.For("core.mapeditor"));
        return scope.Dump();
    }

    /// <summary>
    /// The engine's own entries of the registries whose engine part is fixed (docs/remake/assets.md §4.2, §5.2, §5.3b): no
    /// scope holds them, every scope's readers put them first. Per registry a line <c>[name (engine)]</c>, then one line per
    /// entry: the asset kinds with their extensions, the conversion kinds with their versions, the ignore rules, the importers
    /// the asset cache applies with their extensions and versions, the kinds' <c>vfs://</c> resource types, the widget kinds the
    /// layout interpreter builds itself, the original's fonts and button styles, the lobby's camera presets and object classes,
    /// and the game host's consumers of a mod set.
    /// </summary>
    internal static IReadOnlyList<string> EngineOwn()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        var lines = new List<string> { "[engine.assetKinds (engine)]" };
        lines.AddRange(Sadk.Engine.Assets.AssetKinds.All.Select(k => $"{k.Name} {string.Join(" ", k.Extensions)}"));
        lines.Add("[engine.conversionKinds (engine)]");
        lines.AddRange(Sadk.Convert.ConversionKinds.Base.Select(k => $"{k.Name} {k.Version}"));
        lines.Add("[engine.conversionIgnored (engine)]");
        lines.AddRange(Sadk.Convert.ConversionKinds.BaseIgnored.Select(r => r.Pattern));
        lines.Add("[engine.assetImporters (engine)]");
        var loaders = new Sadk.Engine.Assets.AssetLoaders();
        Sadk.Engine.Assets.CoreLoaders.Register(loaders);
        lines.AddRange(loaders.Importers.Select(i => $"{i.Extension} {i.Importer.Name} {i.Importer.Version}"));
        lines.Add("[engine.vfsResourceFactories (engine)]");
        lines.AddRange(Sadk.Engine.Assets.AssetKinds.All.Select(k => $"{k.Name} {Sadk.Presentation.Assets.VfsResourceFactories.ResourceType(k)}"));
        lines.Add("[engine.widgetKinds (engine)]");
        lines.AddRange(Sadk.Presentation.Ui.UiWidgetKinds.Base.Keys.Order(StringComparer.Ordinal));
        lines.Add("[engine.layoutFonts (engine)]");
        lines.AddRange(Sadk.Presentation.Ui.UiLayoutFonts.Base.Select(f => $"{f.Key} {f.Value.Variation} {f.Value.Role?.ToString() ?? "-"}"));
        lines.Add("[engine.buttonStyles (engine)]");
        lines.AddRange(Sadk.Presentation.Ui.UiButtonStyles.Base.Keys.Order().Select(k => k.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        lines.Add("[engine.lobbyCameraPresets (engine)]");
        lines.AddRange(Enumerable.Range(0, Sadk.Presentation.Lobby.LobbyCameraPresets.Base.Count).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        lines.Add("[engine.lobbyLodClasses (engine)]");
        lines.AddRange(Sadk.Presentation.Lobby.LobbyLodClasses.Base.Select(c => $"{c.Key} {c.Value}"));
        lines.Add("[engine.lobbyGfxClasses (engine)]");
        lines.AddRange(Sadk.Presentation.Lobby.LobbyGfxClasses.Base.Keys);
        // the game host's entries in a set's scope (Sadk.Game's GameMods, which this test does not load)
        lines.Add("[engine.modSetConsumers (host)]");
        lines.AddRange(ModSetConsumers.Host.Orders.Select(o => $"{o.Name} engine {o.Order}"));
        return lines;
    }

    [Fact]
    public void TheBaseGamesRegistriesAreTheKeptDump()
    {
        var lines = Dump().Concat(EngineOwn()).ToList();
        if (Environment.GetEnvironmentVariable("SADK_REGISTRY_DUMP") is { Length: > 0 } file) File.WriteAllLines(file, lines);
        var kept = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Mods", "registries.txt"));
        Assert.Equal(kept, lines);
    }

    [Fact]
    public void EveryEntryOfTheBaseGameHasItsModAsTheOwner()
    {
        string? registry = null;
        foreach (var line in Dump())
        {
            if (line.StartsWith('[')) { registry = line.Trim('[', ']'); continue; }
            var owner = line.Split(' ')[^2];
            // an engine registry holds entries of each built-in mod (the widget kinds: core.game's and core.mainmenu's)
            var expected = registry!.StartsWith("core.mapeditor.", StringComparison.Ordinal) ? "core.mapeditor"
                : registry.StartsWith("core.mainmenu.", StringComparison.Ordinal) ? "core.mainmenu"
                : owner == "core.mapeditor" ? "core.mapeditor"
                : registry.StartsWith("engine.", StringComparison.Ordinal) && owner == "core.mainmenu" ? "core.mainmenu" : "core.game";
            Assert.True(owner == expected, $"{registry}: {line}");
        }
    }

    /// <summary>
    /// The undo's entity kinds: core.game's six, which are no entries, then core.mapeditor's three in the order registered.
    /// </summary>
    [Fact]
    public void TheEditKindsAreCoreGamesThenTheEditors()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        new MapEditorMod().RegisterEntries(scope.For("core.mapeditor"));
        Assert.Equal(new[] { "deposit", "doodad", "animal", "building", "chest", "ship", "spawnPoint", "harbour", "shipRoute" },
            Core.Game.Editing.EditObjectKinds.All.Select(k => k.Kind.Name));
    }
}
