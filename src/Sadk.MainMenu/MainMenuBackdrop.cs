using Godot;
using Sadk.Presentation.Lobby;
using Sadk.Presentation.Rendering;

namespace Core.MainMenu;

/// <summary>
/// The 3D village behind the main menu (<c>CLobby::Update</c> draws the world, then the menu on top, while
/// <c>nMenu::System.worldActive</c> is set; lobby-rendering.md §3.9): the lobby's zone 0 as a <see cref="LobbyWorldView"/> seen
/// through the menu camera (<see cref="LobbyMenuCamera"/>, camera mode 5, S 004ff420), no avatars and no characters. The menu
/// makes it once and keeps it while it lives (<see cref="MainMenuView"/> builds it after its first frames so the menu appears
/// at once, <see cref="Build"/>).
/// <para>
/// The preset is kept before the world exists and applied to the camera when it is built; <see cref="Shown"/> hides the world
/// and takes the camera's place in the viewport back (the flag cleared, or the setting off) without freeing it.
/// </para>
/// </summary>
public sealed partial class MainMenuBackdrop : Node3D
{
    LobbyWorldView? world;
    LobbyMenuCamera? camera;
    int preset;
    int details = -1;
    bool shown = true;

    public MainMenuBackdrop() => Name = "MenuBackdrop";

    /// <summary>
    /// Whether the world is built.
    /// </summary>
    public bool Built => world is not null;

    /// <summary>
    /// How long <see cref="Build"/> took, in milliseconds (0 before).
    /// </summary>
    public long BuildMilliseconds { get; private set; }

    /// <summary>
    /// The camera's preset (0..2); a change cuts at once (<c>CLobbyCamera::SetPresetIndex</c> S 004f54b0).
    /// </summary>
    public int Preset
    {
        get => preset;
        set
        {
            preset = value;
            if (camera is not null) camera.Preset = value;
        }
    }

    /// <summary>
    /// Whether the world is drawn: it and its camera are on, or off.
    /// </summary>
    public bool Shown
    {
        get => shown;
        set
        {
            shown = value;
            Visible = value;
            if (camera is not null && IsInsideTree()) camera.Current = value;
        }
    }

    /// <summary>
    /// The option "object details" (0..2; <see cref="LobbyObjectRules.CategoriesAtDetails"/>), applied now or when the world is built.
    /// </summary>
    public int Details
    {
        get => details;
        set
        {
            if (value == details) return;
            details = value;
            world?.SetCategories(LobbyObjectRules.CategoriesAtDetails(value));
        }
    }

    /// <summary>
    /// Builds the world (zone 0, the village; about half a second on the development machine) and its camera.
    /// </summary>
    public void Build(RenderContext rc)
    {
        if (world is not null) return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var w = LobbyWorldView.Load(rc);
        AddChild(w);
        w.SetCategories(LobbyObjectRules.CategoriesAtDetails(Math.Max(details, 0)));
        w.ShowZone(0);
        var c = new LobbyMenuCamera();
        AddChild(c);
        c.Preset = preset;
        world = w;
        camera = c;
        Shown = shown;
        BuildMilliseconds = clock.ElapsedMilliseconds;
        GD.Print($"core.mainmenu: the 3D menu background built in {BuildMilliseconds} ms at frame {Engine.GetFramesDrawn()} ({w.Placed.Count} objects, {w.NodeCount} nodes)");
        foreach (var line in w.Problems) GD.Print($"core.mainmenu: {line}");
    }
}
