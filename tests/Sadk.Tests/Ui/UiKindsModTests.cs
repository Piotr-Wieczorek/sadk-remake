using System.Runtime.CompilerServices;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Presentation.Campaign;
using Sadk.Presentation.Lobby;
using Sadk.Presentation.Ui;
using Sadk.Tests.Mods;
using Xunit;

namespace Sadk.Tests.Ui;

/// <summary>
/// The one layout interpreter's doors for a mod (docs/remake/mod-api.md M12, api-26), through the layout test mod
/// (<c>tests/TestMods/UiKindsMod</c>): its widget kind reaches every layout of its scope, its layout names the kind and binds a
/// button to its intent by <c>action</c>, its button style and its font are theme data the interpreter reads, its entry
/// stands on the main menu; over the profile, host and menu (api-38) its main menu panel with a controller and a camera
/// preset of its own, its section of the profile, its consumer of the mod set after the host's and its class of the lobby
/// village; and all of it goes with the mod, which unloads clean (the profile's section stays). The widgets themselves are
/// Godot nodes, which the Godot runs build (docs/development.md "--script"); this checks the registrations, the layout, the
/// intent and the profile.
/// </summary>
public sealed class UiKindsModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    const string Id = "uikindsmod";

    [Fact]
    public void AModsWidgetKindStyleAndFontReachTheLayoutsAndGoWithTheMod()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        // a host's consumer before the set loads, as the game's host registers its own
        var steps = new List<string>();
        scope.Register(ModSetConsumers.Registry, ModSetConsumers.Host.Documents,
            new ModSetConsumer(_ => steps.Add("use documents"), _ => steps.Add("release documents"), () => steps.Add("released documents")), "engine", 100);
        var profile = UserProfile.InMemory();
        var set = LoadAndUse(scope, profile, steps);
        // released in the reverse order: the mod's first (it holds no set then), the host's last
        ModSetConsumers.ReleaseAll(scope.Get(ModSetConsumers.Registry), set);
        Assert.Equal(0, SetsInUse(set));
        Assert.Equal(["use documents", "mod 1", "release documents"], steps);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        // only the host's consumer is left to build again after the set unloaded
        ModSetConsumers.ReleasedAll(scope.Get(ModSetConsumers.Registry));
        Assert.Equal("released documents", steps[^1]);
        // without the mod: the kind is unknown, style 40 is the default style, the font no font of the layouts, no panel
        // controller, camera preset 3 is preset 0, the lod class unknown; its section of the profile stays
        Assert.False(UiWidgetKinds.Knows("uikindsmod.dial"));
        Assert.Same(UiButtonStyles.Default, UiButtonStyles.Of(40));
        Assert.Null(UiLayoutFonts.Find("UiKindsMod_Title"));
        Assert.Null(Core.MainMenu.MenuPanelControllers.Make("uikindsmod.gallery"));
        Assert.False(LobbyCameraPresets.Has(3));
        Assert.Equal(LobbyCameraPresets.Base[0], LobbyCameraPresets.Of(3));
        Assert.Null(LobbyLodClasses.Find("uikindsmod_shrub"));
        Assert.Equal("2", (string?)profile.Section("uikindsmod").Attribute("hellos"));
        Assert.Contains("<uikindsmod hellos=\"2\" />", profile.ToXml().ToString());
    }

    /// <summary>
    /// A mod's section of the profile is an element of its own under the root, kept with the profile; the profile's own
    /// elements are no section.
    /// </summary>
    [Fact]
    public void AProfileSectionIsKeptAndTheProfilesOwnElementsAreNone()
    {
        var profile = UserProfile.Parse("<Profile version=\"1\"><mymod seen=\"3\"/><LastSave name=\"a\"/></Profile>");
        Assert.True(profile.HasSection("mymod"));
        Assert.Equal("3", (string?)profile.Section("mymod").Attribute("seen"));
        profile.Section("othermod").SetAttributeValue("x", 1);
        var again = UserProfile.Parse(profile.ToXml().ToString());
        Assert.Equal("1", (string?)again.Section("othermod").Attribute("x"));
        Assert.Equal("a", again.LastSaveName);
        Assert.True(again.RemoveSection("othermod"));
        Assert.False(again.HasSection("othermod"));
        foreach (var own in UserProfile.OwnElements) Assert.Throws<ArgumentException>(() => profile.Section(own));
        Assert.Throws<ArgumentException>(() => profile.Section("no name"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndUse(RegistrySet scope, UserProfile profile, List<string> steps)
    {
        var package = Path.Combine(AppContext.BaseDirectory, "testmods", "UiKindsMod");
        foreach (var f in Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(kit.ModsFolder, Id, Path.GetRelativePath(package, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        // with core.mainmenu, whose entry intent the mod's listener emits
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(MainMenu()), [Id]);
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost
        {
            Vfs = new VirtualFileSystem(), AssetLoaders = new AssetLoaders(), Log = kit.Log.Add, LoadClientCode = true, Registries = scope,
            // the player's profile as the host's service
            ProvideServices = services => services.Provide(profile),
        }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        Use(scope, set);
        // the consumers in order: the host's, then the mod's (the registry's default order); the mod counts the sets it holds
        ModSetConsumers.UseAll(scope.Get(ModSetConsumers.Registry), set);
        steps.Add($"mod {SetsInUse(set)}");
        Assert.Equal([ModSetConsumers.Host.Documents, "uikindsmod.sets"], scope.Get(ModSetConsumers.Registry).Entries.Select(e => e.Name));
        return set;
    }

    // the mod's types stay in here, so nothing on the test's stack keeps the mod loaded
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Use(RegistrySet scope, ModSet set)
    {
        // core.mainmenu's kinds beside the engine's, the mod's beside them
        Assert.Equal("core.mainmenu", scope.Get(UiWidgetKinds.Registry).Find(Core.MainMenu.MainMenuButton.Kind)!.Owner);
        // the kind: an entry of the mod's, which every builder of the scope makes
        Assert.Equal(Id, scope.Get(UiWidgetKinds.Registry).Find("uikindsmod.dial")!.Owner);
        Assert.True(UiWidgetKinds.Knows("uikindsmod.dial"));
        // the style of a number of its own: the default style in Chapter_Garamond and gold, not raised; the original's stay
        var style = UiButtonStyles.Of(40);
        Assert.Equal(("Chapter_Garamond", 0f, UiButtonStyles.Default.ColourActive), (style.Font, style.CaptionRaise, style.ColourActive));
        Assert.Equal(Id, scope.Get(UiButtonStyles.Registry).Find("40")!.Owner);
        Assert.Same(UiButtonStyles.Base[12], UiButtonStyles.Of(12));
        // the font, by the name the layout gives it in any case: the theme's Garamond heading
        Assert.Equal(new UiLayoutFont(ThemeVariations.GaramondHead, GaramondRole.Head), UiLayoutFonts.Find("uikindsmod_title"));
        Assert.Equal(GaramondRole.Head, UiFonts.Role("UiKindsMod_Title"));
        Assert.Contains(UiLayoutFonts.All(), f => f.Name == "UiKindsMod_Title");

        // the layout: the mod's file, its elements the kind, the style, the font and the button's intent
        var doc = set.Documents is { } documents ? documents.Get("game/ui/layout/uikindsmod.xml") : null;
        doc ??= System.Xml.Linq.XDocument.Load(Path.Combine(AppContext.BaseDirectory, "testmods", "UiKindsMod", "assets", "game", "ui", "layout", "uikindsmod.xml"));
        var panel = new UiTemplates(null).Element(doc.Root!.Element("panel")!);
        Assert.Equal("uikindsmod.dial", panel.Child("dial").ControlType);
        Assert.Equal(7, panel.Child("dial").Int("notches", 0));
        Assert.Equal("UiKindsMod_Title", panel.Child("title").Text(label: true)!.Font);
        var button = panel.Child("btHello");
        Assert.Equal(40, button.Int("type", 0));
        var action = Intent.Parse(button.Attr("action")!);

        // the intent the button's action sends reaches the mod's handler
        var bus = new IntentBus(new NoHost());
        bus.Use(set.Intents!, set);
        bus.Emit(action);
        bus.Pump();
        Assert.Equal(2, Hellos(set));
        // the main menu's entry: a listener of the start that adds the mod's item to the "Mods & tools" panel
        var entry = Assert.Single(set.Intents!.ListenersOf("engine.start"), l => l.Id == "uikindsmod.menu");
        Assert.Equal("core.mainmenu.addmenuitem", entry.Emit);
        // its own panel, with its controller and its camera preset
        var gallery = Assert.Single(set.Intents.ListenersOf("engine.start"), l => l.Id == "uikindsmod.gallery");
        Assert.Contains(("controller", "uikindsmod.gallery"), gallery.Set);
        Assert.Contains(("preset", "3"), gallery.Set);
        Assert.NotNull(Core.MainMenu.MenuPanelControllers.Make("uikindsmod.gallery"));
        Assert.Equal("core.mainmenu", scope.Get(Core.MainMenu.MenuPanelControllers.Registry).Find(Core.MainMenu.MenuPanelControllers.Campaign)!.Owner);
        Assert.True(LobbyCameraPresets.Has(3));
        Assert.Equal(-0.08f, LobbyCameraPresets.Of(3).Pitch);
        Assert.Equal(LobbyRenderCategory.VegetationMinor, LobbyLodClasses.Find("uikindsmod_shrub"));
        Assert.Equal(LobbyRenderCategory.Terrain, LobbyLodClasses.Find("terrain"));
        // the hello counted in the mod's section of the profile
        Assert.Equal("2", (string?)set.Services.Get<UserProfile>()!.Section("uikindsmod").Attribute("hellos"));
    }

    static int SetsInUse(ModSet set)
    {
        var entry = set.Mods.SelectMany(m => m.ClientEntries).Single(e => e.GetType().FullName == "UiKindsMod.ClientEntry");
        return (int)entry.GetType().GetProperty("SetsInUse")!.GetValue(null)!;
    }

    // the built-in core.mainmenu from the repository's src/Base, its code the game's Sadk.MainMenu
    static ModSource MainMenu()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Base", "core.mainmenu"))) dir = Path.GetDirectoryName(dir);
        return ModSource.BuiltIn(Path.Combine(dir ?? throw new DirectoryNotFoundException("src/Base/core.mainmenu"), "src", "Base", "core.mainmenu"));
    }

    static int Hellos(ModSet set)
    {
        var entry = set.Mods.SelectMany(m => m.ClientEntries).Single(e => e.GetType().FullName == "UiKindsMod.ClientEntry");
        return (int)entry.GetType().GetProperty("Hellos")!.GetValue(null)!;
    }

    sealed class NoHost : IIntentHost
    {
        public void ShowMode(IntentView mode) { }
        public void ShowOverlay(IntentView overlay, bool modal) { }
        public void RaiseOverlay(IntentView overlay) { }
        public void Remove(IntentView view) { }
        public void Log(string line) { }
        public void LogError(string line) => throw new InvalidOperationException(line);
    }
}
