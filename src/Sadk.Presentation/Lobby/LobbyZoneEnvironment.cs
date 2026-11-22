using Godot;
using Sadk.Formats.Lobby;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// The light and fog of the zone the lobby view shows (<c>CLobby::RenderFrame</c> S 004f9960 applies the zone's settings
/// every frame; lobby-world-client.md §3.11): a <c>WorldEnvironment</c> with the zone's table fog (<c>fog_start</c> to
/// <c>fog_end</c> on the depth buffer's z, <see cref="LobbyCameraMath.FogDepth"/>, in the fog colour, which is also the
/// background), its ambient light, and one <c>DirectionalLight3D</c>
/// along <c>light_dir</c> in the <c>diffuse</c> colour. The values are the original's, passed on as they are (gamma space, no
/// conversion), with the tone mapper linear. The light maps (<c>light_map</c> on <c>light_map_object</c>), the shadow
/// (<c>shadow_light_intensity</c>) and the water's reflection belong to the materials: <see cref="ILobbyMaterials.ZoneShown"/>
/// gets the same settings.
/// </summary>
public sealed partial class LobbyZoneEnvironment : Node3D
{
    readonly Godot.Environment environment = new();
    readonly DirectionalLight3D sun = new();

    /// <summary>
    /// The environment in use (a mod's material may add to it).
    /// </summary>
    public Godot.Environment Environment => environment;

    /// <summary>
    /// The zone's one light.
    /// </summary>
    public DirectionalLight3D Sun => sun;

    /// <summary>
    /// The settings last applied, or null.
    /// </summary>
    public LobbyZoneSettings? Settings { get; private set; }

    public LobbyZoneEnvironment()
    {
        Name = "ZoneEnvironment";
        environment.BackgroundMode = Godot.Environment.BGMode.Color;
        environment.AmbientLightSource = Godot.Environment.AmbientSource.Color;
        environment.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
        environment.TonemapMode = Godot.Environment.ToneMapper.Linear;
        environment.FogMode = Godot.Environment.FogModeEnum.Depth;
        environment.FogDensity = 1;
        environment.FogDepthCurve = 1;
        environment.FogSkyAffect = 0;
        environment.FogSunScatter = 0;
        sun.Name = "Sun";
        sun.ShadowEnabled = false;
        AddChild(new WorldEnvironment { Name = "WorldEnvironment", Environment = environment });
        AddChild(sun);
        Apply(null);
    }

    /// <summary>
    /// Takes a zone's settings; null (a zone without an entry) is neutral: white ambient, no fog, a black background and a
    /// light straight down (the remake's own, no game data).
    /// </summary>
    public void Apply(LobbyZoneSettings? s)
    {
        Settings = s;
        if (s is null)
        {
            environment.BackgroundColor = Colors.Black;
            environment.AmbientLightColor = Colors.White;
            environment.FogEnabled = false;
            sun.LightColor = Colors.Black;
            sun.Transform = Transform3D.Identity.LookingAt(Vector3.Down, Vector3.Forward);
            return;
        }
        var fog = ToColor(s.FogColor);
        environment.BackgroundColor = fog;
        environment.AmbientLightColor = ToColor(s.Ambient);
        environment.AmbientLightEnergy = 1;
        // the device fogs on the depth buffer's z (LobbyCameraMath.FogDepth): no fog when the range never begins in front of
        // the far plane, as for every zone of the game's data, or when its end is not beyond its start; Godot's depth fog
        // runs linearly between the two depths, an approximation of the original's curve
        var begin = LobbyCameraMath.FogDepth(s.FogStart);
        environment.FogEnabled = s.FogEnd > s.FogStart && begin is not null;
        environment.FogLightColor = fog;
        environment.FogDepthBegin = begin ?? 0;
        environment.FogDepthEnd = LobbyCameraMath.FogDepth(s.FogEnd) ?? LobbyCameraMath.Far;
        sun.LightColor = ToColor(s.Diffuse);
        sun.LightEnergy = 1;
        var travel = LobbyAxes.ToWorld(new System.Numerics.Vector3(s.LightDirection.X, s.LightDirection.Y, s.LightDirection.Z));
        var dir = new Vector3(travel.X, travel.Y, travel.Z);
        // a zero direction (the original keeps it zero) is left as it was
        if (dir.LengthSquared() > 1e-6f)
            sun.Transform = Transform3D.Identity.LookingAt(dir, MathF.Abs(dir.Y) > 0.99f ? Vector3.Forward : Vector3.Up);
    }

    static Color ToColor(LobbyColor c) => new(c.R, c.G, c.B, c.A);
}
