using Godot;
using Sadk.Engine;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering;

/// <summary>
/// The match view's screen as other parts and mods share it: the camera handed over (<see cref="TakeCamera"/>) and the HUD
/// hidden (<see cref="HideHud"/>), each until the returned handle is disposed.
/// </summary>
public sealed partial class MatchView
{
    sealed class HudHiding : IDisposable
    {
        readonly MatchView view;
        public readonly string Reason;
        public IDisposable? Pointer;

        public HudHiding(MatchView view, string reason)
        {
            this.view = view;
            Reason = reason;
        }

        public void Dispose() => view.EndHiding(this);
    }

    readonly List<HudHiding> hidings = new();
    HudHiding? toggleHiding;
    bool hudWasShown = true;
    object? cameraOwner;

    /// <summary>
    /// Who has the camera (<see cref="TakeCamera"/>), or null while the match camera drives it.
    /// </summary>
    [ModApi]
    public object? CameraOwner => cameraOwner;

    /// <summary>
    /// Hands the renderer's camera (<see cref="WorldRenderer.Camera"/>) to <paramref name="owner"/> until the returned handle is
    /// disposed: the match camera (the original's or the free one) steps aside, its process and input stopped and its holds
    /// ended, the camera-style setting waits, and the HUD's jumps (a minimap click, a message, a good button) do nothing. The
    /// owner moves the camera and tells the renderer where it looks (<see cref="WorldRenderer.SetView"/>). Disposing gives the
    /// camera back: its projection as it was taken (field of view, near plane, aspect, offsets), and the match camera on the
    /// ground point the owner left the view at (<see cref="WorldRenderer.Focus"/>, the original's <c>TakeOver</c> as from the
    /// free camera). One owner at a time.
    /// <code><![CDATA[
    /// var camera = match.View.TakeCamera(this);
    /// match.Renderer.Camera.Near = 0.05f;
    /// ...
    /// camera.Dispose();
    /// ]]></code>
    /// </summary>
    /// <param name="owner">who takes it (<see cref="CameraOwner"/>)</param>
    /// <exception cref="InvalidOperationException">another owner has the camera</exception>
    [ModApi]
    public IDisposable TakeCamera(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (cameraOwner is not null) throw new InvalidOperationException($"the match camera is taken by {cameraOwner}");
        cameraOwner = owner;
        Node? controller = (Node?)original ?? orbit;
        var mode = controller?.ProcessMode ?? ProcessModeEnum.Always;
        original?.Park();
        if (controller is not null) controller.ProcessMode = ProcessModeEnum.Disabled;
        var cam = renderer.Camera;
        var (projection, fov, size, near, aspect, h, v) = (cam.Projection, cam.Fov, cam.Size, cam.Near, cam.KeepAspect, cam.HOffset, cam.VOffset);
        return new Undo(() =>
        {
            if (!ReferenceEquals(cameraOwner, owner)) return;
            cameraOwner = null;
            if (closed || !IsInstanceValid(cam)) return;
            (cam.Projection, cam.Fov, cam.Size, cam.Near, cam.KeepAspect, cam.HOffset, cam.VOffset) = (projection, fov, size, near, aspect, h, v);
            if (controller is null || !IsInstanceValid(controller)) return;
            controller.ProcessMode = mode;
            renderer.JumpView();
            if (controller == original) original.TakeOver(renderer.Focus);
            else if (controller == orbit)
            {
                orbit.Focus = renderer.Focus;
                orbit.Apply();
            }
        });
    }

    /// <summary>
    /// The game screen's panels are shown: no hiding stands (<see cref="HideHud"/>).
    /// </summary>
    [ModApi]
    public bool HudShown => hidings.Count == 0;

    /// <summary>
    /// The reasons that hide the HUD now, oldest first (<see cref="HideHud"/>).
    /// </summary>
    [ModApi]
    public IReadOnlyList<string> HudHiddenBy => hidings.Select(h => h.Reason).ToList();

    /// <summary>
    /// The HUD was shown (true) or hidden (false).
    /// </summary>
    [ModApi]
    public event Action<bool>? HudChanged;

    /// <summary>
    /// A dialog the player must answer (the end of the game, the settings panel) showed the HUD again: every hiding ended, its
    /// handle's disposal does nothing. A mod that hid the HUD for a mode of its own leaves that mode here.
    /// </summary>
    [ModApi]
    public event Action? HudRevealed;

    /// <summary>
    /// Hides the HUD for <paramref name="reason"/> until the returned handle is disposed; the HUD is shown while no reason stands.
    /// Hidden, only the world is drawn: the HUD's layer (every panel, the build mode's world pictures, the tooltips), the world's
    /// markers (<see cref="RenderLayers.Overlays"/>: the selection ring, the placement marker, the construction-place icons; the
    /// military flags, borders and decals stay), the pause panel's picture, and the mouse pointer (<see cref="CursorMode"/>,
    /// <see cref="CursorState.Hidden"/>). The game screen's keys that open panels and the clicks on the world do nothing
    /// (<see cref="CurrentMatch.TakesKey"/>); the camera, the pause, the speed, the quick save and load and the HUD toggle keep working. The end
    /// of the game and the settings panel show it again (<see cref="HudRevealed"/>), and the match's end ends every hiding.
    /// <para>
    /// The original has this as the developer switch <c>ui.Hide UI</c>: <c>nUi::Root::Render</c> S 00491660 skips the widget tree
    /// (and draws the open combo box's list); its pointer is not drawn there [known], so it stays. The remake's hiding takes
    /// the pointer as well (the remake's own: for pictures of the world).
    /// </para>
    /// </summary>
    /// <param name="reason">who hides it (<see cref="HudHiddenBy"/>), for example the mod's id</param>
    [ModApi]
    public IDisposable HideHud(string reason)
    {
        var h = new HudHiding(this, reason);
        hidings.Add(h);
        h.Pointer = CursorMode.Request(reason, CursorState.Hidden);
        ApplyHud();
        return h;
    }

    /// <summary>
    /// The HUD toggle (F10, <c>core.game.hud.toggle</c>; <c>hud=false</c> starts hidden): its own hiding on or off. While another
    /// reason hides the HUD, the toggle shows nothing.
    /// </summary>
    internal void ToggleHud()
    {
        if (toggleHiding is { } t) t.Dispose();
        else toggleHiding = (HudHiding)HideHud(CurrentMatch.HudAction);
    }

    /// <summary>
    /// Shows the HUD for a dialog the player must answer: every hiding ends (<see cref="HudRevealed"/>).
    /// </summary>
    internal void RevealHud()
    {
        if (hidings.Count == 0) return;
        foreach (var h in hidings.ToList()) h.Dispose();
        HudRevealed?.Invoke();
    }

    void EndHiding(HudHiding h)
    {
        h.Pointer?.Dispose();
        h.Pointer = null;
        if (ReferenceEquals(toggleHiding, h)) toggleHiding = null;
        if (hidings.Remove(h)) ApplyHud();
    }

    void ApplyHud()
    {
        bool shown = HudShown;
        if (closed || shown == hudWasShown) return;
        hudWasShown = shown;
        if (hudLayer is not null && IsInstanceValid(hudLayer)) hudLayer.Visible = shown;
        if (renderer is not null && IsInstanceValid(renderer.Camera))
            renderer.Camera.CullMask = shown ? renderer.Camera.CullMask | RenderLayers.Overlays : renderer.Camera.CullMask & ~RenderLayers.Overlays;
        match.NoteHud(shown);
        HudChanged?.Invoke(shown);
    }

    /// <summary>
    /// The match closes: every hiding gives its pointer back, the camera's owner loses it.
    /// </summary>
    void EndScreen()
    {
        foreach (var h in hidings.ToList()) h.Dispose();
        match.NoteHud(true);
        cameraOwner = null;
    }
}
