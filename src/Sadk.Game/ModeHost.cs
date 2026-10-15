using Godot;
using Sadk.Engine.Intents;
using Sadk.Presentation.Ui;

namespace Sadk.Game;

/// <summary>
/// Shows the views of modes and overlays (docs/remake/mods.md §11a): a mode's <c>Control</c> fills the screen layer (any
/// other node, such as a match's 3D world, goes under the world root); overlays stack on a layer above in the order
/// they were opened, a modal one behind a shade that takes the input. Both layers start with a root that carries the UI
/// theme (<see cref="UiTheme"/>), so modes and overlays are styled alike. Views are freed at once when their mode or
/// overlay goes, so nothing of a mod is left when its code is unloaded.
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
            var shade = new Panel { ThemeTypeVariation = ThemeVariations.ModalShade, MouseFilter = Control.MouseFilterEnum.Stop };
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
