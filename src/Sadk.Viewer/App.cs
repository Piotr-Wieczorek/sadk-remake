using Godot;

namespace Sadk.Viewer;

/// <summary>
/// Shell of the viewer: holds the installation and the command line, and shows the model viewer. (Maps are viewed in
/// the game, in its map editor <c>core.mapeditor</c>.)
/// <para>
/// Arguments (after <c>--</c>): <c>--install=&lt;game folder&gt;</c>.
/// </para>
/// </summary>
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

    public override void _Ready()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            var kv = a.TrimStart('-').Split('=', 2);
            Args[kv[0]] = kv.Length > 1 ? kv[1] : "";
        }
        AddChild(new ModelViewer());
    }
}
