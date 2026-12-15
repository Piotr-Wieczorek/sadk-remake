using System.Diagnostics;
using System.Globalization;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Engine.Updates;
using Sadk.Presentation.Settings;

namespace Sadk.Game;

/// <summary>
/// A release's updates (docs/development.md "Releases"). A game folder with <c>build.json</c> (<see cref="GameBuild"/>) asks
/// GitHub at the start for the latest release of its repository; when that is newer (and not skipped), the setting decides
/// (<see cref="UpdateSettings.Mode"/>): <c>Ask</c> opens <c>engine.update</c> in the main menu, <c>Automatic</c> downloads it at
/// once and installs it when the game ends.
/// <para>
/// A running game cannot replace its own files (Windows keeps the executable, the <c>.pck</c> and the assemblies open), so
/// the new release installs itself: it is downloaded and unpacked into the game folder's <c>.update/</c>, its executable is
/// started headless with <c>--apply-update=&lt;game folder&gt; --wait-pid=&lt;this game&gt;</c> (and <c>--restart</c> after
/// "Update and restart"), and this game quits. That run waits for this game to end, installs its folder over the game
/// folder (<see cref="GameInstall.Install"/>: the player's settings, profiles and mods stay), starts the game again when
/// asked, and ends. The next start removes <c>.update/</c> and says why an install failed (the game folder is then the old
/// game again).
/// </para>
/// </summary>
public static class GameUpdater
{
    const string ApplyArg = "apply-update", WaitArg = "wait-pid", RestartArg = "restart";

    // how long the installing run waits for the old game to end
    static readonly TimeSpan WaitForOldGame = TimeSpan.FromMinutes(2);

    static System.Net.Http.HttpClient? http;
    static string? stagedFolder;
    static bool installAtQuit;

    /// <summary>
    /// This game's release (null: not a release, or not looked at yet).
    /// </summary>
    public static GameBuild? Build { get; private set; }

    /// <summary>
    /// The newer release found at the start (null: none).
    /// </summary>
    public static GameRelease? Offered { get; private set; }

    static string Staging => Path.Combine(Boot.GameFolder, GameInstall.StagingFolder);

    // ── the installing run ──

    /// <summary>
    /// <c>--apply-update</c>: this run is a new release unpacked in a game folder's staging folder; it installs itself over
    /// that game folder once the old game has ended, starts the game there with <c>--restart</c> (also after a failure, which
    /// it leaves in the staging folder's <see cref="GameInstall.FailureFile"/>), and the caller quits. False for every other
    /// run.
    /// </summary>
    public static bool ApplyIfAsked(IReadOnlyDictionary<string, string> args)
    {
        if (!args.TryGetValue(ApplyArg, out var target) || target.Length == 0) return false;
        try
        {
            if (args.TryGetValue(WaitArg, out var pid) && int.TryParse(pid, CultureInfo.InvariantCulture, out int id)) WaitFor(id);
            GameInstall.Install(Boot.GameFolder, target);
            GD.Print($"update: {Boot.GameFolder} installed over {target}");
        }
        catch (Exception e)
        {
            GD.PrintErr($"update: the install over {target} failed: {e}");
            try { File.WriteAllText(Path.Combine(target, GameInstall.StagingFolder, GameInstall.FailureFile), $"{GameBuild.Load(Boot.GameFolder)?.Tag}\n{e.Message}"); }
            catch (Exception f) when (f is IOException or UnauthorizedAccessException) { }
        }
        if (args.ContainsKey(RestartArg))
        {
            var game = Path.Combine(target, Path.GetRelativePath(Boot.GameFolder, OS.GetExecutablePath()));
            if (OS.CreateProcess(game, Array.Empty<string>()) <= 0) GD.PrintErr($"update: {game} did not start");
        }
        return true;
    }

    static void WaitFor(int pid)
    {
        Process old;
        try { old = Process.GetProcessById(pid); }
        catch (ArgumentException) { return; }   // already ended
        using (old)
            if (!old.WaitForExit(WaitForOldGame)) throw new TimeoutException($"the old game (process {pid}) is still running");
    }

    // ── the running game ──

    /// <summary>
    /// The start of a game nobody scripts, once the main menu is entered: the last install's failure said, the staging folder
    /// removed, and for a release the question for a newer one started.
    /// </summary>
    public static void Start(IntentBus bus)
    {
        if (Directory.Exists(Staging))
        {
            var failure = Path.Combine(Staging, GameInstall.FailureFile);
            if (File.Exists(failure))
            {
                var lines = File.ReadAllText(failure).Split('\n', 2);
                bus.Emit(EngineIds.Message, IntentTable.Engine, ("title", "!engine.update.title"),
                    ("text", Locale.Format("!engine.update.installfailed", lines[0], lines.Length > 1 ? lines[1] : "")));
            }
            try { Directory.Delete(Staging, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.Print($"update: {Staging} stays until the next start ({e.Message})"); }
        }
        Build = GameBuild.Load(Boot.GameFolder);
        if (Build is null || UpdateSettings.Current.Mode == UpdateMode.Off) return;
        GD.Print($"update: this game is {Build.Tag} of {Build.Repository}");
        http = GameReleases.NewClient(EngineInfo.Version.ToString());
        _ = Look(bus, bus.CurrentModeId);
    }

    static async Task Look(IntentBus bus, string? menu)
    {
        var build = Build!;
        try
        {
            var latest = await GameReleases.LatestAsync(http!, build.Repository, CancellationToken.None);
            if (latest is null || !latest.IsNewerThan(build)) { GD.Print($"update: {latest?.Tag ?? "no release"} is the latest"); return; }
            if (latest.AssetFor(build) is null) { GD.Print($"update: {latest.Tag} has no {build.Asset}"); return; }
            var mode = UpdateSettings.Current.Mode;
            if (mode == UpdateMode.Ask && latest.Tag == UpdateSettings.Current.Skipped) { GD.Print($"update: {latest.Tag} is skipped"); return; }
            Offered = latest;
            GD.Print($"update: {latest.Tag} is out");
            if (mode == UpdateMode.Automatic)
            {
                await Stage(null);
                installAtQuit = true;
                GD.Print($"update: {latest.Tag} is installed when the game ends");
            }
            // only in the menu the start entered: a match the player started meanwhile is not interrupted (the next start asks)
            else if (bus.CurrentModeId == menu) bus.Emit(EngineIds.Update, IntentTable.Engine, ("tag", latest.Tag));
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException
                                     or InvalidDataException or NotSupportedException)
        {
            GD.Print($"update: {e.Message}");
        }
    }

    /// <summary>
    /// "Update and restart": downloads and unpacks the offered release (each step reported), starts it to install itself
    /// and to start the game again. Null when that is under way (the caller quits the game), else the problem to show.
    /// </summary>
    public static async Task<string?> InstallNow(Action<string> report)
    {
        try
        {
            if (stagedFolder is null) await Stage(report);
            report(Locale.Format("!engine.update.restarting", Offered!.Tag));
            installAtQuit = false;
            return LaunchInstaller(restart: true) ? null : Locale.Format("!engine.update.failed", "the new game did not start");
        }
        catch (UnauthorizedAccessException) { return Locale.Format("!engine.update.notwritable", Boot.GameFolder); }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or IOException or InvalidDataException or NotSupportedException)
        {
            return Locale.Format("!engine.update.failed", e.Message);
        }
    }

    /// <summary>
    /// The player skips the offered release: the question comes again only for a newer one.
    /// </summary>
    public static void Skip()
    {
        if (Offered is null) return;
        UpdateSettings.Current.Skipped = Offered.Tag;
        UpdateSettings.Current.NotifyChanged();
    }

    /// <summary>
    /// Just before the game ends: a release downloaded without asking (<see cref="UpdateMode.Automatic"/>) installs itself now.
    /// </summary>
    public static void BeforeQuit()
    {
        if (!installAtQuit) return;
        installAtQuit = false;
        LaunchInstaller(restart: false);
    }

    // downloads and unpacks the offered release into the staging folder
    static async Task Stage(Action<string>? report)
    {
        var release = Offered!;
        var asset = release.AssetFor(Build!)!;
        Directory.CreateDirectory(Staging);
        var archive = Path.Combine(Staging, asset.Name);
        string Mb(long bytes) => (bytes / 1048576.0).ToString("0", CultureInfo.InvariantCulture);
        var progress = report is null ? null : new Progress<long>(done => report(Locale.Format("!engine.update.downloading", release.Tag, Mb(done), Mb(asset.Size))));
        await GameReleases.DownloadAsync(http!, asset, archive, progress, CancellationToken.None);
        report?.Invoke(Locale.Format("!engine.update.unpacking", release.Tag));
        var folder = await Task.Run(() => GameInstall.Unpack(archive, Path.Combine(Staging, "new")));
        File.Delete(archive);
        stagedFolder = folder;
    }

    // starts the unpacked release's executable to install it once this game has ended
    static bool LaunchInstaller(bool restart)
    {
        var exe = Path.Combine(stagedFolder!, Path.GetRelativePath(Boot.GameFolder, OS.GetExecutablePath()));
        if (!File.Exists(exe)) { GD.PrintErr($"update: {exe} is not in the release"); return false; }
        var args = new List<string> { "--headless", "--", $"--{ApplyArg}={Boot.GameFolder}", $"--{WaitArg}={OS.GetProcessId()}" };
        if (restart) args.Add("--" + RestartArg);
        int pid = OS.CreateProcess(exe, args.ToArray());
        GD.Print($"update: {exe} installs {Offered?.Tag} (process {pid})");
        return pid > 0;
    }
}
