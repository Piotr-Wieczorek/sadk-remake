using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Minimap;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;
using Sadk.Session;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The game screen's frame (<c>nMenu::Game</c>, <c>menuingame.xml</c>; ingame-ui.md §3.4, hud-panels.md): the widgets
/// <c>Game::SetupHud</c> S 005ed700 attaches, built from the original's layout with <see cref="UiBuilder"/>, in its order and
/// under the parents it gives them (read in the disassembly of S 005ed700):
/// <list type="bullet">
/// <item><c>selectionPicBG</c> under the HUD root, <c>selectionPicture</c> under the HUD root (the selected object drawn by
/// <see cref="SelectionPreview"/>, or <c>noSelectionTexture</c> of <c>&lt;selection&gt;</c>, both through the shape's mask),
/// <c>selectionBorder</c>
/// under <c>selectionPicture</c>, and <c>btBack</c>, <c>btForward</c>, <c>btSettings</c>, <c>btStatistics</c> under
/// <c>selectionBorder</c>;</item>
/// <item>the minimap (<see cref="MinimapView"/>) under the HUD root, <c>miniMapBorder</c> under the minimap, and
/// <c>btInfoMap1..3</c>, <c>btSpeed</c>, <c>btOptions</c> under <c>miniMapBorder</c> (<c>btQuests</c> is the border's own
/// child in the layout);</item>
/// <item>the message list (<see cref="MessageListView"/>) under the HUD root.</item>
/// </list>
/// The buttons emit the intents the keys emit: <c>btSettings</c> <c>core.game.settings</c> (L), <c>btStatistics</c>
/// <see cref="StatisticsAction"/>, <c>btInfoMap1</c> <c>core.game.infomap</c> (space), <c>btSpeed</c>
/// <c>core.game.cyclespeed</c> (V); <c>btSpeed</c>'s pictures <c>x2</c> / <c>x3</c> show speed 2 / 3. The buttons whose panels the
/// remake does not have yet (<c>btBack</c>, <c>btForward</c>: cycling the selection; <c>btInfoMap2</c>, <c>btInfoMap3</c>: the
/// overlay categories; <c>btOptions</c>, <c>btQuests</c>, <c>btTutorial</c>) are drawn disabled.
/// <para>
/// Placement: the original's pixels are real pixels and the HUD is groups anchored to the screen's corners (ingame-ui.md
/// §3.1.5); each top-level widget is resolved against the layouts' reference screen and anchored by its deployment's
/// alignment, so it keeps its corner when the window changes size.
/// </para>
/// <para>
/// The original has no build button (the build menu opens on a click on a buildable cell, ingame-ui.md §3.8.10) and no
/// pause button (the key P, §3.3.3); the remake adds none.
/// </para>
/// </summary>
public sealed partial class HudFrame : Control
{
    /// <summary>
    /// The input action and intent of <c>btStatistics</c> (the original's hotkey <c>s</c>; no default key here, since S moves
    /// the camera back in the engine's keys).
    /// </summary>
    public const string StatisticsAction = "core.game.statistics";

    /// <summary>
    /// The masked pictures' shader.
    /// </summary>
    public const string MaskShader = "shaders/ui/masked.gdshader";

    /// <summary>
    /// The layouts' reference screen, against which a top-level widget is resolved before it is anchored.
    /// </summary>
    public static Vector2 Reference => new(1024, 768);

    public static IReadOnlyList<(string Action, InputEvent[] Events)> Actions => new (string, InputEvent[])[]
    {
        (StatisticsAction, Array.Empty<InputEvent>()),
    };

    readonly ISimHost host = null!;
    readonly Dictionary<string, Control> widgets = new(StringComparer.Ordinal);
    TextureRect? noSelection, preview;
    Control? x2, x3;

    public HudFrame() { }

    /// <param name="ui">builds the layout's widgets</param>
    /// <param name="layout">the game screen's layout (<c>menuingame.xml</c>)</param>
    /// <param name="rc">textures and shaders</param>
    /// <param name="intents">where the buttons go</param>
    /// <param name="host">the tick driver (the speed's pictures)</param>
    public HudFrame(UiBuilder ui, XDocument? layout, RenderContext rc, IntentEmitter intents, ISimHost host)
    {
        Name = "HudFrame";
        this.host = host;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        if (layout?.Root is not { } root)
        {
            GD.PrintErr("core.game.hud: menuingame.xml missing; no game screen frame");
            return;
        }
        Root = ui.Templates.Element(root);
        var selection = Root.Child("selection");

        // bottom left: the selection picture with its frame and four buttons
        var picBg = Top(ui, Root.Child("selectionPicBG"), "picture");
        Mask(rc, picBg, Root.Child("selectionPicBG").Child("shape"));
        var picture = Top(ui, Root.Child("selectionPicture"), "picture");
        if (ui.Picture(selection.Attr("noSelectionTexture"), selection.Attr("noSelectionMapping")) is { } none)
        {
            var nothing = new TextureRect
            {
                Name = "noSelection", Texture = none, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = MouseFilterEnum.Ignore,
            };
            nothing.SetAnchorsPreset(LayoutPreset.FullRect);
            picture.AddChild(nothing);
            picture.MoveChild(nothing, 0);
            nothing.Material = MaskedMaterial(rc, Root.Child("selectionPicture").Child("shape"), picture.Size);
            noSelection = nothing;
        }
        // the selected object's picture (Shape::BindTexture S 004a86d0: the whole render texture, through the shape's mask)
        preview = new TextureRect
        {
            Name = "preview", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore, Visible = false,
            Material = MaskedMaterial(rc, Root.Child("selectionPicture").Child("shape"), picture.Size),
        };
        preview.SetAnchorsPreset(LayoutPreset.FullRect);
        picture.AddChild(preview);
        picture.MoveChild(preview, noSelection is null ? 0 : 1);
        var border = Child(ui, Root.Child("selectionBorder"), picture, "picture");
        foreach (var name in new[] { "btBack", "btForward", "btSettings", "btStatistics" }) Child(ui, Root.Child(name), border, "roundingamebutton");
        Press("btSettings", () => intents.Emit(IngameSettingsPanel.SettingsAction));
        Press("btStatistics", () => intents.Emit(StatisticsAction));
        statisticsKey = () => intents.Emit(StatisticsAction);
        Disable("btBack", "btForward", "btTutorial");
    }

    /// <summary>
    /// The layout's root element with its templates (null without a layout).
    /// </summary>
    public UiElement? Root { get; }

    /// <summary>
    /// The minimap, once attached.
    /// </summary>
    public MinimapView? Minimap { get; private set; }

    /// <summary>
    /// The message list, once attached.
    /// </summary>
    public MessageListView? Messages { get; private set; }

    /// <summary>
    /// The statistics panel (<c>btStatistics</c>), once attached.
    /// </summary>
    public StatisticsPanel? Statistics { get; private set; }

    /// <summary>
    /// Attaches the statistics panel (over the frame, centred).
    /// </summary>
    public void AttachStatistics(StatisticsPanel panel)
    {
        Statistics = panel;
        AddChild(panel);
    }

    /// <summary>
    /// A built widget of the frame by its element's name.
    /// </summary>
    public T? Widget<T>(string name) where T : Control => widgets.GetValueOrDefault(name) as T;

    /// <summary>
    /// Attaches the minimap (bottom right) with its border and the border's buttons.
    /// </summary>
    public void AttachMinimap(UiBuilder ui, MinimapView minimap, IntentEmitter intents)
    {
        if (Root is null) return;
        Minimap = minimap;
        AddChild(minimap);
        AnchorTo(minimap, Root.Child("miniMap"), ui);
        var border = Child(ui, Root.Child("miniMapBorder"), minimap, "picture");
        border.MouseFilter = MouseFilterEnum.Ignore;
        foreach (var name in new[] { "btInfoMap1", "btInfoMap2", "btInfoMap3", "btSpeed", "btOptions" }) Child(ui, Root.Child(name), border, "roundingamebutton");
        if (border.FindChild("btQuests", true, false) is Control quests) widgets["btQuests"] = quests;
        Press("btInfoMap1", () => intents.Emit(BuildMode.BuildController.InfoMapAction));
        Press("btSpeed", () => intents.Emit(CurrentMatch.SpeedAction));
        Disable("btInfoMap2", "btInfoMap3", "btOptions", "btQuests");
        if (widgets.GetValueOrDefault("btSpeed") is { } speed)
        {
            x2 = speed.FindChild("x2", true, false) as Control;
            x3 = speed.FindChild("x3", true, false) as Control;
            foreach (var c in new[] { x2, x3 }) if (c is not null) c.MouseFilter = MouseFilterEnum.Ignore;
        }
    }

    /// <summary>
    /// The selection picture's render, once attached.
    /// </summary>
    public SelectionPreview? Preview { get; private set; }

    /// <summary>
    /// Attaches the selection picture's render: <c>selectionPicture</c> shows its picture while it shows an object, else the
    /// layout's <c>noSelectionTexture</c> (<c>UpdatePreviewImage</c> S 00615990; with no such texture the last picture stays).
    /// </summary>
    public void AttachSelectionPreview(SelectionPreview render)
    {
        Preview = render;
        AddChild(render);
        if (preview is null) return;
        preview.Texture = render.GetTexture();
        render.Changed += showing =>
        {
            if (showing) preview.Visible = true;
            else if (noSelection is not null) preview.Visible = false;
        };
    }

    /// <summary>
    /// Attaches the message list (its layout place, top left).
    /// </summary>
    public void AttachMessages(MessageListView messages)
    {
        Messages = messages;
        AddChild(messages);
    }

    Control Top(UiBuilder ui, UiElement e, string kind)
    {
        var c = ui.Build(e, this, Reference, kind);
        AnchorTo(c, e, ui);
        Register(c, e);
        return c;
    }

    Control Child(UiBuilder ui, UiElement e, Control parent, string kind)
    {
        var c = ui.Build(e, parent, parent.Size, kind);
        Register(c, e);
        return c;
    }

    // the widget and the layout widgets under it, by their names
    void Register(Control c, UiElement e)
    {
        widgets[e.Name] = c;
        foreach (var n in c.FindChildren("*", "", true, false).OfType<Control>())
            if (n.HasMeta(UiBuilder.LayoutMeta)) widgets.TryAdd(n.Name, n);
    }

    // a top-level widget keeps its corner: anchored by its deployment's alignment (right/bottom → 1, centre → 0.5)
    static void AnchorTo(Control c, UiElement e, UiBuilder ui)
    {
        var r = e.Rect(Reference, ui.Screen);
        float Edge(string? align, string far) => align == far ? 1f : align == "center" ? 0.5f : 0f;
        float ax = Edge(e.DeploymentAttr("alignx"), "right"), ay = Edge(e.DeploymentAttr("aligny"), "bottom");
        c.AnchorLeft = c.AnchorRight = ax;
        c.AnchorTop = c.AnchorBottom = ay;
        c.OffsetLeft = r.Position.X - ax * Reference.X;
        c.OffsetRight = c.OffsetLeft + r.Size.X;
        c.OffsetTop = r.Position.Y - ay * Reference.Y;
        c.OffsetBottom = c.OffsetTop + r.Size.Y;
    }

    void Press(string name, Action pressed)
    {
        if (widgets.GetValueOrDefault(name) is BaseButton b) b.Pressed += pressed;
        else GD.PrintErr($"core.game.hud: menuingame.xml has no {name}");
    }

    void Disable(params string[] names)
    {
        foreach (var name in names)
            if (widgets.GetValueOrDefault(name) is BaseButton b)
            {
                b.Disabled = true;
                b.SelfModulate = new Color(0.6f, 0.6f, 0.6f);
            }
    }

    static void Mask(RenderContext rc, Control c, UiElement shape)
    {
        if (c.GetNodeOrNull<TextureRect>("Shape") is { } t && shape.Attr("mask") is not null) t.Material = MaskedMaterial(rc, shape, c.Size);
    }

    /// <summary>
    /// The material of a <c>&lt;shape mask maskUV0 maskUV1&gt;</c> (ingame-ui.md §3.1.6) for a picture of <paramref name="size"/>
    /// pixels; null without a mask or when the shader does not load (the picture is then drawn unmasked).
    /// </summary>
    public static ShaderMaterial? MaskedMaterial(RenderContext rc, UiElement shape, Vector2 size)
    {
        if (shape.Attr("mask") is not { } mask) return null;
        try
        {
            var m = new ShaderMaterial { Shader = rc.Assets.Load<Shader>(MaskShader, AssetKinds.Shader) };
            if (rc.Texture("game/gfx/" + mask) is not { } maskTexture) return null;
            m.SetShaderParameter("mask_tex", maskTexture);
            var uv0 = shape.Pair("maskUV0") ?? Vector2.Zero;
            var uv1 = shape.Pair("maskUV1") ?? Vector2.One;
            m.SetShaderParameter("mask_uv", new Vector4(uv0.X, uv0.Y, uv1.X, uv1.Y));
            m.SetShaderParameter("rect_size", size);
            return m;
        }
        catch (AssetLoadException e)
        {
            GD.PrintErr($"core.game.hud: {MaskShader}: {e.Message}; pictures drawn without their masks");
            return null;
        }
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e.IsActionPressed(StatisticsAction))
        {
            GetViewport().SetInputAsHandled();
            statisticsKey?.Invoke();
        }
    }

    Action? statisticsKey;

    public override void _Process(double delta)
    {
        // btSpeed's pictures: x2 at speed 2, x3 at speed 3
        int speed = (int)MathF.Floor(host.Clock.TimeScale);
        if (x2 is not null) x2.Visible = speed == 2;
        if (x3 is not null) x3.Visible = speed == 3;
    }
}

/// <summary>
/// The frame's intents: <c>core.game.statistics {series?}</c> opens or closes the statistics panel (<c>btStatistics</c>; a series
/// 0..7 opens it on that category), <c>core.game.messages.goto {row}</c> clicks a message row as the left button does,
/// <c>core.game.messages.delete {row}</c> as the right button does, <c>core.game.minimap {u, v}</c> clicks the minimap at a point
/// (0..1 of its picture).
/// </summary>
public sealed class HudHandlers
{
    readonly CurrentMatch match;

    public HudHandlers(CurrentMatch match) => this.match = match;

    [Handler("core.game.statistics")]
    void Statistics(SeriesParams p)
    {
        if (match.Hud?.Statistics is not { } s) return;
        if (p.Series >= 0) { s.Choose(p.Series); s.Open(); }
        else s.Toggle();
        GD.Print($"core.game.statistics: {(s.Visible ? $"open, series {s.Category}" : "closed")}");
    }

    [Handler("core.game.messages.goto")]
    void GoTo(RowParams p) => match.Hud?.Messages?.ClickRow(p.Row, left: true);

    [Handler("core.game.messages.delete")]
    void Delete(RowParams p) => match.Hud?.Messages?.ClickRow(p.Row, left: false);

    [Handler("core.game.minimap")]
    void Minimap(PointParams p)
    {
        if (match.Hud?.Minimap is { } m) m.FocusAt(new Vector2(p.U, p.V) * m.Size);
    }
}

/// <summary>
/// A statistics series (−1: toggle without choosing one).
/// </summary>
public sealed record SeriesParams(int Series = -1);

/// <summary>
/// A message row 0..6.
/// </summary>
public sealed record RowParams(int Row = 0);

/// <summary>
/// A point of the minimap, 0..1 across and down.
/// </summary>
public sealed record PointParams(float U = 0.5f, float V = 0.5f);
