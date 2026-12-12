using Godot;
using Sadk.Engine.Data;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Tools.AssetBrowser;

/// <summary>
/// <c>tools.assetbrowser.reference {quit?}</c>: writes the reference for modders (<see cref="ModdingReference"/>: the fields of
/// every definition, every entry with its values, every XML document) into the user folder's <c>reference/</c> and shows where
/// it is, as an overlay over the current mode. With <c>quit=true</c> the game ends when it is written, with exit code 0, or 1
/// when something could not be written.
/// </summary>
[Overlay("tools.assetbrowser.reference", Modal = true)]
public sealed class ReferenceOverlay(ModContext ctx) : Overlay<CheckParams>
{
    protected override object? Open(CheckParams p)
    {
        var view = new ReferenceView { Context = ctx };
        view.CloseRequested += Close;
        view.Finished += ok =>
        {
            if (p.Quit) Intents.Emit("engine.quit", ("code", ok ? 0 : 1));
        };
        return view;
    }
}

/// <summary>
/// The window of <see cref="ReferenceOverlay"/>: what was written and where, a button that opens the folder.
/// </summary>
public partial class ReferenceView : CenterContainer
{
    readonly Label text = new() { Text = "!tools.assetbrowser.reference.writing", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(760, 0) };
    readonly LineEdit path = new() { Editable = false, Visible = false, SelectAllOnFocus = true };
    readonly Label about = new() { Text = "!tools.assetbrowser.reference.about", AutowrapMode = TextServer.AutowrapMode.WordSmart, Visible = false };
    readonly Button open = new() { Text = "!tools.assetbrowser.reference.open", Disabled = true };
    readonly Button close = new() { Text = "!tools.assetbrowser.close" };

    public ModContext Context { get; set; } = null!;
    public event Action? CloseRequested;
    public event Action<bool>? Finished;

    public override async void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        var box = new VBoxContainer { ThemeTypeVariation = ThemeVariations.ListColumn };
        box.AddChild(new Label { Text = "!tools.assetbrowser.reference.title", HorizontalAlignment = HorizontalAlignment.Center });
        box.AddChild(text);
        box.AddChild(path);
        box.AddChild(about);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        var folder = Path.Combine(OS.GetUserDataDir(), ModdingReference.FolderName);
        open.Pressed += () => OS.ShellOpen(folder);
        close.Pressed += () => CloseRequested?.Invoke();
        buttons.AddChild(open);
        buttons.AddChild(close);
        box.AddChild(buttons);
        var panel = new PanelContainer { ThemeTypeVariation = ThemeVariations.Dialog };
        panel.AddChild(box);
        AddChild(panel);

        // the mod set does not change while a mode of it runs, so the writing goes to a worker
        var (registry, vfs, documents) = (Context.Registry, Context.Vfs, Context.Documents!);
        ModdingReference.Result? result = null;
        string problem = "";
        try { result = await Task.Run(() => ModdingReference.Write(registry, vfs, documents, folder)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problem = e.Message; }
        foreach (var p in result?.Problems ?? []) GD.PushWarning($"tools.assetbrowser: reference: {p}");
        GD.Print(result is null ? $"tools.assetbrowser: reference not written: {problem}" : $"tools.assetbrowser: reference: {result.Entries} entries, {result.Documents} documents in {folder}");
        if (!IsInstanceValid(this)) return;
        text.Text = result is null ? Locale.Format("!tools.assetbrowser.reference.failed", problem)
            : Locale.Format("!tools.assetbrowser.reference.done", result.Entries, result.Documents)
                + (result.Problems.Count > 0 ? "\n" + Locale.Format("!tools.assetbrowser.reference.problems", result.Problems.Count) : "");
        path.Text = folder;
        path.Visible = about.Visible = result is not null;
        open.Disabled = result is null;
        Finished?.Invoke(result is { Problems.Count: 0 });
    }
}
