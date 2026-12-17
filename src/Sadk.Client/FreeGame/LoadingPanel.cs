using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.FreeGame;

/// <summary>
/// The loading panel (<c>menuLoading.xml</c>, <c>nMenu::LoadingPanel</c>; frontend-screens.md §2.6, §3.9) over the screen while
/// a match's world is built: the backdrop <c>loadingScreen&lt;n&gt;</c> (the root's shape), the bar <c>contBar</c> holding
/// <c>blackBar0</c>, <c>blackBar1</c>, <c>redBar</c> (cut to the progress), <c>goldBar0</c>, <c>goldBar1</c>, <c>lightBar</c> and the
/// <c>glow</c> at the bar's end, the status text <c>progressText</c>, and the tip of the day under <c>tipHeadline</c>. Mappings
/// with a negative width are drawn mirrored.
/// <para>
/// The original renders a frame inside each progress step of its synchronous build (<c>SetProgress</c> S 0062b2e0: the
/// bar is set to the step's fraction, no smoothing); the remake draws a frame whenever the status text of the match's load
/// (<see cref="MatchView.Loading"/>) changes (<see cref="MatchLoadingView"/>), the steps and their weights those of
/// <see cref="LoadStages"/>. After the last step the panel shows <c>!completed</c> at the full bar and fades out over 2.0 s
/// while the match runs (S 005eed00). The tip's key follows the original's formula with the frame time in place of
/// <c>GetTickCount</c>.
/// </para>
/// </summary>
public sealed partial class LoadingPanel : Control
{
    /// <summary>
    /// The panel's layout.
    /// </summary>
    public const string LayoutFile = "game/ui/layout/menuLoading.xml";

    /// <summary>
    /// The fade-out after <c>!completed</c> (S 005eed00).
    /// </summary>
    public const float FadeOutSeconds = 2.0f;

    /// <summary>
    /// The status text the panel shows first (a string of S 0062ab00).
    /// </summary>
    public const string PreparingKey = "!Preparing...";

    /// <summary>
    /// The status text of the finished build (S 005eed00).
    /// </summary>
    public const string CompletedKey = "!completed";

    static readonly string[] BarParts = { "blackBar0", "blackBar1", "redBar", "goldBar0", "goldBar1", "lightBar", "glow" };

    // the tip's generator state (the global S 0088c138, 0 at process start)
    static int tipState;

    Control? red, glow;
    Label? progress;
    float redWidth, glowOffset;

    public LoadingPanel() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the panel's layout (<see cref="LayoutFile"/>)</param>
    /// <param name="screen">the screen's size</param>
    public LoadingPanel(UiBuilder ui, XDocument? layout, Vector2 screen)
    {
        Name = "LoadingPanel";
        MouseFilter = MouseFilterEnum.Stop;
        SetAnchorsPreset(LayoutPreset.FullRect);
        // the backdrop's colour behind everything (SetProgress S 0062b2e0 clears to (0, 0, 0.2509804))
        var clear = new ColorRect { Color = new Color(0f, 0f, 0.2509804f, 1f), MouseFilter = MouseFilterEnum.Ignore };
        clear.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(clear);
        if (layout?.Root is not { } rootXml)
        {
            GD.PrintErr($"core.game: {LayoutFile} missing; the loading panel is a plain colour");
            return;
        }
        var root = ui.Templates.Element(rootXml);
        // loadingScreen<rand() mod count> (LoadFromXml S 0062b4a0)
        int count = Math.Max(1, root.Int("loadingScreenCount", 1));
        var backdrop = root.Attr($"loadingScreen{Random.Shared.Next(count)}") ?? root.Child("shape").Attr("texture");
        var shape = root.Child("shape");
        if (Picture(ui, backdrop, shape.Attr("mapping")) is { } picture)
        {
            var back = new TextureRect
            {
                Texture = picture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            back.SetAnchorsPreset(LayoutPreset.FullRect);
            AddChild(back);
        }
        var area = new Control { Name = "Area", MouseFilter = MouseFilterEnum.Ignore, Size = screen };
        AddChild(area);
        var bar = root.Child("contBar");
        var barRect = bar.Rect(screen, ui.Screen);
        var cont = new Control { Name = "contBar", Position = barRect.Position, Size = barRect.Size, MouseFilter = MouseFilterEnum.Ignore };
        area.AddChild(cont);
        foreach (var name in BarParts)
        {
            var part = root.Child(name);
            if (!part.Exists) continue;
            var r = part.Rect(barRect.Size, ui.Screen);
            var s = part.Child("shape");
            var (texture, flip) = Mirrored(ui, s.Attr("texture"), s.Attr("mapping"));
            var c = new TextureRect
            {
                Name = name, Texture = texture, FlipH = flip, Position = r.Position, Size = r.Size, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
            };
            cont.AddChild(c);
            if (name == "redBar") { red = c; redWidth = r.Size.X; }
            if (name == "glow") glow = c;
        }
        if (red is not null && glow is not null) glowOffset = glow.Position.X - red.Position.X;
        if (glow is not null)
        {
            // the glow's alpha pulse (Show S 0062ab00: 0.8 .. 1.0 over a second)
            var tween = glow.CreateTween().SetLoops();
            tween.TweenProperty(glow, "modulate:a", 0.8f, 0.5);
            tween.TweenProperty(glow, "modulate:a", 1.0f, 0.5);
        }
        var text = root.Child("progressText");
        if (text.Exists)
        {
            var at = new Control { Name = "progressText", Position = text.Rect(barRect.Size, ui.Screen).Position, MouseFilter = MouseFilterEnum.Ignore };
            cont.AddChild(at);
            if (text.Text() is { } t) progress = UiBuilder.Text(at, t, centred: false);
        }
        var head = root.Child("tipHeadline");
        if (head.Exists)
        {
            var hr = head.Rect(screen, ui.Screen);
            var headline = new Control { Name = "tipHeadline", Position = hr.Position, Size = hr.Size, MouseFilter = MouseFilterEnum.Ignore };
            area.AddChild(headline);
            if (head.Text() is { } ht) UiBuilder.Text(headline, ht, centred: false);
            var tip = root.Child("tipText");
            if (tip.Exists && tip.Text() is { } tt)
            {
                var tr = tip.Rect(hr.Size, ui.Screen);
                var tipBox = new Control { Name = "tipText", Position = tr.Position, Size = tr.Size, MouseFilter = MouseFilterEnum.Ignore };
                headline.AddChild(tipBox);
                var label = UiBuilder.Text(tipBox, tt with { Content = TipKey(root.Int("tipOfTheDayCount", 0), (uint)Time.GetTicksMsec()) }, centred: false);
                label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                label.CustomMinimumSize = new Vector2(Math.Min(screen.X - 64, 720), 0);
            }
        }
        // the layout is laid out for the reference screen; it is centred in the real one
        Resized += () => area.Position = ((Size - screen) / 2).Floor();
        SetProgress(PreparingKey, 0f);
    }

    /// <summary>
    /// The tip's key (<c>LoadFromXml</c> S 0062b4a0): <c>r = ((state × 0xC1C64E6D + 0x00BC614E) &gt;&gt; 16) &amp; 0x7fff</c>
    /// (state := r), then <c>"!tip"</c> and two digits of <c>(ticks + r) mod count</c>; empty without tips.
    /// </summary>
    public static string TipKey(int count, uint ticks)
    {
        if (count <= 0) return "";
        int r = (int)((uint)unchecked(tipState * unchecked((int)0xC1C64E6D) + 0x00BC614E) >> 16) & 0x7fff;
        tipState = r;
        return $"!tip{(ticks + (uint)r) % (uint)count:00}";
    }

    /// <summary>
    /// <c>SetProgress</c> S 0062b2e0: the status text (a text key) and the bar (<c>redBar</c> cut to the fraction, the glow at
    /// its end).
    /// </summary>
    public void SetProgress(string status, float fraction)
    {
        fraction = Math.Clamp(fraction, 0f, 1f);
        if (progress is not null) progress.Text = status;
        if (red is not null) red.Size = new Vector2(redWidth * fraction, red.Size.Y);
        if (red is not null && glow is not null) glow.Position = new Vector2(red.Position.X + redWidth * fraction + glowOffset - glow.Size.X / 2, glow.Position.Y);
    }

    /// <summary>
    /// <c>!completed</c> at the full bar, then the fade-out, after which the panel frees itself.
    /// </summary>
    public void Complete()
    {
        SetProgress(CompletedKey, 1f);
        MouseFilter = MouseFilterEnum.Ignore;
        UiFader.Of(this).Out(FadeOutSeconds, done: QueueFree);
    }

    static AtlasTexture? Picture(UiBuilder ui, string? texture, string? mapping) => Mirrored(ui, texture, mapping).Texture;

    // a mapping with a negative width is the region to its left, drawn mirrored (blackBar0, goldBar0)
    static (AtlasTexture? Texture, bool Flip) Mirrored(UiBuilder ui, string? texture, string? mapping)
    {
        var m = UiLayout.Numbers(mapping);
        if (m.Length != 4) return (null, false);
        bool flip = m[2] < 0;
        var fixedMapping = flip ? $"{m[0] + m[2]} {m[1]} {-m[2]} {m[3]}" : mapping;
        return (ui.Picture(texture, fixedMapping), flip);
    }
}

/// <summary>
/// A match entered with <c>loading=true</c>: the loading panel over the screen, drawn alone for one frame, then the match's
/// load (<see cref="MatchView.Loading"/>) a frame at a time: a frame whenever the status text changes, before the work of its
/// stage, and every frame while the world is built on its worker thread; the bar moves by the original's stages
/// (<see cref="LoadStages"/>). After the load the match's view enters the tree under this node and the panel stays over it
/// (the remake's own; the original's load has no work left when its panel goes):
/// <list type="number">
/// <item><see cref="FirstFrames"/> frames are drawn under the panel: the renderer's first picture is built in them, the
/// long frames of a match's start.</item>
/// <item>The garbage of the load is swept (<see cref="Sadk.Presentation.Diagnostics.MemorySweep"/>): the pause is behind
/// the panel instead of in the first minute of play.</item>
/// <item>The panel waits while a layer still makes its part of the first picture in the background
/// (<see cref="MatchView.Preparing"/>), at most <see cref="HoldSeconds"/>, then fades out over the running match.</item>
/// </list>
/// The match runs under the panel meanwhile, as it runs under the fade.
/// <para>
/// A load that throws is ended and handed to <c>failed</c>. When this node leaves the tree before the view entered it (the
/// mode was left, the game quit), the view is closed (the load ended, a world being built waited for) and freed.
/// </para>
/// </summary>
public sealed partial class MatchLoadingView : Node3D
{
    /// <summary>
    /// The frames drawn under the panel after the view entered the tree, before the collection.
    /// </summary>
    public const int FirstFrames = 3;

    /// <summary>
    /// The longest the panel waits for the layers' background work after the load, in real seconds.
    /// </summary>
    public const double HoldSeconds = 10;

    readonly LoadingPanel? panel;
    readonly Action<Exception>? failed;
    int frames, shown;
    long enteredAt;
    bool entered, collected, done;

    public MatchLoadingView() { }

    /// <param name="rc">the match's render context (the layouts and their textures)</param>
    /// <param name="view">the match's view, its load not yet run</param>
    /// <param name="failed">gets the exception of a load that threw</param>
    public MatchLoadingView(RenderContext rc, MatchView view, Action<Exception> failed)
    {
        Name = "MatchLoading";
        View = view;
        this.failed = failed;
        var layer = new CanvasLayer { Name = "Loading", Layer = 100 };
        AddChild(layer);
        var ui = Sadk.Presentation.Ui.UiTheme.Root("Ui");
        layer.AddChild(ui);
        var builder = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        panel = new LoadingPanel(builder, rc.Document(LoadingPanel.LayoutFile), builder.Screen);
        ui.AddChild(panel);
    }

    /// <summary>
    /// The match's view (in the tree once its load has finished).
    /// </summary>
    public MatchView? View { get; }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (View is null || done) return;
        if (entered)
        {
            Settle();
            return;
        }
        // the first frame draws the panel alone
        if (View.Loading.Finished || ++frames < 2) return;
        var load = View.Loading;
        try
        {
            if (load.AdvanceToFrame())
            {
                if (load.Status is { } status && IsInstanceValid(panel)) panel!.SetProgress(status, load.Progress);
                return;
            }
        }
        catch (Exception e)
        {
            GD.PrintErr($"core.game.match: the load failed: {e}");
            failed?.Invoke(e);
            return;
        }
        entered = true;
        enteredAt = System.Diagnostics.Stopwatch.GetTimestamp();
        AddChild(View);
        GD.Print($"core.game.match: loaded in {load.ElapsedMs} ms, {frames - 1} frames");
        if (IsInstanceValid(panel)) panel!.SetProgress(LoadingPanel.CompletedKey, 1f);
    }

    // the view is in the tree: its first frames under the panel, the load's garbage collected, the layers' background work
    // waited for, then the fade
    void Settle()
    {
        if (++shown <= FirstFrames) return;
        if (!collected)
        {
            collected = true;
            Sadk.Presentation.Diagnostics.MemorySweep.Now("the match's load");
            return;
        }
        double held = System.Diagnostics.Stopwatch.GetElapsedTime(enteredAt).TotalSeconds;
        if (IsInstanceValid(View) && View!.Preparing && held < HoldSeconds) return;
        done = true;
        GD.Print($"core.game.match: the loading panel fades {held:0.0} s after the load");
        if (IsInstanceValid(panel)) panel!.Complete();
    }

    public override void _ExitTree()
    {
        if (View is null || entered || !IsInstanceValid(View)) return;
        View.Close();
        View.Free();
    }
}
