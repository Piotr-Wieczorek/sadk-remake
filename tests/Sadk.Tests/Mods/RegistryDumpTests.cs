using Core.Game.Rendering;
using Core.MainMenu;
using Core.MapEditor;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The dump of every open registry as the base game fills it (mods.md §14.5; mod-api.md §7): each registry's entries with
/// their owners and orders, in the order they are listed, equal to the kept file <c>Mods/registries.txt</c>. The names and
/// orders are those the static registries had before they moved onto <see cref="Registry{T}"/>; a change of the base game's
/// entries shows here as a difference. Run with <c>SADK_REGISTRY_DUMP=&lt;file&gt;</c> it writes the dump to that file
/// (copy it over the kept one when the change is meant).
/// </summary>
public sealed class RegistryDumpTests
{
    /// <summary>
    /// The base game's entries in registries of the test's own: core.game's (<see cref="RendererMod.RegisterEntries"/>),
    /// core.mainmenu's condition and core.mapeditor's (<see cref="MapEditorMod.RegisterEntries"/>), as their entry points
    /// register them.
    /// </summary>
    static IReadOnlyList<string> Dump()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        RendererMod.RegisterEntries(scope.For("core.game"));
        scope.Register(MainMenuConditions.Registry, MainMenuConditions.LastSave, () => false, "core.mainmenu");
        new MapEditorMod().RegisterEntries(scope.For("core.mapeditor"));
        return scope.Dump();
    }

    [Fact]
    public void TheBaseGamesRegistriesAreTheKeptDump()
    {
        var lines = Dump();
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
            var expected = registry!.StartsWith("core.mapeditor.", StringComparison.Ordinal) ? "core.mapeditor"
                : registry.StartsWith("core.mainmenu.", StringComparison.Ordinal) ? "core.mainmenu"
                : owner == "core.mapeditor" ? "core.mapeditor" : "core.game";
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
