using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// A sacrifice button (<c>nMenu::SacrificeButton</c>, <c>controltype="sacrificebutton"</c>, template <c>t_sacrificebutton</c> of
/// <c>menuingame.xml</c> over <c>buff</c> of <c>templates.xml</c>): the sacrifice's icon (<c>IconConfig &lt;Sacrifices&gt;</c>,
/// applied to the shape by <c>SetSacrifice</c> S 0062f4e0), the cool-down or running fan <c>alphafan</c>, the research fan
/// <c>alphafanResearch</c> (timed texture <c>ui_buffs 4 268 41 41</c>), the question mark <c>questionmark</c> at the opacity
/// <c>questionmarkalpha</c>, and the frames of the button's states (<c>mapping_cursorover</c> green, <c>mapping_cursoroverandpressed</c>
/// red; the normal and pressed mappings <c>555 779 2 2</c> are the transparent centre of that frame). A disabled button draws its
/// icon in the shape's disabled colour (0.467, 0.467, 0.467) unless a fan shows (S 0062f689, S 0062f89a).
/// </summary>
public sealed partial class UiSacrificeButton : UiButton
{
    /// <summary>
    /// The widget kind of the layouts (<c>controltype</c>, lower case).
    /// </summary>
    public const string Kind = "sacrificebutton";

    /// <summary>
    /// The shape's disabled colour (S 0062f689: <c>0.4666667</c> from S 007df950 for red, green and blue, alpha 1).
    /// </summary>
    public static Color DisabledColour => new(0.4666667f, 0.4666667f, 0.4666667f, 1f);

    /// <summary>
    /// The default timed texture of a fan made by code (<c>AlphaFanPicture::Create</c> S 004cdc00: <c>timedGoodButton.png</c>,
    /// the constructor's mapping <c>0 0 128 128</c>, S 004ce490).
    /// </summary>
    public const string DefaultFanTexture = "game/gfx/timedgoodbutton.png";

    Texture2D? hoverFrame, pressedFrame;
    TextureRect? icon, frame;
    UiAlphaFan? fan, researchFan;
    Control? questionMark;
    float questionMarkAlpha = Hud.Sacrifices.SacrificeButtonDefaults.QuestionMarkAlpha;

    /// <summary>
    /// The look shown, null before the first <see cref="Set"/>.
    /// </summary>
    public SacrificeButtonLook? Look { get; private set; }

    /// <summary>
    /// The box has connected the button's click.
    /// </summary>
    internal bool Wired { get; set; }

    /// <summary>
    /// Makes the button's tooltip for its sacrifice: the rich sacrifice tooltip (<see cref="SacrificeTip"/>; <c>SetSacrifice</c>
    /// S 0062f4e0 gives the tip the provider of kind 1 and the sacrifice's id), null for the default popup with the name.
    /// </summary>
    public Func<Sadk.Engine.Content.SacrificeDef, Control?>? TipMaker { get; set; }

    public override Control? MakeTip() =>
        Look?.Definition.Definition is Sadk.Engine.Content.SacrificeDef def && TipMaker?.Invoke(def) is { } tip ? tip : base.MakeTip();

    /// <summary>
    /// The research fan or the other fan shows.
    /// </summary>
    public bool FanShown => (fan?.Visible ?? false) || (researchFan?.Visible ?? false);

    /// <summary>
    /// The question mark shows.
    /// </summary>
    public bool QuestionMarkShown => questionMark?.Visible ?? false;

    internal override void Setup(UiBuilder ui, UiElement e)
    {
        base.Setup(ui, e);
        // SacrificeButton::OnClicked S 0062f390 orders or researches without Button::OnClicked: no click sound
        ClickSound = false;
        // the state pictures go on top of the icon [inferred: the order of the shape and the state mapping in Button::Draw was not
        // read; under the opaque icon the frames could not be seen]
        hoverFrame = TextureHover == TextureNormal ? null : TextureHover;
        pressedFrame = TexturePressed == TextureHover ? null : TexturePressed;
        TextureNormal = TextureHover = TexturePressed = null;
        icon = new TextureRect
        {
            Name = "Icon", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        icon.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(icon);
        MoveChild(icon, 0);
        // the fans: alphafan (made by code with the default timed texture [inferred: the button's constructor was not read]),
        // alphafanResearch with its own timed texture; both centred over the button
        fan = UiAlphaFan.Build(ui, e.Child("alphafan"), this, DefaultFanTexture);
        researchFan = UiAlphaFan.Build(ui, e.Child("alphafanResearch"), this, DefaultFanTexture);
        var qm = e.Child("questionmark");
        if (qm.Exists)
        {
            questionMark = ui.Build(qm, this, Size, "picture");
            questionMark.Visible = false;
        }
        // LoadFromXml S 0062f310 reads it into +0xd90 over the constructor's 0.5 (S 0062f9c0)
        questionMarkAlpha = e.Float("questionmarkalpha", Hud.Sacrifices.SacrificeButtonDefaults.QuestionMarkAlpha);
        frame = new TextureRect
        {
            Name = "Frame", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        frame.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(frame);
    }

    /// <summary>
    /// <c>SacrificeButton::SetSacrifice</c> S 0062f4e0 with the look computed from the views (<see cref="InfoBoxSacrifice.Look"/>):
    /// the icon and tooltip, the question mark, enabled or disabled, the fans and the disabled colour.
    /// </summary>
    public void Set(SacrificeButtonLook look, Texture2D? picture)
    {
        Look = look;
        if (icon is not null) icon.Texture = picture;
        TooltipText = look.Name;
        Disabled = !look.Enabled;
        if (questionMark is not null)
        {
            // S 0062f71f: shown at the button's questionmarkalpha (the picture's alpha, +0x140); a shape draws its disabled colour
            // while its owner or an ancestor is disabled (UiSprite_RenderToOwnerRect S 004aa310: +0xe4 and IsFlagE4SetInHierarchy
            // S 0042e330), and the question mark's shape keeps Shape::ctor's 0.4666667 (S 004aa5a0; SetSacrifice changes only the
            // button's own shape), so on a disabled button the question mark is greyed like the icon
            questionMark.Visible = look.QuestionMark;
            var c = look.Enabled ? Colors.White : DisabledColour;
            questionMark.Modulate = new Color(c.R, c.G, c.B, questionMarkAlpha);
        }
        if (researchFan is not null)
        {
            researchFan.Visible = look.ResearchFan is not null;
            researchFan.Progress = look.ResearchFan ?? 0;
            researchFan.Modulate = new Color(1, 1, 1, questionMarkAlpha);
        }
        if (fan is not null)
        {
            fan.Visible = look.Fan is not null;
            fan.Progress = look.Fan ?? 0;
            fan.Reverse = look.FanReverse;
        }
        if (icon is not null) icon.SelfModulate = look.Enabled || FanShown ? Colors.White : DisabledColour;
    }

    public override void _Process(double delta)
    {
        if (frame is null) return;
        frame.Texture = GetDrawMode() switch
        {
            DrawMode.Hover => hoverFrame,
            DrawMode.HoverPressed => pressedFrame,
            _ => null,
        };
    }
}

/// <summary>
/// A clock wipe over a picture (<c>nUi::AlphaFanPicture</c>; XML <c>timedtexture</c>, <c>timedtexturemapping</c>, <c>reverse</c>,
/// <c>invert</c>, S 004cd370): <c>UpdateFanDirections</c> S 004ccfc0 sweeps the angles of a turn of 1024 units from 12 o'clock
/// clockwise, <c>[0, progress]</c> or with <c>invert</c> <c>[progress, 1]</c> (<c>reverse</c> takes <c>1 − progress</c>), in five
/// segments (<c>SetSegmentCount(5)</c>, S 004ce490) whose edge directions come from the 1024-entry sine table (S 004ccb90);
/// <c>BuildFanVertices</c> S 004cd4a0 draws each segment as a triangle of the timed texture from the widget's centre.
/// </summary>
public sealed partial class UiAlphaFan : Control
{
    /// <summary>
    /// The segments of a fan (the constructor's <c>SetSegmentCount(5)</c>, S 004ce490).
    /// </summary>
    public const int Segments = 5;

    /// <summary>
    /// The units of a turn (<c>maxAngle</c> 1024.0, S 004ce490).
    /// </summary>
    public const int Turn = 1024;

    Texture2D? texture;
    Rect2 region;
    float progress;
    bool reverse;

    /// <summary>
    /// <c>invert</c>: the remaining part of the turn is covered.
    /// </summary>
    public bool Invert { get; set; }

    /// <summary>
    /// <c>SetProgress</c> S 004cca10: clamped to 0..1.
    /// </summary>
    public float Progress
    {
        get => progress;
        set
        {
            float v = value > 1f ? 1f : value < 0f ? 0f : value;
            if (v == progress) return;
            progress = v;
            QueueRedraw();
        }
    }

    /// <summary>
    /// <c>reverse</c>.
    /// </summary>
    public bool Reverse
    {
        get => reverse;
        set
        {
            if (value == reverse) return;
            reverse = value;
            QueueRedraw();
        }
    }

    /// <summary>
    /// Builds the fan of the member <paramref name="e"/> over <paramref name="parent"/> (its whole rectangle [inferred: the
    /// members give only <c>anchor="center"</c>]); without a <c>timedtexture</c> it takes <paramref name="defaultTexture"/> with the
    /// constructor's mapping <c>0 0 128 128</c>. Null when the layout has no such member.
    /// </summary>
    public static UiAlphaFan? Build(UiBuilder ui, UiElement e, Control parent, string defaultTexture)
    {
        if (!e.Exists) return null;
        var fan = new UiAlphaFan { Name = e.Name, MouseFilter = MouseFilterEnum.Ignore, ClipContents = true, Visible = false };
        fan.SetAnchorsPreset(LayoutPreset.FullRect);
        fan.Invert = e.Bool("invert", false);
        fan.reverse = e.Bool("reverse", false);
        var picture = e.Attr("timedtexture") is { Length: > 0 } name
            ? ui.Picture(name, e.Attr("timedtexturemapping"))
            : ui.Picture(new UiPicture(defaultTexture, new Rect2(0, 0, 128, 128)));
        if (picture is not null)
        {
            fan.texture = picture.Atlas;
            fan.region = picture.Region;
        }
        parent.AddChild(fan);
        return fan;
    }

    /// <summary>
    /// The swept range in units of <see cref="Turn"/> (S 004ccfc0; the rounding is the FPU's, to nearest even).
    /// </summary>
    public static (int Start, int End) Range(float progress, bool invert, bool reverse)
    {
        float min = 0f, max = Turn;
        int at = reverse
            ? (int)MathF.Round(max - ((max - min) * progress + min), MidpointRounding.ToEven)
            : (int)MathF.Round((max - min) * progress + min, MidpointRounding.ToEven);
        return invert ? (at, (int)MathF.Round(max, MidpointRounding.ToEven)) : (0, at);
    }

    /// <summary>
    /// The edge directions of the segments (S 004ccfc0): <c>Segments + 1</c> unit vectors <c>(sin a, −cos a)</c>, <c>a</c> the
    /// start plus <c>i × (end − start) / Segments</c> (unsigned integer division) of a turn of 1024 units.
    /// </summary>
    public static Vector2[] Directions(int start, int end)
    {
        var d = new Vector2[Segments + 1];
        uint accum = 0;
        for (int i = 0; i <= Segments; i++)
        {
            uint a = accum / Segments + (uint)start;
            float s = MathF.Sin((a & 0x3ff) * (MathF.PI * 2f / Turn));
            float c = MathF.Sin(((a + 0x100) & 0x3ff) * (MathF.PI * 2f / Turn));
            d[i] = new Vector2(s, -c);
            accum += (uint)(end - start);
        }
        return d;
    }

    public override void _Draw()
    {
        if (texture is null || Size.X <= 0 || Size.Y <= 0) return;
        var (start, end) = Range(progress, Invert, reverse);
        if (end <= start) return;
        var dirs = Directions(start, end);
        var centre = Size / 2;
        // the radius covers the corners [inferred: the radius term of S 004cd4a0 is not resolved in the decompile]; the widget clips
        float r = Mathf.Max(Size.X, Size.Y);
        var tex = texture.GetSize();
        Vector2 Uv(Vector2 p) => (region.Position + p / Size * region.Size) / tex;
        var colours = new[] { Colors.White, Colors.White, Colors.White };
        for (int i = 0; i < Segments; i++)
        {
            var a = centre + dirs[i] * r;
            var b = centre + dirs[i + 1] * r;
            DrawPrimitive(new[] { centre, b, a }, colours, new[] { Uv(centre), Uv(b), Uv(a) }, texture);
        }
    }
}
