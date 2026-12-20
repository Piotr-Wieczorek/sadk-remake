using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The tutorial panel's pages and page rules (<c>nMenu::Tutorial</c>, the game screen's +0xb32c) without Godot.
/// <list type="bullet">
/// <item><description><see cref="AddPage"/> (<c>AddPage</c> S 005fac20): the first page becomes the current one; a later page
/// becomes it unless another came within the last second (<see cref="Countdown"/>), so a player reading a page added just
/// before is not moved on by a burst of pages.</description></item>
/// <item><description><see cref="Previous"/> / <see cref="Next"/> (<c>PrevPage</c> S 005f9df0, <c>NextPage</c> S 005f9e40): one
/// page back or on, within the pages; <see cref="ShowsPrevious"/> / <see cref="ShowsNext"/> (<c>UpdateNavButtons</c>
/// S 005f9c80) whether btPrev and btNext are shown.</description></item>
/// </list>
/// </summary>
[ModApi]
public sealed class TutorialPages
{
    readonly List<(string Headline, string Text)> pages = new();

    /// <summary>
    /// The pages (their title and text keys), in order.
    /// </summary>
    public IReadOnlyList<(string Headline, string Text)> Pages => pages;

    /// <summary>
    /// The page shown, −1 before the first.
    /// </summary>
    public int Current { get; private set; } = -1;

    /// <summary>
    /// The seconds since the last page less one (<c>+countdown</c>, −1 at the start): while it is not below 0 a new page does not
    /// become the current one.
    /// </summary>
    public float Countdown { get; private set; } = -1f;

    /// <summary>
    /// <c>AddPage(headline, true, text, true)</c> S 005fac20. Returns whether the page became the current one.
    /// </summary>
    public bool AddPage(string headline, string text)
    {
        pages.Add((headline, text));
        bool moved = false;
        if (Current == -1)
        {
            Current = 0;
            moved = true;
        }
        else if (Countdown < 0f)
        {
            Current = pages.Count - 1;
            moved = true;
        }
        Countdown = 1f;
        return moved;
    }

    /// <summary>
    /// <c>Update</c> S 005f9aa0: the countdown runs with the frame time.
    /// </summary>
    public void Update(float dt) => Countdown -= dt;

    /// <summary>
    /// <c>ShowNewestPage</c> S 005fa100: the last page.
    /// </summary>
    public void ToNewest() => Current = pages.Count - 1;

    /// <summary>
    /// <c>PrevPage</c> S 005f9df0.
    /// </summary>
    public void Previous()
    {
        if (Current > 0) Current--;
    }

    /// <summary>
    /// <c>NextPage</c> S 005f9e40.
    /// </summary>
    public void Next()
    {
        if (Current < pages.Count - 1) Current++;
    }

    /// <summary>
    /// btPrev is shown: a page before the current one.
    /// </summary>
    public bool ShowsPrevious => Current >= 1 && pages.Count > 0;

    /// <summary>
    /// btNext is shown: a page after the current one. [inferred: the decompile names btPrev twice; the strings and the rule say
    /// btNext]
    /// </summary>
    public bool ShowsNext => pages.Count > 1 && Current < pages.Count - 1;
}

/// <summary>
/// The tutorial panel <c>tutorial</c> of <c>menuingame.xml</c> (<c>nMenu::Tutorial</c>, <c>LoadFromXml</c> S 005f9ea0; its pages
/// <see cref="TutorialPages"/>): the page's title (<c>lbHeadline</c>) and text (<c>lbText</c> in the clipping <c>outputRect</c>,
/// scrolled by <c>slider</c> when it is taller), btPrev and btNext. A map script's <c>menu.addTutorialPage(key)</c> S 005daa30 adds
/// the page <c>key</c> / <c>key_desc</c> (both text keys) and, when the panel is hidden, shows it on the newest page
/// (<c>ShowNewestPage</c> S 005fa100: faded in over 0.2 s, the chat's input closed, the button btTutorial shown). btTutorial
/// (and its hotkey <c>t</c>, <see cref="Action"/>) fades the panel out when it is shown, else shows the newest page; a right
/// click on the panel fades it out (S 005f9720). A page added while the panel is shown and another came within the second
/// pulses btNext (<c>nUi_AttachScaleAnimation</c> 2 → 1 over 0.2 s). The pages are not saved; the map script adds them again
/// after a load (<c>tutorial_onLoaded</c>).
/// </summary>
[ModApi]
public sealed partial class TutorialPanel : Control
{
    /// <summary>
    /// The input action of btTutorial's hotkey (the original's <c>t</c>).
    /// </summary>
    public const string Action = "core.game.tutorial";

    /// <summary>
    /// The panel's fades (0.2 s, the constant 0x3e4ccccd).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    /// <summary>
    /// The actions with their default keys.
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> Actions => new (string, InputEvent[])[]
    {
        (Action, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.T } }),
    };

    readonly Control panel = null!;
    readonly Label? headline, text;
    readonly Control? output, textNode;
    readonly UiSliderEx? slider;
    readonly BaseButton? previous, next;
    readonly Func<Control?> button = null!;
    readonly Action closeChat = null!;

    /// <summary>
    /// The pages.
    /// </summary>
    public TutorialPages Pages { get; } = new();

    public TutorialPanel() { }

    /// <param name="panel">the built <c>tutorial</c> with its members</param>
    /// <param name="button">btTutorial, once built</param>
    /// <param name="closeChat">closes the chat's input when the chat is shown (<c>Game::CloseChatInput</c> S 005eaed0)</param>
    public TutorialPanel(Control panel, Func<Control?> button, Action closeChat)
    {
        Name = "tutorialPages";
        this.panel = panel;
        this.button = button;
        this.closeChat = closeChat;
        MouseFilter = MouseFilterEnum.Ignore;
        panel.AddChild(this);
        panel.MouseFilter = MouseFilterEnum.Stop;
        headline = (panel.FindChild("lbHeadline", true, false) as UiNode)?.Label;
        output = panel.FindChild("outputRect", true, false) as Control;
        textNode = panel.FindChild("lbText", true, false) as Control;
        text = (textNode as UiNode)?.Label;
        if (output is not null) output.ClipContents = true;
        slider = panel.FindChild("slider", true, false) as UiSliderEx;
        // LoadFromXml: the slider's range 10
        slider?.State.SetCount(10);
        previous = panel.FindChild("btPrev", true, false) as BaseButton;
        next = panel.FindChild("btNext", true, false) as BaseButton;
        if (previous is not null) previous.Pressed += () => { Pages.Previous(); ShowPage(); };
        if (next is not null) next.Pressed += () => { Pages.Next(); ShowPage(); };
        // S 005f9720: a right click on the panel fades it out
        panel.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) return;
            panel.AcceptEvent();
            Hide();
        };
        ShowPage();
    }

    /// <summary>
    /// The panel is shown (<c>IsVisible</c>, the virtual query at +0x2c; also while it fades out [inferred]).
    /// </summary>
    public bool Shown => panel.Visible;

    /// <summary>
    /// <c>menu.addTutorialPage(key)</c> S 005daa30: the page <c>key</c> / <c>key_desc</c>, then the newest page shown when the panel
    /// is hidden.
    /// </summary>
    public void AddPage(string key)
    {
        GD.Print($"core.game: tutorial page {key}");
        bool pulse = Shown && Pages.Countdown >= 0f;
        Pages.AddPage(key, key + "_desc");
        ShowPage();
        if (pulse && next is not null)
        {
            next.PivotOffset = next.Size / 2;
            next.Scale = new Vector2(2, 2);
            var t = next.CreateTween();
            t.TweenProperty(next, "scale", Vector2.One, FadeSeconds);
        }
        if (!Shown) ShowNewest();
    }

    /// <summary>
    /// <c>ShowNewestPage</c> S 005fa100.
    /// </summary>
    public void ShowNewest()
    {
        UiFader.Of(panel).In(FadeSeconds);
        closeChat();
        Pages.ToNewest();
        ShowPage();
        // Game::SetTutorialButtonVisible S 005ec650
        if (button() is { } b) b.Visible = true;
    }

    /// <summary>
    /// Faded out over 0.2 s.
    /// </summary>
    public new void Hide() => UiFader.Of(panel).Out(FadeSeconds);

    /// <summary>
    /// btTutorial (<c>Game::OnButtonClick</c> S 005eb850): faded out when shown, else the newest page.
    /// </summary>
    public void Toggle()
    {
        if (Shown) Hide();
        else ShowNewest();
    }

    // ShowPage S 005f97d0 and UpdateNavButtons S 005f9c80
    void ShowPage()
    {
        bool valid = Pages.Current >= 0 && Pages.Current < Pages.Pages.Count;
        if (headline is not null)
        {
            headline.Text = valid ? Locale.FetchMap(Pages.Pages[Pages.Current].Headline) : "";
            headline.Visible = valid;
        }
        if (text is not null)
        {
            text.Text = valid ? Locale.FetchMap(Pages.Pages[Pages.Current].Text) : "";
            text.Visible = valid;
        }
        if (textNode is not null) textNode.Position = new Vector2(textNode.Position.X, 0);
        slider?.State.SetValue(0, false);
        if (slider is not null) slider.Visible = valid && Overflow() > 0f;
        if (previous is not null) previous.Visible = Pages.ShowsPrevious;
        if (next is not null) next.Visible = Pages.ShowsNext;
    }

    // the text's height + 5 over the output's height
    float Overflow()
    {
        if (text is null || output is null) return 0f;
        float height = text.GetLineCount() * text.GetLineHeight() + 5f;
        return height - output.Size.Y;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        // Update S 005f9aa0: the countdown; the text scrolled by the slider (0 .. 9 over the overflow)
        Pages.Update((float)delta);
        if (textNode is null || slider is null) return;
        float overflow = Overflow();
        if (overflow > 0f) textNode.Position = new Vector2(textNode.Position.X, -(slider.State.Value / 9f) * overflow);
    }
}

/// <summary>
/// <c>tutorial</c> under the HUD root (<see cref="TutorialPanel"/>), hidden at the start; it takes the map script's tutorial pages
/// from the match's records.
/// </summary>
public sealed class TutorialWidget : IHudWidget, ITutorialHud
{
    public const string ElementName = "tutorial";

    /// <summary>
    /// The button that shows and hides the panel.
    /// </summary>
    public const string ButtonName = "btTutorial";

    HudFrame? frame;
    int local;

    /// <summary>
    /// The panel.
    /// </summary>
    public TutorialPanel? Panel { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        frame = hud.Frame;
        local = hud.Match.Local;
        var panel = hud.Top("picture");
        panel.Visible = false;
        var f = hud.Frame;
        Panel = new TutorialPanel(panel, () => f.Built<Control>(ButtonName), () =>
        {
            if (f.Chat is { Visible: true } chat) chat.CloseInput();
        });
        // the chat does not open on Enter while the panel is shown (Game::OnKeyDown S 005ec340)
        if (f.Need<IChatHud>(ElementName)?.Panel is { } c) c.TutorialShown = () => Panel?.Shown == true;
        hud.Offer<ITutorialHud>(this);
    }

    public void Note(SimEvent e, int tick)
    {
        if (e is ScriptUi { Function: "menu.addTutorialPage" } u && (u.Player < 0 || u.Player == local) && u.Text(0) is { Length: > 0 } key)
            Panel?.AddPage(key);
    }

    public bool Key(InputEvent e)
    {
        if (frame is null || Panel is null || !e.IsActionPressed(TutorialPanel.Action)
            || frame.Built<BaseButton>(ButtonName) is not { Disabled: false } b || !b.IsVisibleInTree()) return false;
        frame.HotkeyClick(ButtonName);
        Panel.Toggle();
        return true;
    }
}

/// <summary>
/// <c>selectionPicture/btTutorial</c>: hidden until the first tutorial page (<c>Game::SetTutorialButtonVisible</c> S 005ec650);
/// a click shows or hides the tutorial panel (<see cref="TutorialPanel.Toggle"/>).
/// </summary>
public sealed class TutorialButtonWidget : IHudWidget
{
    public void Build(HudWidgetContext hud)
    {
        var f = hud.Frame;
        hud.Press(() => f.Need<ITutorialHud>(TutorialWidget.ButtonName)?.Panel?.Toggle());
        hud.KeyAction(TutorialPanel.Action);
        // [inferred] over the selection's ring (selectionBorder, a later child of selectionPicture), where the original shows it
        hud.Built?.MoveToFront();
    }
}
