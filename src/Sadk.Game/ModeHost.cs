using Godot;
using Sadk.Engine.Intents;
using Sadk.Presentation.Diagnostics;
using Sadk.Presentation.Ui;

namespace Sadk.Game;

/// <summary>
/// Shows the views of modes and overlays (docs/remake/mods.md §11a): a mode's <c>Control</c> fills the screen layer (any
/// other node, such as a match's 3D world, goes under the world root); overlays stack on a layer above in the order
/// they were opened, a modal one behind a shade that takes the input (<see cref="ModalShade"/>). Both layers start with a
/// root that carries the UI theme (<see cref="UiTheme"/>), so modes and overlays are styled alike. Views are freed at once
/// when their mode or
/// overlay goes, so nothing of a mod is left when its code is unloaded. Every change of mode asks for a sweep of the
/// managed heap (<see cref="MemorySweep"/>), run by <c>Boot</c> two frames later.
/// </summary>
public sealed class ModeHost : IIntentHost
{
    readonly Boot boot;
    readonly Control overlays;
    readonly Node world;
    readonly Dictionary<IntentView, Control> shades = new();

    /// <param name="boot">shows the modes' views</param>
    /// <param name="overlays">the overlays' layer's theme root (<see cref="UiTheme.Root"/>)</param>
    /// <param name="world">where a mode's other nodes go</param>
    public ModeHost(Boot boot, Control overlays, Node world)
    {
        this.boot = boot;
        this.overlays = overlays;
        this.world = world;
    }

    public void ShowMode(IntentView mode)
    {
        // the mode left is gone (Remove freed its view); what it held is swept once its queued frees are through
        MemorySweep.After($"the change to {mode.Id}");
        boot.ModeShown(mode.View);
        switch (mode.View)
        {
            case Control c: boot.Show(c); break;
            case Node n:
                boot.Show(new Control { MouseFilter = Control.MouseFilterEnum.Ignore });
                world.AddChild(n);
                break;
            default: boot.Show(new Control { MouseFilter = Control.MouseFilterEnum.Ignore }); break;
        }
    }

    public void ShowOverlay(IntentView overlay, bool modal)
    {
        if (overlay.View is not Node node) return;
        if (modal)
        {
            var shade = new ModalShade();
            shade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            overlays.AddChild(shade);
            shades[overlay] = shade;
        }
        overlays.AddChild(node);
    }

    public void RaiseOverlay(IntentView overlay)
    {
        if (shades.TryGetValue(overlay, out var shade)) overlays.MoveChild(shade, -1);
        if (overlay.View is Node node && node.GetParent() == overlays) overlays.MoveChild(node, -1);
    }

    public void Remove(IntentView view)
    {
        if (shades.Remove(view, out var shade)) Free(shade);
        boot.Forgotten(view.View);
        if (view.View is Node node)
        {
            boot.Forget(node);
            Free(node);
        }
    }

    static void Free(Node node)
    {
        if (!GodotObject.IsInstanceValid(node)) return;
        node.GetParent()?.RemoveChild(node);
        node.Free();
    }

    public void Log(string line) => GD.Print(line);
    public void LogError(string line) => GD.PrintErr(line);
}

/// <summary>
/// The shade behind a modal overlay: it dims what is below and takes every input the overlay leaves, keys as well as the
/// mouse, so nothing below (a free camera, a mode's shortcuts) reacts while the overlay is open. Godot hands unhandled
/// input to the nodes in reverse tree order, so the overlay above the shade sees it first (its Esc, its keys).
/// </summary>
public sealed partial class ModalShade : Panel
{
    public ModalShade()
    {
        Name = "Shade";
        // its colour is the theme's (variation ModalShade)
        ThemeTypeVariation = ThemeVariations.ModalShade;
        MouseFilter = MouseFilterEnum.Stop;
    }

    public override void _UnhandledInput(InputEvent e) => GetViewport().SetInputAsHandled();
}
