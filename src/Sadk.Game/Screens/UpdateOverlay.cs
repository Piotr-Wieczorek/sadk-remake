using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// <c>engine.update</c>: the question whether to install the newer release <see cref="GameUpdater"/> found (docs/development.md
/// "Releases"): its tag, this game's and the release's first line; "Update and restart" downloads and installs it (the steps
/// shown in the box) and quits, "Later" closes the box, "Skip this version" closes it for good for that release, "Release
/// notes" opens the release's page.
/// </summary>
public sealed class UpdateOverlay : Overlay
{
    public override object? Open(Intent intent)
    {
        // (the bus logs the error and opens nothing)
        var release = GameUpdater.Offered ?? throw new InvalidOperationException("no newer release was found");
        var build = GameUpdater.Build!;
        var box = EngineBox.Make("!engine.update.title", Locale.Format("!engine.update.offer", release.Tag, build.Tag, release.Summary));
        var install = UiFonts.Button("!engine.update.install");
        var later = UiFonts.Button("!engine.update.later");
        var skip = UiFonts.Button("!engine.update.skip");
        var notes = UiFonts.Button("!engine.update.notes");
        later.Pressed += Close;
        skip.Pressed += () => { GameUpdater.Skip(); Close(); };
        notes.Pressed += () => OS.ShellOpen(release.Page.AbsoluteUri);
        install.Pressed += async () =>
        {
            install.Visible = later.Visible = skip.Visible = false;
            var problem = await GameUpdater.InstallNow(box.Say);
            if (problem is null) { Intents.Emit(EngineIds.Quit); return; }
            box.Say(problem);
            later.Visible = true;
        };
        foreach (var b in new[] { install, later, skip, notes }) box.Buttons.AddChild(b);
        return box;
    }
}
