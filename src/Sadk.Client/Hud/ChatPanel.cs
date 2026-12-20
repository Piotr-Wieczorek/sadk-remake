using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;
using Sadk.Session;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The in-match chat (<c>nUi::ChatSystem</c>, made in code at <c>Game +0xcc88</c>, ctor S 004ade70, <c>Create</c> S 004aca00,
/// configured by <c>menuingame.xml</c> <c>chat</c> over the template <c>LobbyChat</c>, <c>LoadFromXml</c> S 004ad150; ingame-ui.md
/// §8, camera-input-cutscenes.md §3.12), built from its layout element by element:
/// <list type="bullet">
/// <item><description>the frame: the element's <c>shape</c> (<c>ui_ingame4</c>, nine-slice), clipped to the panel
/// (<c>clipping</c>); it takes no hover (<c>canReceiveFocus="false"</c>), so clicks and the wheel over it reach the game (the
/// wheel zooms, <c>Game::OnMouseWheel</c> S 005eb140); its height is <c>MaxHeight</c>, or <c>MinHeight</c> while minimised
/// (<c>Deployment::SetHeight</c>, the bottom edge kept);</description></item>
/// <item><description><c>ChatOutput</c>: the active channel's log (<see cref="ChatLog"/>) in <c>small_no_alias_white</c>
/// (loaded by name in <c>Create</c>), left at the output's x, newest line at the bottom (<see cref="ChatRules.Placement(int, int, int, int, int, int)"/>,
/// <c>ChatLog::Draw</c> S 004ac430), each line in its colour times the panel's opacity; the output reaches from its y down to
/// 2 pixels above the input field (<c>UpdateLayout</c> S 004acdd0), lines wrap at its width; 1024 lines are kept;</description></item>
/// <item><description><c>ChatInput</c>: an edit field (<see cref="UiEdit"/>, <c>EditEx</c>: <c>maxLength</c> 255, <c>clearonesc</c>):
/// the keys typed into it reach no hotkey (the focused field takes them); Esc releases it and empties it, the panel staying
/// as it is; a click into it while the panel is shown focuses it;</description></item>
/// <item><description><c>ChatScrollbar</c>: an index slider (<see cref="UiSliderEx"/>) over the log's lines, hidden while
/// minimised; the wheel over it scrolls; <c>ChatSystem::Update</c> S 004ae670 syncs it with the log every frame;</description></item>
/// <item><description><c>ChatMinimize</c> / <c>ChatMaximize</c>: the one shown that the state does not have; a click switches it;</description></item>
/// <item><description>the channel tabs: one <c>ChatButton</c> per channel (<c>AddChannel</c> S 004ae450), the active one in the
/// look of <c>ChatButtonActive</c>, laid out from the template button's place to the right, one pixel apart (<c>UpdateLayout</c>);
/// the match has one channel, <c>Chat</c> (<c>Game::SetupHud</c> S 005ed700).</description></item>
/// </list>
/// Opening and sending are the game screen's (<c>nMenu::Game::OnKeyDown</c> S 005ec340): Enter with the field not focused
/// shows the panel opaque and focuses the field with an empty line; Enter with it focused tests the typed cheats (offline
/// only, <see cref="TypedCommands"/>), sends the line (to the team while Shift is held, else to all) through the session's chat
/// (<see cref="IChatTransport"/>) and closes the field (<c>CloseChatInput</c> S 005eaed0: emptied, focus released, the panel
/// fading out). A received line (<c>Game::OnChatToAll</c> S 005ef320, <c>OnChatToAllied</c> S 005ef530) is added white as
/// <c>name (!ALL): text</c> or <c>name (!TEAM): text</c> and shows the panel opaque, fading out unless the field is focused.
/// The fade (<c>Object::FadeOut</c> S 0049fe70, <c>nUi_FadeOutObject</c> S 004c3c30) takes the menu's <c>chatFadeOutTime</c>
/// (15 s), linear, from the current opacity to 0, then hides the panel; while the field is focused a running fade is cut
/// (<c>ShowOpaque</c> S 004abf70). At the start the panel is shown with the line <c>!START</c> and no fade.
/// <para>
/// While the tutorial panel is shown (<see cref="TutorialShown"/>) Enter does not open the field (S 005ec340: the tutorial's
/// <c>IsVisible</c> is asked first).
/// [TODO] S 004ae670: a click on a line with a sender tag notifies the line-click listeners (the lobby's, none in a match).
/// [inferred]: the template tab button (<c>ChatSystem +0x2dd8</c>, made with an empty text) lies under the first tab at the
/// same place and is not built here.
/// </para>
/// </summary>
public sealed partial class ChatPanel : Control, IUiWidget
{
    /// <summary>
    /// The widget kind of the HUD's <c>chat</c> element (the remake's own name: <c>Game::SetupHud</c> builds the chat by its
    /// class, not from a <c>controltype</c>).
    /// </summary>
    public const string Kind = "chat";

    /// <summary>
    /// The layout's attribute of the fade's length (<c>menuingame.xml</c> root, <c>Game +0xb098</c>, read by
    /// <c>Game::LoadFromXml</c> S 005ecaf0). <c>chatFadeInTime</c> (+0xb09c) is read too and used nowhere.
    /// </summary>
    public const string FadeOutAttribute = "chatFadeOutTime";

    sealed class Channel(int id, string name, ChatLog log)
    {
        public int Id { get; } = id;
        public string Name { get; } = name;
        public ChatLog Log { get; } = log;
        public bool Enabled { get; set; } = true;
        public UiButton? Tab { get; set; }
        public bool TabActive { get; set; }
    }

    readonly List<Channel> channels = new();
    readonly List<Label> rows = new();
    UiBuilder ui = null!;
    UiElement element = null!;
    UiElement? tabTemplate, tabActiveTemplate;
    Control output = null!;
    Label probe = null!;
    IChatTransport? transport;
    Func<bool> offline = () => true;
    int activeChannel = -1, outputX, outputY, outputWidth = 238, outputHeight = 15, lineSpacing = 2;
    float minHeight = 72f, maxHeight = 212f, fadeOutTime = 15f;
    bool minimized, sliderMoved;

    /// <summary>
    /// The edit field (<c>ChatInput</c>).
    /// </summary>
    public UiEdit? Input { get; private set; }

    /// <summary>
    /// The scroll bar (<c>ChatScrollbar</c>).
    /// </summary>
    public UiSliderEx? Scrollbar { get; private set; }

    /// <summary>
    /// The buttons <c>ChatMinimize</c> and <c>ChatMaximize</c>.
    /// </summary>
    public UiButton? Minimize { get; private set; }

    /// <inheritdoc cref="Minimize"/>
    public UiButton? Maximize { get; private set; }

    /// <summary>
    /// The tutorial panel is shown (<see cref="TutorialPanel.Shown"/>): Enter then does not open the field.
    /// </summary>
    public Func<bool> TutorialShown { get; set; } = () => false;

    /// <summary>
    /// The typed commands, given each line before it is sent, offline only (<see cref="TypedCommands"/>; null: none).
    /// </summary>
    public Action<string>? TypedLine { get; set; }

    /// <summary>
    /// The panel is minimised (<c>+0x3344</c>).
    /// </summary>
    public bool Minimized => minimized;

    /// <summary>
    /// The field has the keyboard (<c>IsInputFocused</c> S 004abdf0).
    /// </summary>
    public bool InputFocused => Input is { } i && i.HasFocus();

    /// <summary>
    /// A fade-out runs.
    /// </summary>
    public bool Fading => UiFader.Of(this).Fading;

    /// <summary>
    /// The active channel's log, or null.
    /// </summary>
    public ChatLog? ActiveLog => channels.FirstOrDefault(c => c.Id == activeChannel)?.Log;

    /// <summary>
    /// The channel ids, in their order.
    /// </summary>
    public IEnumerable<int> Channels => channels.Select(c => c.Id);

    /// <summary>
    /// The output's height now (from its y to 2 pixels above the field).
    /// </summary>
    public int OutputHeight => outputHeight;

    /// <summary>
    /// The lines drawn now, top to bottom.
    /// </summary>
    public IEnumerable<string> ShownLines => rows.Where(r => r.Visible).OrderBy(r => r.Position.Y).Select(r => r.Text);

    public void Setup(UiBuilder builder, UiElement e)
    {
        ui = builder;
        element = e;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = e.Bool("clipping", false);
        builder.Shape(this, e.Child("shape"), e);
        // LoadFromXml S 004ad150: MinHeight 72 and MaxHeight 212 when the layout gives none; ChatOutput x 0, y 0, width 238,
        // height 15, lineSpacing 2
        minHeight = e.Float("MinHeight", 72f);
        maxHeight = e.Float("MaxHeight", 212f);
        var o = e.Child("ChatOutput");
        outputX = o.Int("x", 0);
        outputY = o.Int("y", 0);
        outputWidth = o.Int("width", 238);
        outputHeight = o.Int("height", 15);
        lineSpacing = o.Int("lineSpacing", 2);
        output = new Control { Name = "ChatOutput", MouseFilter = MouseFilterEnum.Ignore };
        output.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(output);
        // the log's font, loaded by name in Create S 004aca00
        probe = new Label { Name = "FontProbe", Visible = false, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        UiFonts.StyleLayout(probe, "small_no_alias_white");
        AddChild(probe);
        // the children Create makes, in its order, loaded by LoadFromXml from their members
        if (e.Child("ChatInput") is { Exists: true } inputElement)
        {
            Input = (UiEdit)builder.Build(inputElement, this, Size, "editex");
        }
        if (e.Child("ChatScrollbar") is { Exists: true } sliderElement)
        {
            Scrollbar = (UiSliderEx)builder.Build(sliderElement, this, Size, "sliderex");
            Scrollbar.State.ValueChanged += _ => sliderMoved = true;
        }
        if (e.Child("ChatMinimize") is { Exists: true } min)
        {
            Minimize = (UiButton)builder.Build(min, this, Size, "picturebutton");
            Minimize.Pressed += () => minimized = true;
        }
        if (e.Child("ChatMaximize") is { Exists: true } max)
        {
            Maximize = (UiButton)builder.Build(max, this, Size, "picturebutton");
            Maximize.Pressed += () => minimized = false;
        }
        // the tab template: the member ChatButton over the template ChatButton; the active look is the template ChatButtonActive
        // applied by name (ApplyTemplate in UpdateLayout)
        tabTemplate = e.Child("ChatButton") is { Exists: true } tab ? tab : null;
        tabActiveTemplate = builder.Templates.Template("ChatButtonActive");
        UpdateLayout();
    }

    /// <summary>
    /// Connects the panel to the session's chat and the game screen: the match's channel (<c>AddChannel(1, "Chat")</c>,
    /// active), the start line (<c>Game::OnEnter</c> S 005eed00) and the fade's length from the layout's root.
    /// </summary>
    /// <param name="chat">the session's chat</param>
    /// <param name="isOffline">the session is offline (the cheats' gate, <c>NComm_Manager_IsRole0</c> S 004083d0)</param>
    /// <param name="fadeSeconds">the root's <c>chatFadeOutTime</c>, or null (the game screen's default 15 s, ctor S 005eea33)</param>
    public void Bind(IChatTransport chat, Func<bool> isOffline, float? fadeSeconds)
    {
        transport = chat;
        offline = isOffline;
        if (fadeSeconds is { } f) fadeOutTime = f;
        chat.Received += OnReceived;
        AddChannel(ChatRules.MatchChannel, ChatRules.MatchChannelName);
        SetActiveChannel(ChatRules.MatchChannel);
        AddText(ChatRules.ActiveChannel, 0, Locale.Fetch(ChatRules.StartKey), Colors.White);
    }

    public override void _ExitTree()
    {
        if (transport is not null) transport.Received -= OnReceived;
        transport = null;
    }

    /// <summary>
    /// <c>AddChannel</c> S 004ae450: a channel with its log and its tab (the template <c>ChatButton</c>, labelled
    /// <paramref name="name"/>); false when the id is taken. The first channel becomes the active one.
    /// </summary>
    public bool AddChannel(int id, string name)
    {
        if (channels.Any(c => c.Id == id)) return false;
        var channel = new Channel(id, name, new ChatLog());
        channels.Add(channel);
        if (activeChannel == -1) activeChannel = id;
        UpdateLayout();
        return true;
    }

    /// <summary>
    /// <c>SetActiveChannel</c> S 004ac290.
    /// </summary>
    public void SetActiveChannel(int id)
    {
        if (channels.Any(c => c.Id == id)) activeChannel = id;
        UpdateLayout();
    }

    /// <summary>
    /// <c>ChatSystem::AddText</c> S 004ae200: channel 0 adds nothing; −1 every channel's log; −2 or the active id the active log;
    /// another id that channel's. Lines are wrapped to the output's width in the log's font.
    /// </summary>
    public void AddText(int channel, int sender, string text, Color colour)
    {
        if (channel == 0) return;
        foreach (var c in channels)
            if (channel == ChatRules.AllChannels || (channel == ChatRules.ActiveChannel ? c.Id == activeChannel : c.Id == channel))
                c.Log.AddText(sender, text, colour, Advance, outputWidth, ChatRules.MaxLines);
        DrawLog();
    }

    int Advance(char c)
    {
        var font = probe.GetThemeFont(FontName);
        int size = probe.GetThemeFontSize(FontSizeName);
        return font is null ? 0 : (int)MathF.Round(font.GetCharSize(c, size).X);
    }

    int LineHeight()
    {
        var font = probe.GetThemeFont(FontName);
        return font is null ? 0 : (int)MathF.Round(font.GetHeight(probe.GetThemeFontSize(FontSizeName)));
    }

    // the theme items' names as Godot's StringName, made once: a string passed where Godot takes a StringName makes a new one
    // (a tracked object with a finalizer) per call, and the log asks for its line height every frame
    static readonly StringName FontName = "font", FontSizeName = "font_size";

    /// <summary>
    /// Enter on the game screen (<c>Game::OnKeyDown</c> S 005ec340): with the field focused the line is sent, else the field
    /// opens. Returns true (the key is taken).
    /// </summary>
    public bool Enter(bool shift)
    {
        if (Input is null) return false;
        if (!InputFocused && TutorialShown()) return false;
        if (InputFocused)
        {
            Send(shift ? ChatScope.Team : ChatScope.All);
            return true;
        }
        ShowOpaque();
        // SetInputText("", true) S 004abf20: emptied, the caret at the end, focused
        Input.SetText("");
        Input.GrabFocus();
        return true;
    }

    void Send(ChatScope scope)
    {
        string text = Input?.Text ?? "";
        // the typed commands first, in the offline role only; the line is sent in any case
        if (offline()) TypedLine?.Invoke(text);
        transport?.Send(scope, text);
        CloseInput();
    }

    /// <summary>
    /// <c>CloseChatInput</c> S 005eaed0: <c>ClearInput(true)</c> (emptied, the focus released), then the fade-out.
    /// </summary>
    public void CloseInput()
    {
        if (Input is not null)
        {
            Input.SetText("");
            if (Input.HasFocus()) Input.ReleaseFocus();
        }
        FadeOut(fadeOutTime);
    }

    void OnReceived(ChatMessage m)
    {
        // OnChatToAll S 005ef320 / OnChatToAllied S 005ef530: white, the sender's player index as the tag, the active log
        AddText(ChatRules.ActiveChannel, m.Sender, ChatRules.Format(m.SenderName, Locale.Fetch(ChatRules.ScopeKey(m.Scope)), m.Text), Colors.White);
        ShowOpaque();
        if (!InputFocused) FadeOut(fadeOutTime);
    }

    /// <summary>
    /// <c>ShowOpaque</c> S 004abf70: a running fade stopped, the panel opaque and shown.
    /// </summary>
    public void ShowOpaque()
    {
        UiFader.Of(this).Snap(shown: true);
    }

    /// <summary>
    /// <c>Object::FadeOut(seconds, false)</c> S 0049fe70: nothing while hidden; else a linear fade of the panel and its children
    /// from the current opacity to 0 over the seconds, after which the panel is hidden with its opacity back at 1
    /// (<c>AlphaFade::Stop</c> S 004d22c0).
    /// </summary>
    public void FadeOut(float seconds)
    {
        UiFader.Of(this).Out(seconds, done: () => Modulate = Colors.White);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true } k && k.Keycode is Key.Enter or Key.KpEnter && transport is not null && Enter(k.ShiftPressed))
            GetViewport().SetInputAsHandled();
    }

    /// <summary>
    /// <c>ChatSystem::Update</c> S 004ae670, per frame.
    /// </summary>
    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (element is null) return;
        SetHeight(minimized ? minHeight : maxHeight);
        if (InputFocused && Fading) ShowOpaque();
        UpdateLayout();
        if (Maximize is not null) Maximize.Visible = minimized;
        if (Minimize is not null) Minimize.Visible = !minimized;
        SyncScrollbar();
        DrawLog();
    }

    void SyncScrollbar()
    {
        if (ActiveLog is not { } log || Scrollbar is null) return;
        var state = Scrollbar.State;
        if (sliderMoved || state.Pressed) log.ScrollTo(state.Value);
        else
        {
            var (count, value) = log.SliderPosition();
            state.SetCount(count);
            state.SetValue(value, notify: false);
        }
        sliderMoved = false;
    }

    // Deployment::SetHeight: the panel's height, its bottom edge kept (aligned at the bottom), its members placed again
    void SetHeight(float height)
    {
        if (Mathf.IsEqualApprox(Size.Y, height)) return;
        float bottom = OffsetBottom;
        OffsetTop = bottom - height;
        OffsetBottom = bottom;
        if (!Mathf.IsEqualApprox(Size.Y, height)) Size = new Vector2(Size.X, height);
        Place(Input, element.Child("ChatInput"));
        Place(Scrollbar, element.Child("ChatScrollbar"));
        Place(Minimize, element.Child("ChatMinimize"));
        Place(Maximize, element.Child("ChatMaximize"));
    }

    void Place(Control? c, UiElement e)
    {
        if (c is null || !e.Exists) return;
        var r = e.Rect(Size, ui.Screen);
        c.Position = r.Position;
    }

    /// <summary>
    /// <c>UpdateLayout</c> S 004acdd0: the tabs from the template button's place to the right (a disabled channel's tab hidden,
    /// the active channel's in the look of <c>ChatButtonActive</c>), the scroll bar shown unless minimised, the output's height
    /// from its y to 2 pixels above the field.
    /// </summary>
    void UpdateLayout()
    {
        if (element is null) return;
        if (tabTemplate is { } template)
        {
            var start = template.Rect(Size, ui.Screen).Position;
            float x = start.X;
            foreach (var c in channels)
            {
                bool active = c.Id == activeChannel;
                if (c.Tab is null || c.TabActive != active) MakeTab(c, active);
                if (c.Tab is not { } tab) continue;
                tab.Visible = c.Enabled;
                if (!c.Enabled) continue;
                tab.Position = new Vector2(x, start.Y);
                x += tab.Size.X + 1f;
            }
        }
        if (Scrollbar is not null) Scrollbar.Visible = !minimized;
        if (Input is not null) outputHeight = (int)Input.Position.Y - ChatRules.OutputGap - outputY;
    }

    void MakeTab(Channel c, bool active)
    {
        c.Tab?.QueueFree();
        var look = active && tabActiveTemplate is { } a ? a : tabTemplate!;
        var tab = (UiButton)ui.Build(look, this, Size, "picturebutton");
        tab.Name = "ChatButton" + c.Id;
        if (tab.Label is { } label) label.Text = c.Name;
        int id = c.Id;
        tab.Pressed += () => SetActiveChannel(id);
        c.Tab = tab;
        c.TabActive = active;
    }

    // the lines DrawLog places, kept between frames
    readonly List<(int Index, int Top)> shown = new();

    void DrawLog()
    {
        var log = ActiveLog;
        shown.Clear();
        if (log is not null)
            ChatRules.Placement(shown, log.Lines.Count, log.ScrolledBack ? log.ScrollBack : 0, outputY, outputHeight, LineHeight(), lineSpacing);
        while (rows.Count < shown.Count)
        {
            var row = new Label { Name = "Line" + rows.Count, MouseFilter = MouseFilterEnum.Ignore, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
            UiFonts.StyleLayout(row, "small_no_alias_white");
            output.AddChild(row);
            rows.Add(row);
        }
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (i >= shown.Count || log is null)
            {
                row.Visible = false;
                continue;
            }
            var line = log.Lines[shown[i].Index];
            row.Text = line.Text;
            row.SelfModulate = line.Colour;
            row.Position = new Vector2(outputX, shown[i].Top);
            row.Visible = true;
        }
    }
}
