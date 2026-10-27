using System.Runtime.CompilerServices;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The intents of a mod set (docs/remake/mods.md §11a): attributes and intents.xml as one document per mod, merged,
/// patched, checked, bound; the bus with modes, overlays, handlers, events, listeners and routes. The test mod
/// <c>IntentMod</c> is a real assembly in a collectible context; its views are strings.
/// </summary>
[Collection("harmony")]
public sealed class IntentTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    sealed class Host : IIntentHost
    {
        public List<string> Lines { get; } = new();
        public object? Mode { get; private set; }
        public List<object?> Overlays { get; } = new();
        public void ShowMode(IntentView m) { Mode = m.View; Lines.Add($"show {m.Id}"); }
        public void ShowOverlay(IntentView o, bool modal) { Overlays.Add(o.View); Lines.Add($"overlay {o.Id}{(modal ? " modal" : "")}"); }
        public void RaiseOverlay(IntentView o) { Overlays.Remove(o.View); Overlays.Add(o.View); Lines.Add($"raise {o.Id}"); }
        public void Remove(IntentView v)
        {
            if (ReferenceEquals(Mode, v.View)) Mode = null;
            Overlays.Remove(v.View);
            Lines.Add($"remove {v.Id}");
        }
        public void Log(string line) => Lines.Add(line);
        public void LogError(string line) => Lines.Add("error: " + line);
    }

    sealed class Shell : Mode
    {
        public override object? Enter(Intent intent) => "shell: " + intent.String("reason");
    }

    sealed class Options : Overlay
    {
        public List<string> Reopened { get; } = new();
        public override object? Open(Intent intent) => "options: " + intent.String("tab");
        public override void Reopen(Intent intent) => Reopened.Add(intent.String("tab") ?? "");
    }

    string IntentMod(string? xml = null)
    {
        var dir = kit.CodeMod("intentmod", "IntentMod");
        if (xml is not null) kit.File(dir, "intents.xml", xml);
        return dir;
    }

    /// <summary>
    /// A mod of data only that names intentmod as a dependency.
    /// </summary>
    string DataMod(string id, string? intents = null, string? patch = null)
    {
        var dir = kit.Mod(id, extra: "<Dependencies><Requires id=\"intentmod\"/></Dependencies>");
        if (intents is not null) kit.File(dir, "intents.xml", intents);
        if (patch is not null) kit.File(dir, "patches/intents.xml", patch);
        return dir;
    }

    (ModSet Set, IntentBus Bus, Host Host) Load(params string[] enabled)
    {
        var host = new Host();
        var bus = new IntentBus(host) { Trace = true };
        bus.HostMode("engine.shell", () => new Shell());
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), enabled);
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost { Vfs = new VirtualFileSystem(), AssetLoaders = loaders, Log = host.Log, Intents = bus }, order);
        bus.Use(set.Intents!, set);
        return (set, bus, host);
    }

    static void Emit(IntentBus bus, string key, params (string, object)[] ps)
    {
        bus.Emit(new Intent(key, ps.ToDictionary(p => p.Item1, p => p.Item2), "test"));
        bus.Pump();
    }

    /// <summary>
    /// What the mod's entry point saw, copied out, in a frame of its own (no local may keep the mod alive).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static (int Count, List<string> Seen) EntryState(ModSet set)
    {
        var entry = set.Mods.First(m => m.Id == "intentmod").Entries[0];
        var t = entry.GetType();
        return ((int)t.GetProperty("Count")!.GetValue(entry)!, ((IEnumerable<string>)t.GetProperty("Seen")!.GetValue(entry)!).ToList());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<string> Describe(ModSet set) => set.Intents!.Describe().ToList();

    static void Unload(ModSet set, IntentBus bus)
    {
        bus.Release();
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
    }

    [Fact]
    public void AttributesAndIntentsXmlMakeOneTable()
    {
        IntentMod("""
            <Intents>
              <Modes><Mode id="intentmod.xml" class="IntentMod.XmlMode"><Param name="title" type="string"/></Mode></Modes>
              <Events><Event id="intentmod.ping"><Param name="n" type="int" default="1"/></Event></Events>
              <Listeners><On id="intentmod.pong" event="intentmod.ping" emit="intentmod.note"/></Listeners>
            </Intents>
            """);
        var (set, bus, _) = Load("intentmod");
        CheckTable(set);
        Unload(set, bus);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CheckTable(ModSet set)
    {
        var t = set.Intents!;
        Assert.Empty(t.Diagnostics.Errors);
        var screen = t.Find("intentmod.screen")!;
        Assert.Equal((IntentKind.Mode, "IntentMod.ScreenMode"), (screen.Kind, screen.Source));
        Assert.Equal(new[] { "map", "frommatch" }, screen.Params.Select(p => p.Name));
        Assert.True(screen.Params[0].Required);
        Assert.False(screen.Params[1].Required);
        Assert.Equal("intents.xml", t.Find("intentmod.xml")!.Source);
        Assert.Equal(IntentKind.Event, t.Find("intentmod.done")!.Kind);
        Assert.True(t.Find("intentmod.note")!.Open);
        Assert.True(t.Find("intentmod.sticky")! is { Keep: true, Modal: true });
        Assert.Contains(t.Listeners, l => l.Id == "intentmod.boot" && l.Emit == "intentmod.screen" && l.Source == "assembly IntentMod");
        Assert.Contains(t.Listeners, l => l.Id == "intentmod.afterDone" && l.Method is not null && l.Conditional);
        Assert.Contains(t.Describe(), l => l.StartsWith("mode     intentmod.screen(map: string, frommatch: bool?)"));
    }

    [Fact]
    public void TheSameIdTwiceInOneModIsAnError()
    {
        IntentMod("""<Intents><Modes><Mode id="intentmod.screen" class="IntentMod.ScreenMode"/></Modes></Intents>""");
        var e = Assert.Throws<ModLoadException>(() => Load("intentmod"));
        Assert.Contains(e.Errors.Texts(), x => x.Contains("intentmod.screen is declared twice") && x.Contains("IntentMod.ScreenMode") && x.Contains("intents.xml"));
    }

    [Fact]
    public void AModDeclaresOnlyUnderItsOwnName()
    {
        IntentMod("""<Intents><Events><Event id="other.thing"/></Events></Intents>""");
        var e = Assert.Throws<ModLoadException>(() => Load("intentmod"));
        Assert.Contains(e.Errors.Texts(), x => x.Contains("other.thing") && x.Contains("outside its own namespace"));
    }

    [Fact]
    public void DeclaredParametersMustMatchTheRecord()
    {
        IntentMod("""<Intents><Modes><Mode id="intentmod.other" class="IntentMod.ScreenMode"><Param name="title" type="string"/></Mode></Modes></Intents>""");
        var e = Assert.Throws<ModLoadException>(() => Load("intentmod"));
        Assert.Contains(e.Errors.Texts(), x => x.Contains("ScreenParams has map, which the declaration lacks"));
        Assert.Contains(e.Errors.Texts(), x => x.Contains("the declaration has title, which ScreenParams lacks"));
    }

    [Fact]
    public void TheStartEntersTheModeAListenerEmits()
    {
        IntentMod();
        var (set, bus, host) = Load("intentmod");
        Emit(bus, "engine.start");
        Assert.Equal("screen:start", host.Mode);
        Assert.Equal("intentmod.screen", bus.CurrentModeId);
        Assert.Contains("enter start", EntryState(set).Seen);
        Unload(set, bus);
    }

    [Fact]
    public void AConditionalCodeListenerSwitchesTheModeAndEveryListenerRuns()
    {
        IntentMod();
        var (set, bus, host) = Load("intentmod");
        Emit(bus, "engine.start");
        Emit(bus, "intentmod.done", ("ok", false));
        Assert.Equal("screen:start", host.Mode);
        Emit(bus, "intentmod.done", ("ok", "true"), ("score", 20));
        Assert.Equal("screen:won big", host.Mode);
        var seen = EntryState(set).Seen;
        Assert.Contains("done False", seen);
        Assert.Contains("done True", seen);
        Assert.Contains("exit screen", seen);
        Unload(set, bus);
    }

    [Fact]
    public void OfTwoModeSwitchesTheConditionalOneWinsThenTheLaterOne()
    {
        IntentMod();
        DataMod("later", """<Intents><Listeners><On id="later.done" event="intentmod.done" emit="intentmod.altscreen"><Set name="map" value="later"/></On></Listeners></Intents>""");
        var (set, bus, host) = Load("intentmod", "later");
        Emit(bus, "intentmod.done", ("ok", true));
        Assert.Equal("screen:won", host.Mode);
        Assert.Contains(host.Lines, l => l.Contains("the listener later.done would switch to intentmod.altscreen; intentmod.afterDone wins"));
        Unload(set, bus);

        kit.File(Path.Combine(kit.ModsFolder, "later"), "intents.xml",
            """<Intents><Listeners><On id="later.done" event="intentmod.done" when="ok=true" emit="intentmod.altscreen"><Set name="map" value="later"/></On></Listeners></Intents>""");
        (set, bus, host) = Load("intentmod", "later");
        Emit(bus, "intentmod.done", ("ok", true));
        Assert.Equal("alt:later", host.Mode);
        Unload(set, bus);
    }

    [Fact]
    public void OverlaysReopenAndCloseWithTheirMode()
    {
        IntentMod();
        var (set, bus, host) = Load("intentmod");
        Emit(bus, "engine.start");
        Emit(bus, "intentmod.panel", ("title", "a"));
        Emit(bus, "intentmod.sticky");
        Emit(bus, "intentmod.panel", ("title", "b"));
        Assert.Equal(new object?[] { "sticky", "panel:a" }, host.Overlays);   // reopened: one panel, brought to the front
        Assert.Contains("overlay intentmod.sticky modal", host.Lines);
        Emit(bus, "intentmod.screen", ("map", "next"));
        Assert.Equal(new object?[] { "sticky" }, host.Overlays);               // the panel belonged to the old mode
        var seen = EntryState(set).Seen;
        Assert.Equal(new[] { "open a", "reopen b", "closed panel" }, seen.Where(s => s.Contains("panel") || s.StartsWith("open") || s.StartsWith("reopen")));
        Emit(bus, "intentmod.panel", ("title", "c"));
        CloseOwnPanel(bus);
        bus.Pump();
        Assert.Equal(new object?[] { "sticky" }, host.Overlays);
        Unload(set, bus);
        Assert.Empty(host.Overlays);                                         // released with the mod set
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CloseOwnPanel(IntentBus bus)
    {
        var panel = bus.Overlays.Single(o => o.Id == "intentmod.panel");
        panel.GetType().GetMethod("CloseSelf")!.Invoke(panel, null);
    }

    [Fact]
    public void ARouteOfAnotherModSendsTheIntentElsewhere()
    {
        IntentMod();
        DataMod("router", """<Intents><Routes><Route key="intentmod.screen" to="intentmod.altscreen"/></Routes></Intents>""");
        var (set, bus, host) = Load("intentmod", "router");
        Emit(bus, "engine.start");
        Assert.Equal("alt:start", host.Mode);
        Assert.Contains(Describe(set), l => l.StartsWith("route    intentmod.screen → intentmod.altscreen"));
        Unload(set, bus);
    }

    [Fact]
    public void ALaterModReplacesOrRemovesAListenerById()
    {
        IntentMod();
        DataMod("other", """<Intents><Listeners><On id="intentmod.boot" event="engine.start" emit="intentmod.screen"><Set name="map" value="replaced"/></On></Listeners></Intents>""");
        var (set, bus, host) = Load("intentmod", "other");
        Emit(bus, "engine.start");
        Assert.Equal("screen:replaced", host.Mode);
        Unload(set, bus);

        kit.File(Path.Combine(kit.ModsFolder, "other"), "intents.xml", """<Intents><Listeners><On id="intentmod.boot" remove="true"/></Listeners></Intents>""");
        (set, bus, host) = Load("intentmod", "other");
        Emit(bus, "engine.start");
        Assert.Equal("shell: no mod enters a mode at engine.start", host.Mode);
        Unload(set, bus);
    }

    [Fact]
    public void XPathPatchesChangeTheMergedIntents()
    {
        IntentMod();
        DataMod("patcher", patch: """
            <Patches><Patch file="intents.xml">
              <SetAttribute xpath="//On[@id='intentmod.boot']/Set[@name='map']" name="value" value="patched"/>
            </Patch></Patches>
            """);
        var (set, bus, host) = Load("intentmod", "patcher");
        Emit(bus, "engine.start");
        Assert.Equal("screen:patched", host.Mode);
        Unload(set, bus);
    }

    [Fact]
    public void HandlersTakeRecordsOrPlainIntents()
    {
        IntentMod();
        var (set, bus, host) = Load("intentmod");
        Emit(bus, "intentmod.count", ("by", 3));
        Emit(bus, "intentmod.count");
        Emit(bus, "intentmod.count", ("by", "x"));
        Emit(bus, "intentmod.note", ("anything", 1));
        Emit(bus, "intentmod.nothing");
        var (count, seen) = EntryState(set);
        Assert.Equal(4, count);
        Assert.Contains("intentmod.note { anything: 1 }", seen);
        Assert.Contains(host.Lines, l => l.Contains("with by = x, which is no int; dropped"));
        Assert.Contains(host.Lines, l => l.Contains("test emits intentmod.nothing, which nobody declares"));
        Unload(set, bus);
    }

    [Fact]
    public void AModeThatThrowsFallsBackToTheShell()
    {
        IntentMod();
        var (set, bus, host) = Load("intentmod");
        Emit(bus, "intentmod.broken");
        Assert.Equal("shell: the mode intentmod.broken failed: InvalidOperationException: broken on purpose", host.Mode);
        Unload(set, bus);
    }

    [Fact]
    public void UnloadingReleasesTheModesOverlaysAndCode()
    {
        IntentMod();
        for (int round = 0; round < 2; round++)
        {
            var (set, bus, host) = Load("intentmod");
            Emit(bus, "engine.start");
            Emit(bus, "intentmod.panel", ("title", "x"));
            Emit(bus, "intentmod.count", ("by", 2));
            Unload(set, bus);
            Assert.Null(host.Mode);
            Assert.Null(bus.CurrentMode);
        }
    }

    [Fact]
    public void TheGameHostsEngineOverlaysOverAnyModeAndTheyStayWhenTheModsGo()
    {
        IntentMod();
        var (set, bus, host) = Load("intentmod");
        var options = new Options();
        bus.HostOverlay("engine.options", () => options);
        Emit(bus, "engine.options", ("tab", "shadows"));
        Assert.Equal(new object?[] { "options: shadows" }, host.Overlays);
        Assert.Contains("overlay engine.options modal", host.Lines);
        Emit(bus, "engine.options", ("tab", "window"));
        Assert.Equal(new[] { "window" }, options.Reopened);
        Assert.Single(host.Overlays);
        // the mods go, the game's overlay stays
        Unload(set, bus);
        Assert.Equal(new object?[] { "options: shadows" }, host.Overlays);
        Assert.Equal("engine", bus.Overlays.Single().Owner);
    }
}
