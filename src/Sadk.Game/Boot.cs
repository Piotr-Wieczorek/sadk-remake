using Godot;
using Sadk.Convert;
using Sadk.Engine;
using Sadk.Game.Screens;

namespace Sadk.Game;

/// Start of the game (docs/remake/assets.md §8, mods.md §6.1 steps 0-2): settings, the installation found and
/// checked, the first-start conversion when needed, the virtual file system mounted, then the menu.
///
/// The first start asks for the installation (when none is found) and for the folder the converted files go into, and
/// keeps both in `settings.xml` in the game's own folder (GameFolderSettings, assets.md §3).
///
/// Arguments (after `--`): `--mod-dir=<folder>[;<folder>]` adds mod folders under development;
/// `--install=<game folder>` uses that installation; `--conversion=<folder>` keeps the
/// converted files there; `--check-assets` loads every asset once
/// the file system is mounted and writes `user://asset-check.txt`; `--quit` ends after that (exit code 1 on a
/// failure), for unattended runs; `--browse=<kind>:<logical path>` opens the asset browser on that asset, and
/// `--shot=<png file>` saves a picture of the window a moment later (then quits with `--quit`); with
/// `--shot-after=<seconds>` the picture is taken after that time whatever screen shows, and the game ends.
public partial class Boot : Node
{
    public static Dictionary<string, string> Args { get; } = new();

    public static string ConversionFolder { get; private set; } = "";

    /// The game's own folder: next to the executable in an exported game, the project folder when run from the editor.
    public static string GameFolder => OS.HasFeature("template")
        ? Path.GetDirectoryName(OS.GetExecutablePath())!
        : ProjectSettings.GlobalizePath("res://");

    Control? screen;
    CanvasLayer layer = null!;
    GameFolderSettings settings = null!;

    public override async void _Ready()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            var kv = a.TrimStart('-').Split('=', 2);
            Args[kv[0]] = kv.Length > 1 ? kv[1] : "";
        }
        UserData.RootOverride = OS.GetUserDataDir();
        settings = LoadSettings();
        GD.Print($"settings: {settings.Path}");
        layer = new CanvasLayer();
        AddChild(layer);
        if (Args.TryGetValue("shot-after", out var after) && Args.TryGetValue("shot", out var file) && double.TryParse(after, out var seconds))
            GetTree().CreateTimer(seconds).Timeout += () =>
            {
                GetViewport().GetTexture().GetImage().SavePng(file);
                GD.Print($"saved {file}");
                GetTree().Quit(0);
            };
        await Start(Args.GetValueOrDefault("install"));
    }

    bool Unattended => Args.ContainsKey("quit");

    public void Show(Control next)
    {
        screen?.QueueFree();
        screen = next;
        screen.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(screen);
    }

    /// The game folder's settings; the user folder's when the game folder has none but the user folder has (a game
    /// folder that was not writable at the first start).
    static GameFolderSettings LoadSettings()
    {
        var own = GameFolderSettings.Load(GameFolder);
        if (!File.Exists(own.Path) && File.Exists(Path.Combine(UserData.Root, GameFolderSettings.FileName)))
            return GameFolderSettings.Load(UserData.Root);
        return own;
    }

    void SaveSettings()
    {
        if (settings.TrySave()) return;
        GD.PrintErr($"{settings.Path} is not writable; the settings are kept in {UserData.Root}");
        var fallback = GameFolderSettings.Load(UserData.Root);
        fallback.InstallationPath = settings.InstallationPath;
        fallback.ConversionFolder = settings.ConversionFolder;
        fallback.TrySave();
        settings = fallback;
    }

    /// Finds the installation: the one given, the recorded one, the known places; else asks the player.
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
            if (Unattended) { GetTree().Quit(2); return; }
            Show(new InstallScreen(expected, path => _ = Start(path)));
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
                var ask = new ConversionFolderScreen(UserData.DefaultConversionFolder);
                Show(ask);
                folder = await ask.Choice;
                if (folder is null) { GetTree().Quit(); return; }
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
        Show(new MessageScreen("Checking the installation …"));
        var check = await Task.Run(() => StartCheck.Run(install, ConversionFolder));
        GD.Print($"start check: {check.State}, {check.JobsToRun.Count} jobs");
        if (check.NeedsConversion)
        {
            var conversion = new ConversionScreen();
            Show(conversion);
            var result = await conversion.Run(install, ConversionFolder, check, autoContinue: Unattended);
            GD.Print($"conversion: {result.Ran} jobs in {result.Elapsed.TotalSeconds:F1} s, {result.Failed} failed");
        }
        // the comparison with the original (assets.md §4.1); differences the player has not accepted are shown once
        var record = await Task.Run(() => Converter.Reverify(install, ConversionFolder));
        if (record?.Verification is { } v)
        {
            GD.Print(v.Edition is null ? "original: no reference edition for this installation"
                     : $"original: compared with {v.Edition}: {v.Differences.Count} differences (content {(v.ContentIsOriginal ? "original" : "modified")}, simulation {(v.SimulationIsOriginal ? "original" : "modified")})");
            if (!record.DifferencesSettled)
            {
                foreach (var d in v.Differences.Take(20)) GD.Print("  " + d);
                if (!Unattended)
                {
                    var differences = new DifferencesScreen(v);
                    Show(differences);
                    if (!await differences.Choice) { GetTree().Quit(); return; }
                    Converter.AcceptDifferences(ConversionFolder);
                }
            }
        }
        GameAssets.MountConversion(ConversionFolder);

        // the mods (mods.md §6.1 steps 1-8): the profile's set; on errors the player may go on with the base game
        GameMods.Scan(Args.TryGetValue("mod-dir", out var dev) ? dev.Split(';', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>());
        var modErrors = GameMods.Load(GameMods.Profile.Enabled);
        if (modErrors.Count > 0)
        {
            foreach (var e in modErrors) GD.PrintErr($"mods: {e}");
            if (Unattended) { GetTree().Quit(3); return; }
            var ask = new MessageScreen("The enabled mods could not be loaded:\n\n" + string.Join("\n", modErrors) + "\n\nThe game goes on with the base game alone.");
            Show(ask);
            await ToSignal(GetTree().CreateTimer(1.0), SceneTreeTimer.SignalName.Timeout);
            var baseErrors = GameMods.Load(Array.Empty<string>());
            if (baseErrors.Count > 0) { Show(new MessageScreen("The base game could not be loaded:\n" + string.Join("\n", baseErrors))); return; }
        }
        GD.Print($"file system: {string.Join(", ", GameAssets.Vfs.Layers.Select(l => $"{l.Name} ({l.Count} files)"))}");

        if (Args.ContainsKey("check-assets"))
        {
            var check2 = new AssetCheckScreen();
            Show(check2);
            bool ok = await check2.Run(this);
            if (Unattended) { GetTree().Quit(ok ? 0 : 1); return; }
        }
        if (Args.TryGetValue("browse", out var browse))
        {
            var parts = browse.Split(':', 2);
            Show(new AssetBrowserScreen(this, parts[0], parts.Length > 1 ? parts[1] : null));
            if (Args.TryGetValue("shot", out var shot))
            {
                for (int i = 0; i < 10; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                GetViewport().GetTexture().GetImage().SavePng(shot);
                GD.Print($"saved {shot}");
            }
            if (Unattended) GetTree().Quit(0);
            return;
        }
        if (Unattended) { GetTree().Quit(0); return; }
        Show(new MenuScreen(this));
    }
}
