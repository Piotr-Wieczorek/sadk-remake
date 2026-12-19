using Godot;
using Sadk.Convert;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// The first-start conversion with its progress (docs/remake/assets.md §4.2), in the start's look (<see cref="StartPage"/>, over
/// the installation's loading picture): the bar with the share done, how many files of how many, how long it has run, the file
/// just converted, and the files that failed with their reasons as they come; after the last job, while the converted files
/// are compared with the original, a line says so. Fed by the converter's progress events, which arrive on the main thread
/// through Godot's synchronisation context.
/// </summary>
public partial class ConversionScreen : StartPage
{
    readonly ProgressBar bar = new() { ThemeTypeVariation = ThemeVariations.StartBar, CustomMinimumSize = new Vector2(0, 30), ShowPercentage = true };
    readonly Label status = null!, time = null!, current = null!, failedHead = null!;
    readonly ItemList failures = new() { ThemeTypeVariation = ThemeVariations.StartList, CustomMinimumSize = new Vector2(0, 120), Visible = false };
    readonly System.Diagnostics.Stopwatch clock = new();
    bool finished;

    public ConversionScreen() { }

    /// <param name="install">the installation being converted (its loading picture lies under the card)</param>
    public ConversionScreen(Installation? install) : base(install)
    {
        Text("!engine.conversion.running");
        Body.AddChild(bar);
        status = Text("");
        time = Text("", ThemeVariations.StartNote);
        current = Text("", ThemeVariations.StartNote);
        current.ClipText = true;
        current.AutowrapMode = TextServer.AutowrapMode.Off;
        failedHead = Text("!engine.conversion.failures", ThemeVariations.ErrorText, centred: false);
        failedHead.Visible = false;
        Body.AddChild(failures);
    }

    public override void _Process(double delta)
    {
        if (!clock.IsRunning || finished) return;
        time.Text = Locale.Format("!engine.conversion.elapsed", Duration(clock.Elapsed));
    }

    /// <summary>
    /// A time as minutes and seconds (<c>4:07</c>).
    /// </summary>
    public static string Duration(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    public async Task<ConversionResult> Run(Installation install, string output, CheckResult check, bool autoContinue)
    {
        clock.Start();
        var progress = new Progress<ConversionProgress>(p =>
        {
            if (p.Failure is { } failure)
            {
                failures.AddItem(failure);
                failures.Visible = failedHead.Visible = true;
            }
            if (p.Done < bar.Value) return;
            bar.MaxValue = p.Total;
            bar.Value = p.Done;
            status.Text = p.Failed > 0 ? Locale.Format("!engine.conversion.progress.failed", p.Done, p.Total, p.Failed)
                : Locale.Format("!engine.conversion.progress", p.Done, p.Total);
            // after the last job the record is written and the files compared with the original
            current.Text = p.Done >= p.Total ? "!engine.conversion.finishing" : Locale.Format("!engine.conversion.current", p.Current);
        });
        var only = check.State == CheckState.Stale ? check.JobsToRun : null;
        var result = await Task.Run(() => Converter.RunAsync(install, output, only, progress));
        finished = true;
        clock.Stop();
        bar.Value = bar.MaxValue;
        current.Text = "";
        time.Text = "";
        status.Text = result.Failed > 0 ? Locale.Format("!engine.conversion.done.failed", result.Elapsed.TotalSeconds, result.Ran, result.Failed)
            : Locale.Format("!engine.conversion.done", result.Elapsed.TotalSeconds, result.Ran);
        if (autoContinue) return result;
        var report = Path.Combine(output, "report.md");
        var open = Button("!engine.conversion.report");
        open.Pressed += () => OS.ShellOpen(report);
        var next = Button("!engine.continue");
        Buttons(open, next);
        await ToSignal(next, BaseButton.SignalName.Pressed);
        return result;
    }
}
