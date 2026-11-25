using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Avatars;

/// <summary>
/// An in-game avatar on the screen (<c>InGameAvatar::RenderAvatarAt</c> S 0068c490): an avatar of <see cref="AvatarModels"/>,
/// drawn with its own camera so that the centre of its bounds lands on a screen point, and the layout widget that places it
/// (<c>nMenu::Avatar</c>, <c>controltype="avatar"</c>: ctor S 0060e530, <c>LoadFromXml</c> S 0060e8d0, <c>Render</c> S 0060e740).
/// <list type="bullet">
/// <item><description>The camera looks at the centre of the avatar's bounds from <c>dist</c> away, turned by
/// <c>RotationYawPitchRoll(-heading°, -elevation°, 0)</c> from +z; a 50° vertical lens (<c>ReturnFloat_0_8727</c> S 0068bdb0),
/// near 0.1, far 200 (S 0068bdd0) at the screen's aspect. <c>ApplyProjOffset</c> S 0068b510 shifts the projection by
/// <c>dist · (x − W/2) · 2/W</c>, <c>dist · (H/2 − y) · 2/H</c>, which puts the centre on the pixel (x, y): the remake moves the
/// camera across by the same amount in view space, which is the same picture.</description></item>
/// <item><description>The avatar stands at the origin with the identity matrix; only depth is cleared, so it is drawn over
/// what the screen shows (<c>Clear(0,1,1)</c>).</description></item>
/// <item><description>Not <see cref="Active"/> (<c>bKeepRenderState</c> false: a silent speaker, an avatar widget without
/// <c>active</c>): black fog from 0.25 to 1.5 times the distance (S 004d3ae0, S 004d3a80).</description></item>
/// <item><description>The widget (<see cref="Setup"/>): its point is the centre of its rectangle plus <c>offset</c> in pixels,
/// its distance <c>dist · W / 1024</c>; its name is set by the screen that shows it (<c>Avatar::SetupForPlayer</c>
/// S 0060eac0, <see cref="AvatarNames"/>). <c>clipping</c> cuts the drawing to the widget's rectangle
/// (<c>Object::ApplyClipRect</c> S 004a58a0) [inferred: the clip covers the avatar's draw].</description></item>
/// </list>
/// The remake draws the avatar into a <see cref="SubViewport"/> of its own world over the part of the screen it covers (the
/// widget's rectangle when clipped, else a square around the point that holds the avatar's bounds), updated only while it is
/// shown.
/// </summary>
[ModApi]
public sealed partial class AvatarView : Control, IUiWidget
{
    /// <summary>
    /// The widget kind (<c>controltype="avatar"</c>).
    /// </summary>
    public const string Kind = "avatar";

    /// <summary>
    /// The vertical lens: <c>pi / 180 · 50.0</c> (S 0068bdb0, the double S 007e5b30).
    /// </summary>
    public const float FovDegrees = 50f;

    /// <summary>
    /// The near and far planes (<c>GetRange_0_1_200</c> S 0068bdd0).
    /// </summary>
    public const float Near = 0.1f, Far = 200f;

    /// <summary>
    /// The reference width the widget's distance is scaled from (<c>Avatar::Render</c> S 0060e740).
    /// </summary>
    public const float ReferenceWidth = 1024f;

    AvatarModels? models;
    SubViewport? viewport;
    Camera3D? camera;
    TextureRect? picture;
    Node3D? body;
    AnimationPlayer? player;
    IReadOnlyList<MeshInstance3D> meshes = Array.Empty<MeshInstance3D>();
    AvatarModel? shown;
    string name = "";
    bool widget;

    /// <summary>
    /// For Godot and the layout builder (<see cref="Register"/>).
    /// </summary>
    public AvatarView() { MouseFilter = MouseFilterEnum.Ignore; }

    /// <param name="models">the avatars</param>
    public AvatarView(AvatarModels models) : this() => this.models = models;

    /// <summary>
    /// Makes <paramref name="ui"/> build <c>controltype="avatar"</c> (and <see cref="Kind"/>) as an avatar of
    /// <paramref name="rc"/>'s avatars.
    /// </summary>
    public static void Register(UiBuilder ui, RenderContext rc)
    {
        var models = AvatarModels.Of(rc);
        ui.Kinds.TryAdd(Kind, () => new AvatarView(models));
    }

    /// <summary>
    /// The avatars this view draws from (set by <see cref="Register"/>'s builder, or by the screen).
    /// </summary>
    public AvatarModels? Models { get => models; set => models = value; }

    /// <summary>
    /// The avatar's name (<c>.npc</c>); empty draws nothing.
    /// </summary>
    public string AvatarName
    {
        get => name;
        set
        {
            if (name == value) return;
            name = value;
            Rebuild();
        }
    }

    /// <summary>
    /// <c>dist</c>: the camera's distance (the widget's before its screen scaling; default 5.5, ctor S 0060e530).
    /// </summary>
    public float Dist { get; set; } = 5.5f;

    /// <summary>
    /// <c>heading</c> in degrees.
    /// </summary>
    public int Heading { get; set; }

    /// <summary>
    /// <c>elevation</c> in degrees.
    /// </summary>
    public int Elevation { get; set; }

    /// <summary>
    /// <c>active</c> / a speaking speaker (<c>bKeepRenderState</c>): drawn without the black fog.
    /// </summary>
    public bool Active { get; set; }

    /// <summary>
    /// The widget's <c>offset</c> in pixels.
    /// </summary>
    public Vector2I Offset { get; set; }

    /// <summary>
    /// The widget's <c>clipping</c>.
    /// </summary>
    public bool Clipping { get; set; }

    /// <summary>
    /// The screen point the avatar's centre is drawn at when not a widget (the cinematic's speaker slot); null places it as a
    /// widget does.
    /// </summary>
    public Vector2? Point { get; set; }

    /// <inheritdoc/>
    public void Setup(UiBuilder ui, UiElement e)
    {
        widget = true;
        Dist = e.Float("dist", 5.5f);
        Heading = e.Int("heading", 0);
        Elevation = e.Int("elevation", 0);
        Active = e.Bool("active", false);
        Clipping = e.Bool("clipping", false);
        if (e.Pair("offset") is { } o) Offset = new Vector2I((int)o.X, (int)o.Y);
        if (e.Attr("name") is { Length: > 0 } n) AvatarName = n;
    }

    void Rebuild()
    {
        body?.QueueFree();
        body = null;
        player = null;
        meshes = Array.Empty<MeshInstance3D>();
        shown = models?.Load(name);
        if (shown is null)
        {
            if (picture is not null) picture.Visible = false;
            return;
        }
        Ensure();
        body = shown.Instantiate(out player, out meshes);
        viewport!.AddChild(body);
        player?.Play("idle");
    }

    void Ensure()
    {
        if (viewport is not null) return;
        viewport = new SubViewport
        {
            Name = "AvatarViewport", OwnWorld3D = true, TransparentBg = true, Size = new Vector2I(2, 2),
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible, PositionalShadowAtlasSize = 0,
            Msaa3D = Viewport.Msaa.Disabled,
        };
        camera = new Camera3D { Projection = Camera3D.ProjectionType.Frustum, Near = Near, Far = Far, KeepAspect = Camera3D.KeepAspectEnum.Height, Current = true };
        viewport.AddChild(camera);
        AddChild(viewport);
        picture = new TextureRect
        {
            Name = "Picture", Texture = viewport.GetTexture(), MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
        };
        AddChild(picture);
    }

    public override void _Process(double delta)
    {
        if (shown is null || viewport is null || picture is null || camera is null || !IsVisibleInTree())
        {
            if (player is not null && player.IsPlaying()) player.Pause();
            return;
        }
        if (player is not null && !player.IsPlaying()) player.Play("idle");
        var screen = GetViewportRect().Size;
        float dist = Dist;
        Vector2 point;
        Rect2? clip = null;
        var rect = GetGlobalRect();
        if (Point is { } p) point = p;
        else
        {
            // Avatar::Render S 0060e740: the widget's centre plus the offset, the distance scaled by the screen's width
            point = new Vector2((int)(rect.Position.X + rect.Size.X * 0.5f) + Offset.X, (int)(rect.Position.Y + rect.Size.Y * 0.5f) + Offset.Y);
            dist = Dist * screen.X / ReferenceWidth;
            if (Clipping) clip = rect;
        }
        var bounds = Bounds();
        var region = Region(point, dist, bounds, screen, clip);
        if (region.Size.X < 1 || region.Size.Y < 1)
        {
            picture.Visible = false;
            return;
        }
        picture.Visible = true;
        var size = new Vector2I((int)region.Size.X, (int)region.Size.Y);
        if (viewport.Size != size) viewport.Size = size;
        picture.Position = region.Position - rect.Position;
        picture.Size = region.Size;
        var frame = Frame(point, dist, Heading, Elevation, bounds.GetCenter(), screen, region);
        camera.GlobalTransform = frame.Camera;
        camera.Size = frame.Size;
        camera.FrustumOffset = frame.Offset;
        var fog = Active ? Vector2.Zero : new Vector2(dist * 0.25f, dist * 1.5f);
        foreach (var m in meshes)
            if (m.MaterialOverride is ShaderMaterial sm) sm.SetShaderParameter("fog_range", fog);
    }

    // the avatar's bounds in Godot's axes (the model's mirrored): the parts' rest bounds stand for the current frame's
    // (SetWorldTransform S 0076a890 takes the frame's) [inferred: the idle clip keeps the centre]
    Aabb Bounds()
    {
        Aabb? box = null;
        foreach (var m in meshes)
        {
            var b = m.Mesh.GetAabb();
            box = box is { } a ? a.Merge(b) : b;
        }
        var r = box ?? new Aabb(Vector3.Zero, Vector3.One);
        return new Aabb(new Vector3(r.Position.X, r.Position.Y, -r.End.Z), r.Size);
    }

    /// <summary>
    /// The screen region the avatar is drawn into: <paramref name="clip"/> when given, else a square around
    /// <paramref name="point"/> that holds the bounds' sphere, cut to the screen.
    /// </summary>
    public static Rect2 Region(Vector2 point, float dist, Aabb bounds, Vector2 screen, Rect2? clip)
    {
        Rect2 r;
        if (clip is { } c) r = c;
        else
        {
            float perUnit = screen.Y / (2f * dist * MathF.Tan(Mathf.DegToRad(FovDegrees) * 0.5f));
            float half = MathF.Ceiling(bounds.Size.Length() * 0.5f * perUnit * 1.1f) + 2f;
            r = new Rect2(point - new Vector2(half, half), new Vector2(2 * half, 2 * half));
        }
        r = r.Intersection(new Rect2(Vector2.Zero, screen));
        return new Rect2(r.Position.Floor(), (r.End.Ceil() - r.Position.Floor()));
    }

    /// <summary>
    /// The camera for an avatar whose bounds' centre is <paramref name="target"/> (Godot's axes) drawn at the screen point
    /// <paramref name="point"/> (<c>RenderAvatarAt</c> S 0068c490, <c>ApplyProjOffset</c> S 0068b510), seen through the screen
    /// <paramref name="region"/>: its transform and the frustum's height and offset on the near plane.
    /// </summary>
    public static (Transform3D Camera, float Size, Vector2 Offset) Frame(Vector2 point, float dist, int heading, int elevation,
        Vector3 target, Vector2 screen, Rect2 region)
    {
        float h = Mathf.DegToRad(heading), e = Mathf.DegToRad(elevation);
        // eye = target + (0, 0, dist) turned by the heading about y and lifted by the elevation, in the original's axes (z
        // mirrored here). [inferred] the turn's sign: read as RotationYawPitchRoll(-heading, -elevation, 0), which shows the
        // avatars from behind (the models face +x); turned the other way the right speaker (heading 50) faces the screen's
        // centre, as the layout's mirrored slots suggest
        var eye = target + new Vector3(dist * MathF.Cos(e) * MathF.Sin(h), dist * MathF.Sin(e), -dist * MathF.Cos(e) * MathF.Cos(h));
        var look = Transform3D.Identity.LookingAt(target - eye, Vector3.Up);
        float tan = MathF.Tan(Mathf.DegToRad(FovDegrees) * 0.5f), aspect = screen.X / screen.Y;
        // the projection's shift as a move of the object in view space: _41 / _11 and _42 / _22
        float tx = dist * (2f * (point.X - screen.X * 0.5f) / screen.X) * aspect * tan;
        float ty = dist * (2f * (screen.Y * 0.5f - point.Y) / screen.Y) * tan;
        var origin = eye - look.Basis.X * tx - look.Basis.Y * ty;
        // the region's part of the full screen's frustum on the near plane
        float halfH = Near * tan, halfW = halfH * aspect;
        var c = region.GetCenter();
        var offset = new Vector2((c.X - screen.X * 0.5f) / (screen.X * 0.5f) * halfW, (screen.Y * 0.5f - c.Y) / (screen.Y * 0.5f) * halfH);
        return (new Transform3D(look.Basis, origin), 2f * halfH * region.Size.Y / screen.Y, offset);
    }
}

/// <summary>
/// <c>Avatar::SetupForPlayer</c> S 0060eac0: which avatar a player's row shows.
/// </summary>
[ModApi]
public static class AvatarNames
{
    /// <summary>
    /// The avatar of a player: in a campaign map (map type 1 or 0x65) outside a network game the player's name in the map's
    /// table (<c>Player +0x18</c>); in a network game a human's own avatar <c>slot_&lt;id&gt;</c> (S 007e5800; <paramref name="slotAvatar"/>);
    /// else <c>SetNameFromTribe</c> S 0060e9a0: the tribe's name and the slot's raw computer level + 1 (<c>Bavarian1</c>). The
    /// fallback to <c>Hatschipsut</c> (S 007f12b0) is written after the name is copied and never takes effect.
    /// </summary>
    public static string ForPlayer(int mapType, bool network, bool computer, string tribeName, int aiLevel, string playerName, int playerId,
        out bool slotAvatar)
    {
        slotAvatar = false;
        if (!network)
            return mapType is 1 or 0x65 ? playerName : FromTribe(tribeName, aiLevel);
        if (computer) return FromTribe(tribeName, aiLevel);
        slotAvatar = true;
        return $"slot_{playerId}";
    }

    /// <summary>
    /// <see cref="ForPlayer(int, bool, bool, string, int, string, int, out bool)"/> for slot <paramref name="slot"/> of a match:
    /// the map type and network flag of its setup, the player's kind, tribe (<c>TribeProperty +4</c>, <see cref="TribeDef.Name"/>),
    /// the slot's raw computer level (<c>MapInfo::GetPlayerAiLevelPtr</c>) and the player's name.
    /// </summary>
    public static string ForPlayer(IWorldView w, int slot, IPlayerView p, out bool slotAvatar)
    {
        string tribe = p.Tribe?.Definition is TribeDef t ? t.Name : "";
        int level = slot >= 0 && slot < w.Setup.Slots.Count ? w.Setup.Slots[slot].AiLevel : 0;
        return ForPlayer(w.Setup.MapType, w.Setup.Network, p.Kind == SlotKind.Computer, tribe, level, p.Name, slot, out slotAvatar);
    }

    /// <summary>
    /// <c>SetNameFromTribe</c> S 0060e9a0: the tribe's name followed by the level + 1, no separator.
    /// </summary>
    public static string FromTribe(string tribeName, int aiLevel) => tribeName + (aiLevel + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
