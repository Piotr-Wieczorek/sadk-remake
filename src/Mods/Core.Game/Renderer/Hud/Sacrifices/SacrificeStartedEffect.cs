using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud.Sacrifices;

/// <summary>
/// The picture over the whole screen when a sacrifice starts (<c>menuingame.xml &lt;sacrificestartedeffect&gt;</c>: a picture, hidden,
/// docked <c>anchor="center"</c> over the HUD root, shape <c>opferung_frame 0 0 1024 1024</c>; made under the HUD root by
/// <c>Game::SetupHud</c> S 005ed700, loaded by <c>Game::LoadFromXml</c> S 005ecaf0 into <c>Game +0xb0a0</c>).
/// <c>Game::OnSacrificeStarted</c> S 005eae20 plays it when a sacrifice starts whose owner (<c>+0x30</c>) or target (<c>+0x34</c>) is
/// the local player (the callback slot +0xa0, <c>OnSacrificeStartedCallback</c> S 005eb2e0, which first hands the event to the
/// minimap), and unconditionally for the map script's <c>menu.showSacrificeEffect()</c> (S 005d9550): brought to the front, its
/// opacity set to 1, shown, then faded out linearly over 1.1 s (<c>nUi::Object::FadeOut(1.1, smooth false)</c> S 0049fe70, the
/// fade S 004c3c30 / S 004d2220; a fade still running is replaced, from 1 again). The interface runs on wall time, so the fade
/// ignores the game speed and the pause.
/// </summary>
public sealed class SacrificeStartedEffect
{
    /// <summary>
    /// The fade's length (S 005eae6f: 1.1 from S 007ee09c).
    /// </summary>
    public static double FadeSeconds => 1.1;

    readonly Control picture;
    readonly int local;
    Tween? fade;

    /// <param name="picture">the built <c>sacrificestartedeffect</c></param>
    /// <param name="local">the local player</param>
    public SacrificeStartedEffect(Control picture, int local)
    {
        this.picture = picture;
        this.local = local;
        picture.MouseFilter = Control.MouseFilterEnum.Ignore;
        // anchor="center" docks it over its whole parent (ingame-ui.md §3.1.5): the screen, at any size
        picture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    /// <summary>
    /// How often it was played.
    /// </summary>
    public int Plays { get; private set; }

    /// <summary>
    /// Whether a sacrifice start concerns the local player (S 005eae20).
    /// </summary>
    public static bool Concerns(SacrificeState e, int local) =>
        e.State == SacrificeStateKind.Started && (e.Owner == local || e.Target == local);

    /// <summary>
    /// One tick's events: a sacrifice that concerns the local player started, or the map script asked for the effect (a request
    /// for the local player or for all).
    /// </summary>
    public void Apply(ReadOnlySpan<SimEvent> events)
    {
        foreach (var e in events)
        {
            if (e is SacrificeState s && Concerns(s, local)) Play();
            else if (e is ScriptUi { Function: "menu.showSacrificeEffect" } u && (u.Player < 0 || u.Player == local)) Play();
        }
    }

    /// <summary>
    /// Shows the picture at full opacity in front of the HUD and fades it out.
    /// </summary>
    public void Play()
    {
        Plays++;
        fade?.Kill();
        picture.GetParent()?.MoveChild(picture, -1);
        picture.Modulate = Colors.White;
        picture.Visible = true;
        if (!picture.IsInsideTree()) return;
        fade = picture.CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        fade.TweenProperty(picture, "modulate:a", 0f, FadeSeconds);
        fade.Finished += () => picture.Visible = false;
    }
}
