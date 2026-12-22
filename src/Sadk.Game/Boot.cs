using Godot;
using Sadk.Convert;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Game.Screens;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Ui;

namespace Sadk.Game;

/// <summary>
/// Start of the game (docs/remake/assets.md §8, mods.md §6.1): settings, the installation found and checked, the
/// first-start conversion when needed, the virtual file system mounted, the mods loaded; then <c>engine.start</c>, and from
/// there the mods decide what shows (mods.md §11a: modes, overlays, handlers, events, listeners, routes). The game is
/// only the host: it shows the views of modes and overlays (<c>ModeHost</c>), runs the intent bus once a frame and has its
/// own <c>engine.shell</c> (when no mod enters a mode) and <c>engine.mods</c> (the mods screen).
/// <para>
/// The first start asks for the installation (when none is found) and for the folder the converted files go into, and
/// keeps both in <c>settings.xml</c> in the game's own folder (GameFolderSettings, assets.md §3), with the player's
/// settings: the language, the window (<c>WindowSettings</c>, applied before the first picture) and the graphics
/// (<c>RenderSettings</c>, which every world renderer reads). A changed setting is written back half a second later and when
/// the game ends; <c>engine.options</c> is the options screen over any mode.
/// </para>
/// <para>
/// Arguments (after <c>--</c>): <c>--mod-dir=&lt;folder&gt;[;&lt;folder&gt;]</c> adds mod folders under development; <c>--enable=&lt;id&gt;[,&lt;id&gt;]</c>
/// switches mods on for this run (the profile stays as it is);
/// <c>--install=&lt;game folder&gt;</c> uses that installation; <c>--conversion=&lt;folder&gt;</c> keeps the converted files there;
/// <c>--language=&lt;code&gt;</c> shows the texts in that language for this run (the setting stays; <c>engine.language</c> changes it);
/// <c>--emit=&lt;key&gt;[?name=value&amp;...][;...]</c> emits intents once the start has settled (<c>tools.assetbrowser.check?quit=true</c>
/// checks every asset and ends the game with the result); <c>--press=&lt;button text&gt;[;...]</c> then presses those buttons one
/// after the other, as the player would (each must be visible; the text or its start; a check box is ticked or
/// unticked); <c>--trace-intents</c> logs every intent and the mods' intent
/// table; <c>--trace-audio</c> logs every sound started and the music's fades (<c>--audio-seed=&lt;n&gt;</c> seeds its draws for a
/// repeatable run); <c>--record-audio=&lt;wav file&gt;</c> records the
/// mixer's Master bus (or <c>--record-bus=&lt;name&gt;</c>) into that file when the game ends; <c>--quit</c> ends right after the start unless <c>--emit</c> or a picture is asked for; <c>--shot=&lt;png file&gt;</c> saves a
/// picture of the window once the intents have settled (then quits with <c>--quit</c>); with <c>--shot-after=&lt;seconds&gt;</c> the
/// picture is taken after that time whatever shows (the next frame drawn after it), and the game ends;
/// <c>--shot-count=&lt;n&gt;</c> with <c>--shot-every=&lt;seconds&gt;</c> takes a sequence of <c>n</c> pictures from then on, numbered
/// <c>&lt;name&gt;_00.png</c>, <c>&lt;name&gt;_01.png</c>, ..., before the game ends; <c>--script=&lt;file&gt;</c> runs a timed flow
/// across modes (intents, button presses, mouse clicks, focus changes, the end; see <c>RunScript</c>); it implies an
/// unattended start as <c>--quit</c> does (the start asks nothing), but the game ends only with the script's <c>quit</c>.
/// </para>
/// </summary>
public partial class Boot : Node
{
    public static Dictionary<string, string> Args { get; } = new();

    public static string ConversionFolder { get; private set; } = "";

    /// <summary>
    /// The game's own folder: next to the executable in an exported game (on macOS the folder that holds the app bundle,
    /// whose executable is <c>SAdK Remake.app/Contents/MacOS/SAdK Remake</c>: the export puts the game folders beside
    /// the bundle, tools/export-game.sh), the project folder when run from the editor.
    /// </summary>
    public static string GameFolder => OS.HasFeature("template")
        ? ExportedGameFolder(OS.GetExecutablePath(), OS.HasFeature("macos"))
        : ProjectSettings.GlobalizePath("res://");

    static string ExportedGameFolder(string executable, bool macOS)
    {
        var folder = Path.GetDirectoryName(executable)!;
        if (!macOS || Path.GetFileName(folder) != "MacOS") return folder;
        var contents = Path.GetDirectoryName(folder);
        var bundle = contents is null || Path.GetFileName(contents) != "Contents" ? null : Path.GetDirectoryName(contents);
        return bundle is not null && bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(bundle)!
            : folder;
    }

    Control? screen;
    // the modes' layer's root, which carries the UI theme to the screens (Sadk.Presentation.Ui.UiTheme)
    Control screens = null!;
    GameFolderSettings settings = null!;
    // the problems of settings.xml printed so far (a mod's section read later adds its own)
    int reported;
    // when the changed settings are written, in real seconds (PresentationClock.Real; NaN: nothing to write)
    double saveAt = double.NaN;
    MapEntry? mapEntry;

    public override async void _Ready()
    {
        // the host, the interface and the overlays keep working while the game is paused (SceneTree.Paused); the world
        // pauses, apart from what keeps itself running (the renderer, the free camera)
        ProcessMode = ProcessModeEnum.Always;
        Sadk.Presentation.Rendering.ClockDriver.Ensure(this);
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            var kv = a.TrimStart('-').Split('=', 2);
            Args[kv[0]] = kv.Length > 1 ? kv[1] : "";
        }
        // a release unpacked by the old game to install itself over its game folder, then end (GameUpdater)
        if (GameUpdater.ApplyIfAsked(Args)) { Quit(); return; }
        UserData.RootOverride = OS.GetUserDataDir();
        settings = LoadSettings();
        GD.Print($"game {Sadk.Engine.Mods.EngineInfo.Version}, lockstep build {Sadk.Session.LockstepBuild.Short}");
        GD.Print($"settings: {settings.Path}");
        // the player's settings: the window's apply now, before the first picture; the graphics' when a world is drawn
        settings.Bind(WindowSettings.Current);
        // the first start (no graphics stored yet): the preset of the adapter, as the original picks one on its first run
        // (renderer.md §19, GraphicsPresets.Detected); stored with the first save, so later starts keep the player's choice
        bool firstStart = !settings.Holds(typeof(RenderSettings));
        settings.Bind(RenderSettings.Current);
        if (firstStart)
        {
            var adapter = RenderingServer.GetVideoAdapterType();
            var preset = GraphicsPresets.All[GraphicsPresets.Detected(adapter)];
            preset.Apply(RenderSettings.Current);
            GD.Print($"graphics: first start, adapter {RenderingServer.GetVideoAdapterName()} ({adapter}): preset {preset.Level}");
        }
        settings.Bind(InputSettings.Current);
        settings.Bind(InterfaceSettings.Current);
        settings.Bind(AudioSettings.Current);
        settings.Bind(NetworkSettings.Current);
        settings.Bind(UpdateSettings.Current);
        // the sections the mods register: kept under their mod's <Mod id>, read when a mod registers one, written when it changes
        // and when its mod unloads (its values stay in the file for the next load)
        settings.Follow(EngineOptions.Sections, SettingsChanged);
        EngineOptions.Sections.Registered += _ => ReportSettingsProblems();
        ReportSettingsProblems();
        WindowSettings.Current.Apply();
        // the interface's size before the first screen is laid out (Interface size, Auto: the screen's scale)
        UiScale.Attach(GetTree().Root);
        WindowSettings.Current.Changed += () =>
        {
            WindowSettings.Current.Apply();
            SettingsChanged();
        };
        RenderSettings.Current.Changed += SettingsChanged;
        InputSettings.Current.Changed += SettingsChanged;
        // the volumes apply at once (the audio node follows the section) and are kept
        AudioSettings.Current.Changed += SettingsChanged;
        // the network options are read where they are used, and kept
        NetworkSettings.Current.Changed += SettingsChanged;
        // a release's updates: read at the start, the skipped release kept (GameUpdater)
        UpdateSettings.Current.Changed += SettingsChanged;
        // a new interface font: the UI theme made again, every screen follows
        var font = InterfaceSettings.Current.Font;
        InterfaceSettings.Current.Changed += () =>
        {
            if (InterfaceSettings.Current.Font != font)
            {
                font = InterfaceSettings.Current.Font;
                GameAssets.RebuildTheme();
            }
            SettingsChanged();
        };
        // the detected preset is kept at once
        if (firstStart) SettingsChanged();
        // the world renderers' global shader parameters and the free camera's input actions live as long as the game
        // (renderer.md §7.3, §8.1): declared before any shader compiles, whichever mods come and go; the actions with
        // the player's bindings (settings.xml <Input>)
        Sadk.Presentation.Rendering.RenderGlobals.DeclareAll();
        Sadk.Presentation.Rendering.CameraActions.Declare();
        foreach (var (action, events) in Sadk.Presentation.Diagnostics.PerformanceHud.Defaults) InputActions.Declare(action, events);
        var world = new Node { Name = "World", ProcessMode = ProcessModeEnum.Pausable };
        AddChild(world);
        // the audio of the whole run (docs/sim/audio.md): its buses, the volumes, the mod set's sounds once it is loaded
        Sadk.Presentation.Audio.AudioService.Trace = Args.ContainsKey("trace-audio");
        Sadk.Presentation.Audio.AudioService.RecordTo = Args.GetValueOrDefault("record-audio") is { Length: > 0 } recordTo ? recordTo : null;
        if (Args.GetValueOrDefault("record-bus") is { Length: > 0 } recordBus) Sadk.Presentation.Audio.AudioService.RecordBus = recordBus;
        if (int.TryParse(Args.GetValueOrDefault("audio-seed"), out int audioSeed)) Sadk.Presentation.Audio.AudioService.Seed = audioSeed;
        AddChild(new Sadk.Presentation.Audio.AudioService());
        // the mouse cursor of the whole run (nUi::Cursor, cursors.xml): its pictures once the mod set is loaded
        AddChild(new Sadk.Presentation.Ui.UiCursor());
        // Godot's plain tooltips do not wrap; long hints are broken into lines
        TooltipWrap.Install(GetTree());
        var layer = new CanvasLayer { Name = "Modes" };
        AddChild(layer);
        screens = UiTheme.Root("Screens");
        layer.AddChild(screens);
        var overlays = new CanvasLayer { Name = "Overlays", Layer = 10 };
        AddChild(overlays);
        var overlayRoot = UiTheme.Root("OverlayRoot");
        overlays.AddChild(overlayRoot);
        // the performance display over every screen and overlay (InterfaceSettings.Performance, F3)
        var diagnostics = new CanvasLayer { Name = "Diagnostics", Layer = 100 };
        AddChild(diagnostics);
        var diagnosticsRoot = UiTheme.Root("DiagnosticsRoot");
        diagnostics.AddChild(diagnosticsRoot);
        diagnosticsRoot.AddChild(new Sadk.Presentation.Diagnostics.PerformanceHud());
        // the engine's own assets from the start: the UI theme for the screens before the conversion
        bool engineThere = GameAssets.MountEngine();
        // the engine's own texts for the screens before the installation is mounted (GameText.Start replaces them)
        GameText.StartEngine(Args.GetValueOrDefault("language") is { Length: > 0 } early ? early : settings.Language);
        var bus = new IntentBus(new ModeHost(this, overlayRoot, world)) { Trace = Args.ContainsKey("trace-intents") };
        bus.HostMode(EngineIds.Shell, () => new ShellMode());
        bus.HostMode(EngineIds.Mods, () => new ModsMode());
        bus.HostOverlay(EngineIds.Options, () => new OptionsOverlay());
        bus.HostHandler(EngineIds.Quit, i => Quit(i.Int("code")));
        // the player's language: every translated control follows at once; the choice is kept in settings.xml
        bus.HostHandler(EngineIds.Language, i =>
        {
            GameText.SetLanguage(i.String("code") ?? "");
            settings.Language = GameText.Service?.Language;
            SaveSettings();
            // the original's bitmap fonts are the language folder's
            if (InterfaceSettings.Current.Font == InterfaceFont.Original) GameAssets.RebuildTheme();
        });
        GameMods.Attach(bus);
        // a map's own mods and code (docs/remake/map-editor.md §6): what a mode of a map waits for before it is entered;
        // --map-code=allow|without answers the question in a run nobody watches
        mapEntry = new MapEntry(this, bus, new MapGate(GameAssets.Vfs, MapConsents.Load(UserData.Root))
        {
            Always = Args.GetValueOrDefault("map-code") switch { "allow" => MapAnswer.Allow, "without" => MapAnswer.Without, _ => null },
            Installed = () => new InstalledMods(GameMods.Catalog, GameMods.PlayerSet, GameMods.MapSet),
            // assetshare (docs/remake/multiplayer.md §4): the maps and mods a room's host sent, kept apart from the player's own
            Share = new AssetShareHome
            {
                ModsFolder = GameMods.ModsFolder,
                Refresh = () =>
                {
                    ReceivedAssets.MountMaps(GameAssets.Vfs);
                    GameMods.Scan(Args.TryGetValue("mod-dir", out var dev) ? dev.Split(';', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>());
                },
                Loaded = () => GameMods.Current?.Mods.Select(m => m.Source) ?? Enumerable.Empty<ModSource>(),
            },
        });
        GameMods.Maps = mapEntry.Gate;
        bus.HostOverlay(EngineIds.MapCode, () => new MapCodeOverlay(mapEntry));
        bus.HostOverlay(EngineIds.Message, () => new MessageOverlay());
        bus.HostOverlay(EngineIds.Update, () => new UpdateOverlay());
        if (Args.TryGetValue("shot-after", out var after) && Args.TryGetValue("shot", out var file) && double.TryParse(after, out var seconds))
            GetTree().CreateTimer(seconds, processAlways: true, processInPhysics: false, ignoreTimeScale: true).Timeout += async () =>
            {
                // the picture drawn after this frame's work, not the last one drawn: a long frame (shaders compiling)
                // can let the time run out before anything of the current state was drawn
                int count = Args.TryGetValue("shot-count", out var c) && int.TryParse(c, out int n) ? Math.Max(1, n) : 1;
                double every = Args.TryGetValue("shot-every", out var e)
                    && double.TryParse(e, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s) ? s : 0;
                for (int i = 0; i < count; i++)
                {
                    if (i > 0 && every > 0)
                        await ToSignal(GetTree().CreateTimer(every, processAlways: true, processInPhysics: false, ignoreTimeScale: true),
                            SceneTreeTimer.SignalName.Timeout);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    string path = count == 1 ? file : Path.Combine(Path.GetDirectoryName(file) ?? "",
                        $"{Path.GetFileNameWithoutExtension(file)}_{i:D2}{Path.GetExtension(file)}");
                    GetViewport().GetTexture().GetImage().SavePng(path);
                    GD.Print($"saved {path}");
                }
                Quit(0);
            };
        if (MissingFolders(engineThere) is { } missing)
        {
            // the game folder lacks what the build puts beside the program (an export made without tools/export-game.sh, a
            // copy without its folders): said in plain English, since the engine's texts are in engine/ themselves
            GD.PrintErr($"game folder incomplete: {missing}");
            if (Unattended) { Quit(3); return; }
            Show(new StartMessage($"The game's own files are missing: {missing}\n\nThe folders \"engine\" and \"base\" belong next to the "
                + "program. Build the game with tools/export-game.sh, or start it from the Godot editor once the solution is built."));
            return;
        }
        await Guarded(() => Start(Args.GetValueOrDefault("install")));
    }

    // the folders the build puts beside the program (engine/, base/) that the game folder lacks, or null when both are there
    static string? MissingFolders(bool engineThere)
    {
        var missing = new List<string>();
        if (!engineThere) missing.Add(Path.Combine(GameFolder, Sadk.Presentation.Assets.EngineAssets.FolderName));
        if (!Directory.Exists(GameMods.BaseFolder)) missing.Add(GameMods.BaseFolder);
        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    /// <summary>
    /// No player at the screen: <c>--quit</c>, or a <c>--script</c> run (its flow starts only after the start, so a
    /// start screen that waits for a press, the conversion's <c>Continue</c> after a reconversion among them, would
    /// hold it forever). The start then asks nothing: the default conversion folder, the conversion goes straight on,
    /// differences with the original are only logged, and a start that cannot go on ends with an exit code.
    /// </summary>
    bool Unattended => Args.ContainsKey("quit") || Args.ContainsKey("script");

    public override void _Process(double delta)
    {
        Sadk.Presentation.Diagnostics.MemorySweep.Frame();
        if (mapEntry?.Busy == true) mapEntry.Step();
        else
        {
            GameMods.Intents?.Pump();
            if (mapEntry?.Busy == false) mapEntry.Settle();
        }
        if (PresentationClock.Current.Real >= saveAt) SaveSettings();
    }

    public override void _ExitTree()
    {
        QuitWatch.Begin("the scene tree is taken down");
        if (!double.IsNaN(saveAt)) SaveSettings();
        QuitWatch.Step("the settings are saved");
        mapEntry?.Settle();
        QuitWatch.Step("the map entry is settled");
        // a release downloaded without asking installs itself once this game has ended
        GameUpdater.BeforeQuit();
        QuitWatch.Step("the start's node has left the tree; Godot frees the rest and ends the .NET side");
    }

    public override void _Notification(int what)
    {
        // the window's close button quits without a call of Quit (Godot accepts it itself)
        if (what == NotificationWMCloseRequest) QuitWatch.Begin("the window was closed");
    }

    /// <summary>
    /// Ends the game after this frame with an exit code; the quit's watch starts (<see cref="QuitWatch"/>).
    /// </summary>
    void Quit(int code = 0)
    {
        QuitWatch.Begin(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Quit({code}) was called"));
        GetTree().Quit(code);
    }

    /// <summary>
    /// A setting changed: written half a real second after the last change (a slider being dragged writes once), whatever
    /// the game speed and also while paused.
    /// </summary>
    void SettingsChanged() => saveAt = PresentationClock.Current.Real + 0.5;

    // what settings.xml has wrong, each problem once (a mod's section read when it registers adds its own)
    void ReportSettingsProblems()
    {
        foreach (var p in settings.Problems.Skip(reported)) GD.PrintErr(p);
        reported = settings.Problems.Count;
    }

    /// <summary>
    /// Shows a screen of the start or a mode's view in place of the previous one.
    /// </summary>
    public void Show(Control next)
    {
        if (screen is not null && IsInstanceValid(screen)) screen.QueueFree();
        screen = next;
        screen.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        screens.AddChild(screen);
    }

    /// <summary>
    /// A view the mode host frees itself.
    /// </summary>
    public void Forget(Node node)
    {
        if (screen == node) screen = null;
    }

    /// <summary>
    /// The settings file given with <c>--settings=&lt;file&gt;</c> (a run from the editor with a game folder's settings);
    /// else the game folder's, or the user folder's when the game folder has none but the user folder has (a game folder
    /// that was not writable at the first start).
    /// </summary>
    static GameFolderSettings LoadSettings()
    {
        if (Args.TryGetValue("settings", out var file) && file.Length > 0)
            return GameFolderSettings.LoadFile(Path.GetFullPath(file));
        var own = GameFolderSettings.Load(GameFolder);
        if (!File.Exists(own.Path) && File.Exists(Path.Combine(UserData.Root, GameFolderSettings.FileName)))
            return GameFolderSettings.Load(UserData.Root);
        return own;
    }

    void SaveSettings()
    {
        saveAt = double.NaN;
        if (settings.TrySave()) return;
        GD.PrintErr($"{settings.Path} is not writable; the settings are kept in {UserData.Root}");
        settings.Relocate(UserData.Root);
        if (!settings.TrySave()) GD.PrintErr($"{settings.Path} is not writable either; the settings are not kept");
    }

    /// <summary>
    /// Runs the start and catches what it throws: the error is logged and shown with the log's place (unattended: exit code
    /// 5), instead of the start screen standing still on its last message.
    /// </summary>
    async Task Guarded(Func<Task> start)
    {
        try
        {
            await start();
        }
        catch (Exception e)
        {
            GD.PrintErr($"start failed: {e}");
            if (Unattended) { Quit(5); return; }
            if (StartScreen is { } shown) shown.QueueFree();
            string log = ProjectSettings.GlobalizePath((string)ProjectSettings.GetSetting("debug/file_logging/log_path"));
            Show(new StartMessage(Locale.Format("!engine.startfailed", e.Message, log)));
        }
    }

    /// <summary>
    /// The interface's node tree as text (the <c>tree</c> step of a script): every <see cref="Control"/> under a node, one line
    /// each, indented by depth, as <c>name: class</c>. Names Godot numbers itself (<c>@Label@12</c>) are written without the
    /// number, so two runs of the same interface give the same lines.
    /// </summary>
    internal static List<string> ControlTree(Node root)
    {
        var lines = new List<string>();
        void Walk(Node node, int depth)
        {
            int next = depth;
            if (node is Control)
            {
                var name = System.Text.RegularExpressions.Regex.Replace(node.Name.ToString(), @"@(\w+)@\d+", "@$1");
                lines.Add($"{new string(' ', depth * 2)}{name}: {node.GetType().Name}");
                next = depth + 1;
            }
            foreach (var child in node.GetChildren()) Walk(child, next);
        }
        Walk(root, 0);
        return lines;
    }

    /// <summary>
    /// Finds the installation: the one given, the recorded one, the known places; else asks the player.
    /// </summary>
    async Task Start(string? given)
    {
        string? recorded = settings.InstallationPath;
        Installation? install = null;
        if (!string.IsNullOrEmpty(given)) install = Installation.LooksLikeInstall(given) ? Installation.Open(given) : null;
        else if (!string.IsNullOrEmpty(recorded)) install = Installation.LooksLikeInstall(recorded) ? Installation.Open(recorded) : null;
        else install = Installation.Find();
        if (install is null)
        {
            // assets.md §4.1 step 3: no start without the installation; say which folder was expected
            var expected = !string.IsNullOrEmpty(given) ? given : recorded;
            GD.PrintErr(expected is null ? "no installation found" : $"installation missing: {expected}");
            if (Unattended) { Quit(2); return; }
            Show(new InstallScreen(expected, path => _ = Guarded(() => Start(path))));
            return;
        }
        settings.InstallationPath = install.Root;

        // where the converted files go: given, recorded, or asked once (assets.md §3)
        var folder = Args.GetValueOrDefault("conversion") is { Length: > 0 } a ? a : settings.ConversionFolder;
        if (string.IsNullOrEmpty(folder))
        {
            if (Unattended) folder = UserData.DefaultConversionFolder;
            else
            {
                var ask = new ConversionFolderScreen(UserData.DefaultConversionFolder, install);
                Show(ask);
                folder = await ask.Choice;
                if (folder is null) { Quit(); return; }
            }
        }
        settings.ConversionFolder = folder;
        SaveSettings();
        await Continue(install, Path.Combine(folder, install.InstallId));
    }

    async Task Continue(Installation install, string conversionFolder)
    {
        var id = install.Identity;
        GD.Print($"installation {install.Root}: {id}{(id.IsKnown ? "" : " (not the known build)")}");
        ConversionFolder = conversionFolder;
        GD.Print($"conversion: {ConversionFolder}");
        string? language = Args.GetValueOrDefault("language") is { Length: > 0 } lang ? lang : settings.Language;
        // the converted installation mounted and its texts started (assets.md §8: the player's language, else the
        // installation's); its loading panel then stands from the first frame to the finished main menu
        bool mounted = false;
        void Mount()
        {
            GameAssets.MountConversion(ConversionFolder);
            GameText.Start(id.Language, language);
            mounted = true;
        }
        if (Converted(ConversionFolder)) Mount();
        // the check runs on a worker while the panel is made and drawn
        var checking = Task.Run(() => StartCheck.Run(install, ConversionFolder));
        await StartStage(StartStages.Stage.Check, draw: false, install);
        var check = await checking;
        GD.Print($"start check: {check.State}, {check.JobsToRun.Count} jobs");
        if (check.NeedsConversion)
        {
            HideStartScreen();
            var conversion = new ConversionScreen(install);
            Show(conversion);
            var result = await conversion.Run(install, ConversionFolder, check, autoContinue: Unattended);
            GD.Print($"conversion: {result.Ran} jobs in {result.Elapsed.TotalSeconds:F1} s, {result.Failed} failed");
            // the converted files changed under the mounted layer
            Mount();
        }
        else if (!mounted) Mount();
        // the comparison with the original (assets.md §4.1); differences the player has not accepted are shown once
        var comparing = Task.Run(() => Converter.Reverify(install, ConversionFolder));
        await StartStage(StartStages.Stage.Compare, draw: false, install);
        var record = await comparing;
        if (record?.Verification is { } v)
        {
            GD.Print(v.Edition is null ? "original: no reference edition for this installation"
                     : $"original: compared with {v.Edition}: {v.Differences.Count} differences (content {(v.ContentIsOriginal ? "original" : "modified")}, simulation {(v.SimulationIsOriginal ? "original" : "modified")})");
            if (!record.DifferencesSettled)
            {
                foreach (var d in v.Differences.Take(20)) GD.Print("  " + d);
                if (!Unattended)
                {
                    HideStartScreen();
                    var differences = new DifferencesScreen(v, install);
                    Show(differences);
                    if (!await differences.Choice) { Quit(); return; }
                    Converter.AcceptDifferences(ConversionFolder);
                }
            }
        }

        // the mods (mods.md §6.1 steps 1-8): the profile's set without the mods that cannot be used
        await StartStage(StartStages.Stage.Mods, draw: true, install);
        GameMods.Scan(Args.TryGetValue("mod-dir", out var dev) ? dev.Split(';', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>());
        // the profile's mods, plus the ones --enable switches on for this run only (a mod under development, started
        // from its project with `dotnet run`)
        var enable = Args.TryGetValue("enable", out var extra) ? extra.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : Array.Empty<string>();
        var modErrors = GameMods.Load(GameMods.Profile.EnabledIn(GameMods.Catalog).Concat(enable).Distinct().ToList());
        // what the player is told once the main menu stands, in one message box that stays until it is dismissed
        var notices = new List<string>();
        if (modErrors.Count > 0)
        {
            foreach (var e in modErrors) GD.PrintErr($"mods: {e}");
            if (Unattended) { Quit(3); return; }
            // no mod can be left out for it: the start goes on with the built-in base game alone; the mods screen changes the set
            notices.Add(Locale.Format("!engine.modsfailed", string.Join("\n", modErrors)));
            GameMods.Load(Array.Empty<string>());
        }
        // a mod this very run asks for with --enable is what it is about: a run nobody watches does not go on without it
        else if (Unattended && GameMods.LeftOut.Any(m => enable.Contains(m.Id))) { Quit(3); return; }
        // the mods left out (mods.md §5): the log has them; the mods screen marks their rows, and the profile keeps them
        if (GameMods.LeftOut.Count > 0) notices.Add(LeftOutMod.Message(GameMods.LeftOut, ModAuthorsFile()));
        // the mods that still write the slots' deprecated attribute names run in this version and will not in a future one
        // (decision 1 of the mod API review)
        if (GameMods.Current?.Deprecations is { Mods.Count: > 0 } deprecated) notices.Add(Locale.Format(DeprecatedNames.TextKey, deprecated.Titles));
        GD.Print($"file system: {string.Join(", ", GameAssets.Vfs.Layers.Select(l => $"{l.Name} ({l.Count} files)"))}");

        // the mods take over: engine.start, then the intents of the command line once the start has settled
        var bus = GameMods.Intents;
        await StartStage(StartStages.Stage.Menu, draw: true, install);
        bus.Emit(new Intent(EngineIds.Start, null, IntentTable.Engine));
        await Settle(bus);
        // over the first mode; a run nobody watches, or one that goes on with intents of its own, has them in the log alone
        if (notices.Count > 0 && !Unattended && !Args.ContainsKey("emit"))
        {
            bus.Emit(EngineIds.Message, IntentTable.Engine, ("title", "!engine.mods.title"), ("text", string.Join("\n\n", notices)));
            await Settle(bus);
        }
        // the first mode stands under the panel: its first frames, the sweep of the start's garbage, the wait while it makes its
        // first picture (the main menu's 3D village), then the fade over it
        if (StartScreen is { } shown)
        {
            shown.SetProgress(StartStages.Status(StartStages.Stage.Hold), StartStages.Fraction(StartStages.Stage.Hold));
            shown.Finish(() => modeView is IPreparingView { Preparing: true });
        }
        // a release looks for a newer one once the main menu is there; a run nobody watches never does
        if (!Unattended && !Args.ContainsKey("emit") && !Args.ContainsKey("shot")) GameUpdater.Start(bus);
        if (Args.TryGetValue("emit", out var emits))
        {
            foreach (var e in emits.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                bus.Emit(Intent.Parse(e, "args"));
            await Settle(bus);
        }
        if (Args.TryGetValue("press", out var presses))
            foreach (var text in presses.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var button = FindButton(GetTree().Root, text, exact: true) ?? FindButton(GetTree().Root, text, exact: false);
                if (button is null) { GD.PrintErr($"--press: no visible button \"{text}\""); if (Unattended) { Quit(4); return; } break; }
                GD.Print($"--press: {(button is Button pressed ? Shown(pressed) : "")}");
                if (button.ToggleMode) button.ButtonPressed = !button.ButtonPressed;   // a check box: ticked or unticked
                else button.EmitSignal(BaseButton.SignalName.Pressed);
                await Settle(bus);
            }
        if (Args.TryGetValue("script", out var script)) _ = RunScript(bus, script);
        if (Args.TryGetValue("shot", out var shot) && !Args.ContainsKey("shot-after"))
        {
            // the picture of the intents' screen, not of the start's panel over it
            if (StartScreen is { } covering) await ToSignal(covering, Node.SignalName.TreeExiting);
            for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng(shot);
            GD.Print($"saved {shot}");
            if (Unattended) Quit(0);
            return;
        }
        if (Unattended && !Args.ContainsKey("emit") && !Args.ContainsKey("shot-after") && !Args.ContainsKey("script")) Quit(0);
    }

    // the SDK's file that says how a mod moves to this version, as a path in the game folder; the list of every break where the
    // version has none of its own
    static string ModAuthorsFile()
    {
        string own = $"sdk/api/migrating-{EngineInfo.Version.Major}.{EngineInfo.Version.Minor}.md";
        return File.Exists(Path.Combine(GameFolder, own)) ? own : "sdk/api/breaking.md";
    }

    /// <summary>
    /// The loading panel of the start (<see cref="LoadingScreen"/>, <see cref="StartStages"/>): from the first frame of a start
    /// on a converted installation over every step of the start, hidden while a screen of the start asks the player
    /// something, and over the first mode until its first picture stands; null when none is shown (before a conversion) or
    /// after its fade.
    /// </summary>
    public LoadingScreen? StartScreen => startScreen is not null && IsInstanceValid(startScreen) && !startScreen.IsQueuedForDeletion() ? startScreen : null;

    LoadingScreen? startScreen;

    // the view of the mode shown (ModeHost), which the start's panel waits for while it prepares its first picture
    object? modeView;

    /// <summary>
    /// A mode's view is shown (<see cref="ModeHost.ShowMode"/>); null when it went.
    /// </summary>
    public void ModeShown(object? view) => modeView = view;

    /// <summary>
    /// A mode's or an overlay's view goes (<see cref="ModeHost.Remove"/>).
    /// </summary>
    public void Forgotten(object? view)
    {
        if (ReferenceEquals(view, modeView)) modeView = null;
    }

    /// <summary>
    /// Whether the conversion folder holds a converted installation (its files may still be stale: the start check says).
    /// </summary>
    static bool Converted(string conversionFolder) => Directory.Exists(Path.Combine(conversionFolder, "data", "game"));

    /// <summary>
    /// A stage of the start begins: its status text and the bar's place on the start's panel, made when the converted
    /// installation is mounted and shown again after a screen that asked. A stage whose work runs on the main thread waits for
    /// a frame drawn with them first (<paramref name="draw"/>); one whose work runs on a worker thread is drawn while it works.
    /// Without the conversion (the first start) the start's own look says that the installation is checked.
    /// </summary>
    async Task StartStage(StartStages.Stage stage, bool draw, Installation install)
    {
        string status = StartStages.Status(stage);
        if (StartScreen is null && startScreen is null && Converted(ConversionFolder) && GameAssets.Vfs.Layers.Any(l => l.Name == "install"))
        {
            var made = System.Diagnostics.Stopwatch.StartNew();
            var rc = new Sadk.Presentation.Rendering.RenderContext(GameAssets.Vfs, GameAssets.Cache, new Sadk.Engine.Registry.Registry(), null);
            startScreen = LoadingScreen.Of(rc, "start", "the start");
            AddChild(startScreen);
            foreach (var line in rc.Log) GD.PrintErr($"start: {line}");
            GD.Print($"start: the loading panel made in {made.ElapsedMilliseconds} ms");
        }
        if (StartScreen is { } shown)
        {
            shown.Visible = true;
            shown.SetProgress(status, StartStages.Fraction(stage));
        }
        else if (stage == StartStages.Stage.Check) Show(new StartMessage(status, install));
        if (draw) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    /// <summary>
    /// A screen of the start asks the player (the conversion, the differences, a mod problem): the start's panel steps aside
    /// until the next stage.
    /// </summary>
    void HideStartScreen()
    {
        if (StartScreen is { } shown) shown.Visible = false;
    }

    /// <summary>
    /// <c>--script=&lt;file&gt;</c>: a flow across modes as the player goes through it, one step per line at its time in real
    /// seconds from the end of the start (whatever the game speed, also while paused): <c>&lt;seconds&gt; &lt;intent&gt;</c>
    /// emits an intent, <c>&lt;seconds&gt; press &lt;button text&gt;</c> presses a visible button as <c>--press</c> does,
    /// <c>&lt;seconds&gt; click &lt;x&gt; &lt;y&gt; [right]</c> clicks the mouse at a point of the window (through the viewport's
    /// input, as a real click), <c>&lt;seconds&gt; wheel &lt;x&gt; &lt;y&gt; up|down [n] [shift]</c> turns the mouse wheel there by <c>n</c> notches
    /// (1 by default, one a frame), <c>&lt;seconds&gt; drag &lt;x0&gt; &lt;y0&gt; &lt;x1&gt; &lt;y1&gt; left|right|middle [frames]</c> holds a
    /// mouse button pressed at the first point and moves it by the way to the second (10 frames by default), <c>&lt;seconds&gt; move &lt;x&gt; &lt;y&gt;</c> moves the mouse
    /// there, <c>&lt;seconds&gt; look &lt;dx&gt; &lt;dy&gt;</c> moves it by that much where it is (a captured pointer's look turns), <c>&lt;seconds&gt; hold &lt;name&gt; &lt;seconds&gt;</c> holds a
    /// key that long, <c>&lt;seconds&gt; key &lt;name&gt;</c> presses and releases a key (Godot's key names: <c>Escape</c>,
/// <c>Space</c>, <c>V</c>, ...), <c>&lt;seconds&gt; focus out|in</c> sends the window's focus loss or gain to the tree,
    /// <c>&lt;seconds&gt; shot &lt;file&gt;</c> saves a picture of the window as a PNG, <c>&lt;seconds&gt; quit [code]</c> ends the game.
    /// Empty lines and lines starting with <c>#</c> are skipped.
    /// <code><![CDATA[
    /// 2 core.game.freegame
    /// 4 core.game.freegame.start
    /// 60 core.game.topbar?menu=1&entry=2
    /// 62 core.game.requester?yes=true
    /// 300 quit
    /// ]]></code>
    /// </summary>
    async Task RunScript(IntentBus bus, string file)
    {
        string[] lines;
        try { lines = File.ReadAllLines(file); }
        catch (IOException e) { GD.PrintErr($"--script: {e.Message}"); if (Unattended) Quit(4); return; }
        double start = PresentationClock.Current.Real;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2 || !double.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double at))
            {
                GD.PrintErr($"--script: not a step: \"{line}\"");
                continue;
            }
            double wait = start + at - PresentationClock.Current.Real;
            if (wait > 0)
                await ToSignal(GetTree().CreateTimer(wait, processAlways: true, processInPhysics: false, ignoreTimeScale: true),
                    SceneTreeTimer.SignalName.Timeout);
            var words = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            GD.Print($"--script: {at:0.##} s: {parts[1]}");
            switch (words[0])
            {
                case "quit":
                    Quit(words.Length > 1 && int.TryParse(words[1], out int code) ? code : 0);
                    return;
                case "shot" when words.Length >= 2:
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    var file2 = parts[1]["shot".Length..].Trim();
                    GetViewport().GetTexture().GetImage().SavePng(file2);
                    GD.Print($"saved {file2}");
                    break;
                case "tree" when words.Length >= 2:
                    var treeFile = parts[1]["tree".Length..].Trim();
                    File.WriteAllLines(treeFile, ControlTree(GetTree().Root));
                    GD.Print($"saved {treeFile}");
                    break;
                case "press":
                    var text = parts[1]["press".Length..].Trim();
                    var button = FindButton(GetTree().Root, text, exact: true) ?? FindButton(GetTree().Root, text, exact: false);
                    if (button is null) { GD.PrintErr($"--script: no visible button \"{text}\""); break; }
                    if (button.ToggleMode) button.ButtonPressed = !button.ButtonPressed;
                    else button.EmitSignal(BaseButton.SignalName.Pressed);
                    break;
                case "click" when words.Length >= 3 && float.TryParse(words[1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float x) && float.TryParse(words[2],
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float y):
                    var index = words.Length > 3 && words[3] == "right" ? MouseButton.Right : MouseButton.Left;
                    var at2 = new Vector2(x, y);
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = at2, GlobalPosition = at2 });
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = index, Pressed = true, Position = at2, GlobalPosition = at2,
                        ButtonMask = index == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left });
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = index, Pressed = false, Position = at2, GlobalPosition = at2 });
                    break;
                case "wheel" when words.Length >= 4 && float.TryParse(words[1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float wx) && float.TryParse(words[2],
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float wy):
                    var notch = words[3] == "up" ? MouseButton.WheelUp : MouseButton.WheelDown;
                    int notches = words.Length > 4 && int.TryParse(words[4], out int n) ? n : 1;
                    var wat = new Vector2(wx, wy);
                    // a modifier held with it: wheel 800 450 up 3 shift
                    bool wheelShift = words.Length > 5 && words[5].Equals("shift", StringComparison.OrdinalIgnoreCase);
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = wat, GlobalPosition = wat });
                    for (int i = 0; i < notches; i++)
                    {
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = notch, Pressed = true, Factor = 1, ShiftPressed = wheelShift, Position = wat, GlobalPosition = wat });
                        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = notch, Pressed = false, Factor = 1, ShiftPressed = wheelShift, Position = wat, GlobalPosition = wat });
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    }
                    break;
                case "key" when words.Length >= 2 && OS.FindKeycodeFromString(words[1].Split('+')[^1]) is var key && key != Key.None:
                    {
                        // modifiers before the key: Shift+Enter, Ctrl+A
                        var mods = words[1].Split('+')[..^1];
                        bool Has(string m) => mods.Any(x => x.Equals(m, StringComparison.OrdinalIgnoreCase));
                        InputEventKey Event(bool pressed) => new()
                        {
                            Keycode = key, PhysicalKeycode = key, Pressed = pressed,
                            ShiftPressed = Has("Shift"), CtrlPressed = Has("Ctrl"), AltPressed = Has("Alt"),
                        };
                        Input.ParseInputEvent(Event(true));
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        Input.ParseInputEvent(Event(false));
                        break;
                    }
                case "type" when words.Length >= 2:
                    // each character as a key press with its character, as typing it does (a focused edit field takes it)
                    foreach (char ch in parts[1]["type".Length..].Trim())
                    {
                        var typed = new InputEventKey { Unicode = ch, Pressed = true, Keycode = OS.FindKeycodeFromString(ch.ToString().ToUpperInvariant()) };
                        Input.ParseInputEvent(typed);
                        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                        Input.ParseInputEvent(new InputEventKey { Unicode = ch, Pressed = false, Keycode = typed.Keycode });
                    }
                    break;
                case "focus" when words.Length >= 2:
                    GetTree().Root.PropagateNotification(words[1] == "out" ? (int)NotificationApplicationFocusOut : (int)NotificationApplicationFocusIn);
                    break;
                case "drag" when words.Length >= 6 && TryFloats(words, 1, 4, out var dr):
                    var dragButton = words[5] switch
                    {
                        "right" => MouseButton.Right,
                        "middle" => MouseButton.Middle,
                        _ => MouseButton.Left,
                    };
                    await Drag(new Vector2(dr[0], dr[1]), new Vector2(dr[2], dr[3]), dragButton,
                        words.Length > 6 && int.TryParse(words[6], out int frames) ? Math.Max(1, frames) : 10);
                    break;
                case "move" when words.Length >= 3 && TryFloats(words, 1, 2, out var mv):
                    MoveMouse(new Vector2(mv[0], mv[1]), Vector2.Zero, 0);
                    break;
                case "look" when words.Length >= 3 && TryFloats(words, 1, 2, out var lk):
                    // a relative motion of the mouse where it is (a captured pointer's look: the first person's, the look-around)
                    var lookAt = GetViewport().GetMousePosition();
                    Input.ParseInputEvent(new InputEventMouseMotion { Position = lookAt, GlobalPosition = lookAt, Relative = new Vector2(lk[0], lk[1]) });
                    break;
                case "hold" when words.Length >= 3 && OS.FindKeycodeFromString(words[1]) is var heldKey && heldKey != Key.None
                        && double.TryParse(words[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double holdFor):
                    Input.ParseInputEvent(new InputEventKey { Keycode = heldKey, PhysicalKeycode = heldKey, Pressed = true });
                    await ToSignal(GetTree().CreateTimer(holdFor, processAlways: true, processInPhysics: false, ignoreTimeScale: true),
                        SceneTreeTimer.SignalName.Timeout);
                    Input.ParseInputEvent(new InputEventKey { Keycode = heldKey, PhysicalKeycode = heldKey, Pressed = false });
                    break;
                default:
                    bus.Emit(Intent.Parse(parts[1], "args"));
                    break;
            }
        }
    }

    static bool TryFloats(string[] words, int from, int count, out float[] values)
    {
        values = new float[count];
        for (int i = 0; i < count; i++)
            if (!float.TryParse(words[from + i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out values[i]))
                return false;
        return true;
    }

    /// <summary>
    /// The script's <c>drag</c>: the button pressed at <paramref name="from"/>, the mouse moved by <c>to − from</c> in
    /// <paramref name="frames"/> even steps (one a frame, from wherever the pointer then is), released.
    /// </summary>
    async Task Drag(Vector2 from, Vector2 to, MouseButton button, int frames)
    {
        var mask = button switch
        {
            MouseButton.Right => MouseButtonMask.Right,
            MouseButton.Middle => MouseButtonMask.Middle,
            _ => MouseButtonMask.Left,
        };
        MoveMouse(from, Vector2.Zero, 0);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = from, GlobalPosition = from, ButtonMask = mask });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        // each frame's step from where the pointer is then, as a hand moves it: a game that puts the pointer back (the original
        // camera's drag and look-around) sees the step, not the way from the start
        var step = (to - from) / frames;
        for (int i = 1; i <= frames; i++)
        {
            MoveMouse(GetViewport().GetMousePosition() + step, step, mask);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        var end = GetViewport().GetMousePosition();
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = end, GlobalPosition = end });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>
    /// The script's mouse to a point of the window: the system's pointer where there is one (its motion reaches the game as a
    /// player's does, and the viewport's mouse position follows it), else a motion event (no window, and Wayland, where a program
    /// may not move the pointer).
    /// </summary>
    static void MoveMouse(Vector2 to, Vector2 relative, MouseButtonMask mask)
    {
        if (DisplayServer.GetName() is not ("headless" or "Wayland")) Input.WarpMouse(to);
        else Input.ParseInputEvent(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = relative, ButtonMask = mask });
    }

    /// <summary>
    /// A visible button by the text it shows (its key translated) or by its text as set (the key itself).
    /// </summary>
    static BaseButton? FindButton(Node node, string text, bool exact)
    {
        bool Matches(string s) => exact ? s == text : s.StartsWith(text, StringComparison.Ordinal);
        if (node is Button b && b.IsVisibleInTree() && (Matches(Shown(b)) || Matches(TextOf(b).Text))) return b;
        foreach (var child in node.GetChildren())
            if (FindButton(child, text, exact) is { } found) return found;
        return null;
    }

    /// <summary>
    /// The text a button shows: its text through the translations when it translates.
    /// </summary>
    static string Shown(Button b) => TextOf(b) is var (at, text) && at.CanAutoTranslate() ? at.Tr(text) : TextOf(b).Text;

    // a button's text: its own, or that of the label it draws instead (UiFonts.Button)
    static (Control At, string Text) TextOf(Button b) =>
        b.Text.Length == 0 && b.GetChildren().OfType<Label>().FirstOrDefault() is { } label ? (label, label.Text) : (b, b.Text);

    /// <summary>
    /// Waits until the bus has nothing left to do (it runs in <c>_Process</c>).
    /// </summary>
    async Task Settle(IntentBus bus)
    {
        do await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        while (bus.Pending > 0);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
