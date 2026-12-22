using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Clips;
using Core.Game.Rendering.FogOfWar;
using Core.Game.Rendering.Minimap;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;

namespace RenderMod;

/// <summary>
/// The render classes and clip event kinds by registration (docs/remake/mod-api.md api-35), one entry of each beside the base
/// game's and one over it:
/// <list type="bullet">
/// <item><description>a clip event kind <c>&lt;Flash start duration colour/&gt;</c> of its own (<see cref="FlashKind"/>), which a
/// clip of a building or a character names as a child element;</description></item>
/// <item><description>the base game's <c>&lt;Sound&gt;</c> wrapped: an event naming the sound <c>mute</c> makes nothing
/// (<see cref="QuietSounds"/>);</description></item>
/// <item><description>a character family <c>rendermod.golem</c> of its own: drawn as the animal of its type, off the ground,
/// picked by its sphere at one and a half of its radius (<see cref="GolemClass"/>);</description></item>
/// <item><description>the base game's animals replaced: picked by their sphere (<see cref="PickedAnimals"/>);</description></item>
/// <item><description>a part of the minimap of its own between the view frame and the list symbols, which draws its symbol
/// <c>rendermod.beacon</c> (added to <c>mapSymbols.xml</c> by its patch, numbered after the original's) at the map's centre
/// (<see cref="Beacons"/>);</description></item>
/// <item><description>the map's exploration source wrapped: a disc around the map's centre is shown explored, so the fog's
/// edge, the minimap's mask and the hover follow it (<see cref="CentreRevealed"/>);</description></item>
/// <item><description>a shader global of its own (<c>rendermod_glow</c>), and one under the name of core.game's fog switch with
/// another type, which is left out and reported with both owners;</description></item>
/// <item><description>a map layer of its own placed right after the terrain by the terrain's name, without a number
/// (<see cref="GridLayer"/>);</description></item>
/// <item><description>the map's environment wrapped: the map's day runs twice as fast (<see cref="FastDay"/>).</description></item>
/// </list>
/// When the mod goes, the base game's sound events, animals, minimap, exploration, layers and environment are back, and its
/// global is gone.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public const string Flash = "Flash", Golem = "rendermod.golem", Mute = "mute", Beacon = "rendermod.beacon",
        BeaconPart = "rendermod.beacons", Reveal = "rendermod.revealCentre", Glow = "rendermod_glow", Grid = "rendermod.grid",
        Day = "rendermod.fastDay";

    public void OnLoad(ModContext ctx)
    {
        ctx.Register(MinimapContributors.Registry, BeaconPart, () => new Beacons(), 650);
        ctx.Register(MapServices.Registry, Reveal, MapServices.Of<IExplorationSource>((renderer, own) => new CentreRevealed(own, renderer)));
        ctx.Register(ClipEventKinds.Registry, Flash, new FlashKind());
        ctx.Wrap(ClipEventKinds.Registry, ClipEventKinds.Sound, below => new QuietSounds(below));
        ctx.Register(CharacterFamilies.Registry, Golem, new GolemClass());
        ctx.Register(CharacterFamilies.Registry, CharacterFamily.Animal, new PickedAnimals());
        // a global of its own, set by its layer; the second under core.game's fog switch's name as a Float, where it is a Bool
        ctx.Register(RenderGlobals.Registry, Glow, new ShaderGlobal(RenderingServer.GlobalShaderParameterType.Float, 0f));
        ctx.Register(RenderGlobals.Registry, FogOfWarLayer.OnGlobal, new ShaderGlobal(RenderingServer.GlobalShaderParameterType.Float, 0f));
        // right after the terrain, by its name
        ctx.Register(MapLayers.Registry, Grid, () => new GridLayer(), after: MapLayers.Terrain);
        // over the environment the map's layer serves
        ctx.Register(MapServices.Registry, Day, MapServices.Of<IMapEnvironment>((renderer, below) => below is null ? null : new FastDay(below)));
    }
}

/// <summary>
/// A map layer of the mod's, which stands right after the terrain: it draws nothing of its own and sets the mod's global to the
/// seconds it has been shown.
/// </summary>
public sealed class GridLayer : IMapLayer
{
    double shown;

    public string Name => ClientEntry.Grid;

    public void Show(MapRenderer renderer, MapData map) => shown = 0;

    public void Clear() => shown = 0;

    public void Frame(double delta)
    {
        shown += delta;
        RenderGlobals.Set(ClientEntry.Glow, (float)shown);
    }
}

/// <summary>
/// The map's environment as the one below it serves it, with the match's clock twice as fast: the map's day and its weather's
/// spells run at twice their pace. Everything else is the one below's.
/// </summary>
public sealed class FastDay(IMapEnvironment below) : IMapEnvironment
{
    /// <summary>How much faster the day runs.</summary>
    public const double Pace = 2;

    Func<double>? clock;

    public ExtraValues Extras => below.Extras;

    public bool ShowAll { get => below.ShowAll; set => below.ShowAll = value; }

    public Func<double>? Clock
    {
        get => clock;
        set
        {
            clock = value;
            below.Clock = value is null ? null : () => value() * Pace;
        }
    }

    public ulong WeatherSeed { get => below.WeatherSeed; set => below.WeatherSeed = value; }

    public EnvValues Current => below.Current;

    public float? Hour => below.Hour;

    public (float X, float Z)? Probe { get => below.Probe; set => below.Probe = value; }

    public bool NoFog { get => below.NoFog; set => below.NoFog = value; }

    public double Preview { get => below.Preview; set => below.Preview = value; }

    public float? HourShown { get => below.HourShown; set => below.HourShown = value; }

    public void Refresh() => below.Refresh();
}

/// <summary>
/// <c>&lt;Flash start duration colour/&gt;</c>: a flash of a colour (the element's own attribute) while it runs.
/// </summary>
public sealed class FlashKind : ClipEventKind
{
    public override ClipEvent? Make(ClipEventContext context, AnimationEvent e, IClipPlaces places, long owner, int slot) =>
        new FlashEvent(e.Start, e.Duration, e.Attributes.GetValueOrDefault("colour") ?? "white");
}

/// <summary>
/// A running flash: lit from its start until its duration ends.
/// </summary>
public sealed class FlashEvent(float start, float duration, string colour) : ClipEvent(start, duration)
{
    public string Colour { get; } = colour;
    public bool Lit { get; private set; }

    protected override void Begin(double now, float localTime, float rate) => Lit = true;

    protected override bool Update(float localTime)
    {
        if (localTime < Start + Duration) return true;
        Lit = false;
        return false;
    }

    protected override void Destroy() => Lit = false;
}

/// <summary>
/// The sound events below, except one naming the sound <c>mute</c>.
/// </summary>
public sealed class QuietSounds(ClipEventKind below) : ClipEventKind
{
    public override bool Makes(ClipEventContext context, AnimationEvent e) => e.Name != ClientEntry.Mute && below.Makes(context, e);

    public override ClipEvent? Make(ClipEventContext context, AnimationEvent e, IClipPlaces places, long owner, int slot) => below.Make(context, e, places, owner, slot);
}

/// <summary>
/// A golem: the animal of its type, standing off the ground, picked by its sphere at one and a half of its radius.
/// </summary>
public sealed class GolemClass : CoreGameAnimalClass
{
    public override bool FollowsGround => false;
    public override CharacterPick Pick => CharacterPick.Sphere;
    public override double RadiusShare => 1.5;
}

/// <summary>
/// The base game's animals, picked by their sphere.
/// </summary>
public sealed class PickedAnimals : CoreGameAnimalClass
{
    public override CharacterPick Pick => CharacterPick.Sphere;
}

/// <summary>
/// A part of the minimap: the mod's beacon symbol at the map's centre, through the overlays' round mask, placed again when the
/// zoom or pan moves the picture.
/// </summary>
public sealed class Beacons : IMinimapContributor
{
    Control? canvas;

    public Control? Build(MinimapContext minimap)
    {
        var centre = new MapPos(minimap.Map.Width / 2, minimap.Map.Height / 2);
        int type = minimap.Symbols.TypeOf(ClientEntry.Beacon);
        var on = new Control { Name = "beacons", Material = minimap.SymbolMask };
        on.Draw += () => minimap.DrawSymbol(on, type, centre, 1f);
        return canvas = on;
    }

    public void SourceChanged() => canvas?.QueueRedraw();
}

/// <summary>
/// The map's exploration as the source below it gives it, and a disc of <see cref="Radius"/> cells around the map's centre
/// explored besides; it follows the players the source below follows.
/// </summary>
public sealed class CentreRevealed(IExplorationSource? below, MapRenderer renderer) : IExplorationSource
{
    /// <summary>The disc's radius in cells.</summary>
    public const int Radius = 12;

    public bool IsExplored(int x, int y)
    {
        if (below?.IsExplored(x, y) ?? true) return true;
        if (renderer.Map is not { } shown) return false;
        int dx = x - shown.Map.Width / 2, dy = y - shown.Map.Height / 2;
        return dx * dx + dy * dy <= Radius * Radius;
    }

    public bool Follows(int player) => below?.Follows(player) ?? false;
}
