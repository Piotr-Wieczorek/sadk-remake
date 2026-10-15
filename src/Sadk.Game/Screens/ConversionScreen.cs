using Godot;
using Sadk.Convert;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// The first-start conversion with its progress (docs/remake/assets.md §4.2); fed by the converter's progress events,
/// which arrive on the main thread through Godot's synchronisation context.
/// </summary>
public partial class ConversionScreen : PanelContainer
{
    readonly ProgressBar bar = new() { CustomMinimumSize = new Vector2(700, 28), ShowPercentage = true };
    readonly Label status = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly Label current = new() { HorizontalAlignment = HorizontalAlignment.Center, ClipText = true, CustomMinimumSize = new Vector2(700, 0) };
    readonly VBoxContainer box = new() { Alignment = BoxContainer.AlignmentMode.Center, ThemeTypeVariation = ThemeVariations.ScreenColumn };

    public ConversionScreen()
    {
        box.AddChild(new Label { Text = "Converting the original game's files (only at the first start and after changes) …", HorizontalAlignment = HorizontalAlignment.Center });
        box.AddChild(bar);
        box.AddChild(status);
        box.AddChild(current);
        var center = new CenterContainer();
        center.AddChild(box);
        AddChild(center);
    }

    public async Task<ConversionResult> Run(Installation install, string output, CheckResult check, bool autoContinue)
    {
        var progress = new Progress<ConversionProgress>(p =>
        {
            if (p.Done < bar.Value) return;
            bar.MaxValue = p.Total;
            bar.Value = p.Done;
            status.Text = $"{p.Done} / {p.Total}" + (p.Failed > 0 ? $"   ({p.Failed} failed)" : "");
            current.Text = p.Current;
        });
        var only = check.State == CheckState.Stale ? check.JobsToRun : null;
        var result = await Task.Run(() => Converter.RunAsync(install, output, only, progress));
        bar.Value = bar.MaxValue;
        current.Text = "";
        status.Text = $"Done in {result.Elapsed.TotalSeconds:F0} s: {result.Ran} files" + (result.Failed > 0 ? $", {result.Failed} failed (see the report)" : "");
        if (autoContinue) return result;
        var report = Path.Combine(output, "report.md");
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        var open = new Button { Text = "Show report" };
        open.Pressed += () => OS.ShellOpen(report);
        var next = new Button { Text = "Continue" };
        buttons.AddChild(open);
        buttons.AddChild(next);
        box.AddChild(buttons);
        await ToSignal(next, BaseButton.SignalName.Pressed);
        return result;
    }
}
