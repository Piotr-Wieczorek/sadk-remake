using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Cinematics;

/// <summary>
/// One page of a cinematic (<c>menu.addCinematicPage(textKey, titleKey, cutscene [, x, y])</c> S 005dd410 →
/// <c>nMenu::Cinematic::AddPage</c> S 005fc110, the four vectors at +0xc2c, +0xc1c, +0xc40, +0xc50).
/// </summary>
/// <param name="TextKey">the spoken text's key: the subtitle (localised, its speaker tags stripped) and the voice-over's name</param>
/// <param name="Caption">the headline as the script gives it (the shipped scripts pass <c>textKey .. "_title"</c>, the speaker's
/// name)</param>
/// <param name="Cutscene">the camera path: a short name (<c>1intro</c> → <c>&lt;map&gt;_1intro.lua</c>) without a cell, a file path with
/// one; empty keeps the running path</param>
/// <param name="Cell">the cell the path is played relative to, <see cref="MapPos.None"/> (−1, −1) for none</param>
[ModApi]
public sealed record CinematicPage(string TextKey, string Caption, string Cutscene, MapPos Cell);

/// <summary>
/// The phases of the cinematic screen (<c>nMenu::Cinematic</c> +0xc08), in the original's numbers.
/// </summary>
public enum CinematicPhase { FadeIn = 0, Playing = 1, RestoreHud = 2, RestoreSpeed = 3, Ending = 4, Closed = 5 }

/// <summary>
/// The parts of the screen a cinematic moves (<see cref="Cinematic"/>), each the original's call it stands for.
/// </summary>
public interface ICinematicView
{
    /// <summary>
    /// The voice-over plays (or waits for its start).
    /// </summary>
    bool VoicePlaying { get; }

    /// <summary>
    /// <c>Menu_PlayVoiceOver(key)</c> S 005db000: <c>voices\&lt;key&gt;.ogg</c> in the language folder.
    /// </summary>
    void PlayVoice(string key);

    /// <summary>
    /// The voice-over stops.
    /// </summary>
    void StopVoice();

    /// <summary>
    /// <c>CutsceneCamera::Play</c> S 0078aeb0 (no cell) or <c>PlayAtOffset</c> S 0078aed0 (the page's cell): the page's camera path.
    /// </summary>
    void PlayCutscene(CinematicPage page);

    /// <summary>
    /// <c>Unk_StopActiveSubAndNotify</c> S 0078a730: a playing path stops and the camera goes back to its standard mode.
    /// </summary>
    void StopCutscene();

    /// <summary>
    /// A page's texts: the caption (textHeadline), the subtitle (textDescription) and the speakers of the two avatar slots.
    /// </summary>
    void ShowTexts(string caption, string text, CinematicSpeaker left, CinematicSpeaker right);

    /// <summary>
    /// <c>PanelCinematic::PreloadSpeaker</c> S 0062d520: a speaker's avatar is loaded before the first page (nothing for
    /// <c>none</c>).
    /// </summary>
    void PreloadSpeaker(string name) { }

    /// <summary>
    /// A part fades in or out over <paramref name="seconds"/> (0: at once): <c>nUi::Object::FadeIn</c> S 0049fea0 /
    /// <c>FadeOut</c> S 0049fe70.
    /// </summary>
    void Fade(CinematicPart part, bool shown, float seconds);

    /// <summary>
    /// Phase 0's end (true) and phase 2's (false): the cinematic music with the other sounds ducked
    /// (<c>System::PlayMusic(1)</c> S 005d9f60, <c>SoundSystem::SetDucking</c> S 0056a0b0), then <c>StopMusic</c> and the ducking off.
    /// </summary>
    void Music(bool cinematic);

    /// <summary>
    /// Phase 0's end (true) and phase 4's (false): the info-map overlay faded out (<c>Game::StartOverlayColorFade(false)</c>
    /// S 005eabd0) and the whole map shown without the fog of war (<c>CLandscape::SetFogOfWarOverlay(0)</c> S 0068a120); false
    /// gives both back.
    /// </summary>
    void Overlays(bool cinematic);

    /// <summary>
    /// The screen closes (<c>nMenu::System::CloseAllDialogs</c> → <c>OnHide</c> S 005faee0).
    /// </summary>
    void Close();

    /// <summary>
    /// The local game speed (<c>UserProfile +0x24</c>): the time scale the ticks run at, read when the screen opens and set by
    /// the ramp (<see cref="Cinematic.Update"/>); local, never a command (<c>SimHost.SetLocalTimeScale</c>). The default reads 1
    /// and sets nothing.
    /// </summary>
    float LocalSpeed { get => 1f; set { } }
}

/// <summary>
/// The parts of the screen that fade.
/// </summary>
public enum CinematicPart { Hud, BlackDesktop, Panel }

/// <summary>
/// A speaker of a page's text (<c>[Name:N]</c> at its start; <c>Cinematic_ParseSpeakerTag</c> S 005faf50): the avatar's name,
/// <see cref="Flag"/> N == 1.
/// </summary>
public readonly record struct CinematicSpeaker(string Name, bool Flag)
{
    public static CinematicSpeaker None => new("", false);
}

/// <summary>
/// The cinematic screen's rules (<c>nMenu::Cinematic</c>, camera-input-cutscenes.md §3.8, lua-runtime.md §3.9) without Godot:
/// its pages, its phases and timers, the advance and the skip. Everything it moves goes through an <see cref="ICinematicView"/>.
/// <list type="number">
/// <item><description><see cref="Show"/> (<c>OnShow</c> S 005fbd30): pages cleared; once the match has run 2 s of simulation time
/// the HUD fades out and the black desktop in over 1 s and the first page comes after 1.5 s, else the HUD goes at once and the
/// first page comes in the next frame.</description></item>
/// <item><description><see cref="Update"/> (<c>Update</c> S 005fb3e0) per frame with the real frame time: the timer runs down; at
/// its end the phase's step: phase 0 starts the music, fades the panel in and the black out (or shows the panel at once) and
/// falls into phase 1; phase 1 shows the next page when no voice-over plays, else begins the end; phase 4 stops the camera and
/// the voice, phase 2 fades the HUD in and the black out, phase 3 closes the screen. While a page shows, a voice-over that still
/// plays after the page's 0.5 s holds the page until it ends; without one a page lasts 0.1 s per character of its
/// text.</description></item>
/// <item><description>Space (<see cref="Advance"/>, <c>OnAdvanceInput</c> S 005fae40) after the page's first 0.5 s shows the next
/// page; Escape (<see cref="Skip"/>, <c>SkipCinematic</c> S 005fb3b0) begins the end (<c>BeginEnding</c> S 005fb040), both only
/// while pages play.</description></item>
/// </list>
/// <para>
/// The local game speed (<see cref="ICinematicView.LocalSpeed"/>, <c>UserProfile +0x24</c>) is kept when the screen opens
/// (<see cref="SavedSpeed"/>) and ramped while the timer runs: over the fade-in from <c>timer · (kept − 1) + 1</c> down to 1 (the
/// timer starts at 1.5 s in a late cinematic, so the ramp starts above the kept speed when that is above 1), set to 1 when the
/// fade-in ends, held through the pages and the end, back over phase 3 as <c>kept − (kept − 1) · timer</c> (1 s), and set to the
/// kept speed when the screen closes (<c>OnHide</c> S 005faee0, after the cinematic's end is sent). The speed a player sets
/// meanwhile holds through the pages and is replaced by the ramp and the close, as in the original.
/// </para>
/// </summary>
[ModApi]
public sealed class Cinematic
{
    readonly ICinematicView view;
    readonly Func<string, string> localise;
    readonly List<CinematicPage> pages = new();
    bool animated;

    /// <param name="view">what the cinematic moves</param>
    /// <param name="localise">a text key to its text (the map's table first: <c>Localization::GetText</c>)</param>
    public Cinematic(ICinematicView view, Func<string, string> localise)
    {
        this.view = view;
        this.localise = localise;
    }

    /// <summary>
    /// The pages, in order.
    /// </summary>
    public IReadOnlyList<CinematicPage> Pages => pages;

    /// <summary>
    /// +0xc18: the next page to show.
    /// </summary>
    public int CurrentPage { get; private set; }

    /// <summary>
    /// +0xc08.
    /// </summary>
    public CinematicPhase Phase { get; private set; } = CinematicPhase.Closed;

    /// <summary>
    /// +0xc0c: the phase's timer in seconds; its step runs once it is below 0.
    /// </summary>
    public float Timer { get; private set; }

    /// <summary>
    /// +0xc10: the page's first 0.5 s, in which Space does nothing and a voice-over does not yet hold the page.
    /// </summary>
    public float MinPageDelay { get; private set; }

    /// <summary>
    /// +0xc14: the local game speed when the screen opened, ramped back to and set again at the close.
    /// </summary>
    public float SavedSpeed { get; private set; } = 1f;

    /// <summary>
    /// The screen is open (from <see cref="Show"/> until it closes).
    /// </summary>
    public bool Open => Phase != CinematicPhase.Closed;

    /// <summary>
    /// <c>OnShow</c> S 005fbd30 (<c>menu.startCinematic</c> S 005dd3c0 attaches the screen): the local speed kept. A screen still
    /// open hides first (<c>CloseAllDialogs</c> → <c>OnHide</c>), which sets its kept speed again.
    /// </summary>
    /// <param name="simulationSeconds">the simulation time the match has run (<c>NLogic::System.nextTickTime</c>)</param>
    public void Show(double simulationSeconds)
    {
        if (Open) view.LocalSpeed = SavedSpeed;
        SavedSpeed = view.LocalSpeed;
        pages.Clear();
        CurrentPage = 0;
        animated = simulationSeconds >= 2.0;
        Phase = CinematicPhase.FadeIn;
        if (animated)
        {
            view.Fade(CinematicPart.Hud, false, 1f);
            view.Fade(CinematicPart.BlackDesktop, true, 1f);
            Timer = 1.5f;
        }
        else
        {
            view.Fade(CinematicPart.Hud, false, 0f);
            Timer = 0f;
        }
    }

    /// <summary>
    /// <c>AddPage</c> S 005fc110.
    /// </summary>
    public void AddPage(CinematicPage page) => pages.Add(page);

    /// <summary>
    /// <c>Update</c> S 005fb3e0 for a frame of <paramref name="dt"/> real seconds (<c>menu.updateCinematic</c> runs it once with
    /// the time that has passed, 0 within a tick).
    /// </summary>
    public void Update(float dt)
    {
        if (!Open) return;
        Timer -= dt;
        if (Timer >= 0f)
        {
            if (Phase == CinematicPhase.FadeIn) view.LocalSpeed = Timer * (SavedSpeed - 1f) + 1f;
            else if (Phase == CinematicPhase.RestoreSpeed) view.LocalSpeed = SavedSpeed - (SavedSpeed - 1f) * Timer;
            else if (Phase == CinematicPhase.Playing && CurrentPage > 0)
            {
                MinPageDelay -= dt;
                if (MinPageDelay < 0f && view.VoicePlaying) Timer = -1f;
            }
            return;
        }
        switch (Phase)
        {
            case CinematicPhase.FadeIn:
                view.Music(true);
                view.LocalSpeed = 1f;
                view.Overlays(true);
                if (animated)
                {
                    Timer = 1f;
                    view.Fade(CinematicPart.Panel, true, 1f);
                    view.Fade(CinematicPart.BlackDesktop, false, 1f);
                }
                else view.Fade(CinematicPart.Panel, true, 0f);
                Phase = CinematicPhase.Playing;
                NextPage();
                break;
            case CinematicPhase.Playing:
                NextPage();
                break;
            case CinematicPhase.Ending:
                view.Overlays(false);
                view.StopVoice();
                view.StopCutscene();
                Timer = 0.5f;
                Phase = CinematicPhase.RestoreHud;
                break;
            case CinematicPhase.RestoreHud:
                view.Fade(CinematicPart.Hud, true, 1f);
                view.Fade(CinematicPart.BlackDesktop, false, 1f);
                view.Music(false);
                Timer = 1f;
                Phase = CinematicPhase.RestoreSpeed;
                break;
            case CinematicPhase.RestoreSpeed:
                Phase = CinematicPhase.Closed;
                view.Close();
                view.LocalSpeed = SavedSpeed;
                break;
        }
    }

    // phase 1's step: the next page once no voice-over plays, else the end
    void NextPage()
    {
        if (view.VoicePlaying) return;
        if (CurrentPage == 0) PreloadSpeakers();
        if (CurrentPage == pages.Count)
        {
            BeginEnding();
            return;
        }
        var page = pages[CurrentPage];
        if (page.Cutscene.Length > 0) view.PlayCutscene(page);
        var text = localise(page.TextKey);
        var left = CinematicSpeaker.None;
        var right = CinematicSpeaker.None;
        if (text.StartsWith('['))
        {
            left = ParseSpeakerTag(ref text);
            right = ParseSpeakerTag(ref text);
        }
        view.ShowTexts(page.Caption, text, left, right);
        view.PlayVoice(page.TextKey);
        CurrentPage++;
        Timer = text.Length * 0.1f;
        MinPageDelay = 0.5f;
    }

    /// <summary>
    /// <c>PreloadSpeakers</c> S 005fb170: every speaker tagged in the pages' texts, each name once, before the first page.
    /// </summary>
    void PreloadSpeakers()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var page in pages)
        {
            var text = localise(page.TextKey);
            if (!text.StartsWith('[')) continue;
            foreach (var s in new[] { ParseSpeakerTag(ref text), ParseSpeakerTag(ref text) })
                if (s.Name.Length > 0 && seen.Add(s.Name)) view.PreloadSpeaker(s.Name);
        }
    }

    /// <summary>
    /// <c>OnAdvanceInput</c> S 005fae40 (Space): after the page's first 0.5 s the voice-over stops and the next page comes.
    /// </summary>
    public void Advance()
    {
        if (Phase != CinematicPhase.Playing || MinPageDelay >= 0f) return;
        Timer = 0f;
        view.StopVoice();
    }

    /// <summary>
    /// <c>SkipCinematic</c> S 005fb3b0 (Escape): the voice-over stops and the end begins.
    /// </summary>
    public void Skip()
    {
        if (Phase != CinematicPhase.Playing) return;
        view.StopVoice();
        BeginEnding();
    }

    /// <summary>
    /// <c>BeginEnding</c> S 005fb040: the speakers cleared, the panel fades out and the black desktop in, phase 4 for 1 s.
    /// </summary>
    void BeginEnding()
    {
        view.ShowTexts("", "", CinematicSpeaker.None, CinematicSpeaker.None);
        view.Fade(CinematicPart.Panel, false, 1f);
        view.Fade(CinematicPart.BlackDesktop, true, 1f);
        Timer = 1f;
        Phase = CinematicPhase.Ending;
    }

    /// <summary>
    /// <c>Cinematic_ParseSpeakerTag</c> S 005faf50: a leading <c>[Name:N]</c> taken off the text, its name and <c>N == 1</c>; none
    /// when the text does not start with a tag. [inferred] a tag without <c>:</c> gives its whole content as the name.
    /// </summary>
    public static CinematicSpeaker ParseSpeakerTag(ref string text)
    {
        if (!text.StartsWith('[')) return CinematicSpeaker.None;
        int end = text.IndexOf(']');
        if (end < 0) return CinematicSpeaker.None;
        var tag = text[1..end];
        text = text[(end + 1)..];
        int colon = tag.LastIndexOf(':');
        return colon < 0 ? new CinematicSpeaker(tag, false) : new CinematicSpeaker(tag[..colon], tag[(colon + 1)..].Trim() == "1");
    }
}
