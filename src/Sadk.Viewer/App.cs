using Godot;
using Sadk.Viewer.Map;

namespace Sadk.Viewer;

/// Shell of the viewer: holds the installation and the command line, and switches between the model viewer
/// and the map viewer.
///
/// Arguments (after `--`): `--install=<game folder>`; `--map=<path below data>` starts in the map viewer.
public partial class App : Node
{
    public static Dictionary<string, string> Args { get; } = new();
    static GameInstall? install;
    static bool searched;
    public static GameInstall? Install
    {
        get
        {
            if (!searched) { install = GameInstall.Find(Args.GetValueOrDefault("install")); searched = true; }
            return install;
        }
    }

    static App? instance;
    Node? current;

    public override void _Ready()
    {
        instance = this;
        OriginalLight.Register();
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            var kv = a.TrimStart('-').Split('=', 2);
            Args[kv[0]] = kv.Length > 1 ? kv[1] : "";
        }
        Show(Args.ContainsKey("map") ? 1 : 0);
    }

    void Show(int mode)
    {
        current?.QueueFree();
        current = mode == 0 ? new ModelViewer() : new MapViewer();
        AddChild(current);
    }

    /// The selector at the top of either viewer's panel.
    public static Control ModeSwitch(int selected)
    {
        var o = new OptionButton();
        o.AddItem("Models");
        o.AddItem("Maps");
        o.Selected = selected;
        o.ItemSelected += i => { if (i != selected) instance?.CallDeferred(nameof(Switch), (int)i); };
        return o;
    }

    void Switch(int mode)
    {
        Args.Remove("model"); Args.Remove("map"); Args.Remove("shot");
        Show(mode);
    }
}
