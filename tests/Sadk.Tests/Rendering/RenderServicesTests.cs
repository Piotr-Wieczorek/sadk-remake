using Sadk.Engine.Mods;
using System.Text.RegularExpressions;
using Core.Game.Rendering.Clips;
using Core.Game.Rendering.FogOfWar;
using Core.Game.Rendering.Particles;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The services a world renderer's layers offer one another (docs/remake/renderer.md §2.2): offered by interface, stacked,
/// given back when an offer or a mod's registration goes; the layers ask for interfaces, never for one another's types, and
/// run on their renderer's clock, not the process clock.
/// </summary>
public sealed class RenderServicesTests
{
    sealed class Fog(bool active) : IFogOfWar
    {
        public bool HasViewer => true;
        public bool Active => active;
        public bool IsExplored(int x, int y) => true;
        public bool ShowsCell(int x, int y) => !Active;
        public bool ShowsBlockOf(int x, int y) => !Active;
    }

    sealed class RevealAll(IFogOfWar? inner) : IFogOfWar
    {
        public readonly IFogOfWar? Inner = inner;
        public bool HasViewer => Inner?.HasViewer ?? false;
        public bool Active => false;
        public bool IsExplored(int x, int y) => true;
        public bool ShowsCell(int x, int y) => true;
        public bool ShowsBlockOf(int x, int y) => true;
    }

    [Fact]
    public void AServiceIsTheLatestOfferAndAWithdrawnOfferGivesThePreviousOneBack()
    {
        var services = new RenderServices();
        Assert.Null(services.Get<IFogOfWar>());
        var layer = new Fog(true);
        services.Provide<IFogOfWar>(layer);
        var over = services.Provide<IFogOfWar>(new Fog(false));
        Assert.False(services.Get<IFogOfWar>()!.Active);
        over.Dispose();
        Assert.Same(layer, services.Get<IFogOfWar>());
        over.Dispose();                                         // twice does nothing
        Assert.Same(layer, services.Get<IFogOfWar>());
        Assert.Equal(new[] { (typeof(IFogOfWar), typeof(Fog)) }, services.Offered);
        services.Clear();                                       // the world goes
        Assert.Null(services.Get<IFogOfWar>());
    }

    [Fact]
    public void AModsRegistrationWrapsTheLayersServiceOfItsWorldKindUntilItIsDisposed()
    {
        var kind = "test.world." + Guid.NewGuid().ToString("N");
        var layer = new Fog(true);
        var registration = TestRegistrar.To.Register(WorldServices.Of(kind), "test.revealAll", ScopeService<WorldRenderer>.Of<IFogOfWar>((_, fog) => new RevealAll(fog)));
        using var keeps = TestRegistrar.To.Register(WorldServices.Of(kind), "test.keeps", ScopeService<WorldRenderer>.Of<IFogOfWar>((_, _) => null));   // null: leaves the one in place
        using var elsewhere = TestRegistrar.To.Register(WorldServices.Of("test.other." + Guid.NewGuid().ToString("N")), "test.elsewhere",
            ScopeService<WorldRenderer>.Of<IFogOfWar>((_, _) => new Fog(false)));

        // a world shown: the layers offer theirs, then the kind's registrations in order
        var services = new RenderServices();
        services.Provide<IFogOfWar>(layer);
        WorldServices.ApplyAll(kind, null!, services);
        var wrapped = Assert.IsType<RevealAll>(services.Get<IFogOfWar>());
        Assert.Same(layer, wrapped.Inner);

        // the mod goes: the next world shown has the layer's service again
        registration.Dispose();
        services.Clear();
        services.Provide<IFogOfWar>(layer);
        WorldServices.ApplyAll(kind, null!, services);
        Assert.Same(layer, services.Get<IFogOfWar>());
    }

    sealed class RecordedParticles : IParticles
    {
        public readonly List<(string Effect, double StartedAt)> Started = new();

        public IEffectHandle? Start(string effect, Godot.Node3D? owner, Godot.Vector3 position, double? startedAt = null) =>
            Start(effect, owner, new Godot.Transform3D(Godot.Basis.Identity, position), startedAt);

        public IEffectHandle? Start(string effect, Godot.Node3D? owner, Godot.Transform3D at, double? startedAt = null)
        {
            Started.Add((effect, startedAt ?? double.NaN));
            return null;
        }

        public IEffectHandle? OneShot(string effect, Godot.Vector3 world) => Start(effect, null, world);
        public void Follow(IEffectHandle? e, Func<double, Godot.Vector3> where) { }
        public void Stop(IEffectHandle? e, bool immediate) { }
        public IMovieHandle? Play(string? movie, Godot.Node3D? owner, Func<string?, Godot.Transform3D> place, double? startTime = null) => null;
        public void StopMovie(IMovieHandle? play) { }
    }

    [Fact]
    public void AClipsParticleEventStartsThroughTheRenderersServiceOnTheClockItRunsOn()
    {
        // a renderer's own clock (a gallery's), far from the process clock
        var clock = new PresentationClock();
        clock.Advance(0, 0, paused: false);
        clock.Advance(40.0, 0.5, paused: false);
        var services = new RenderServices();
        var particles = new RecordedParticles();
        services.Provide<IParticles>(particles);

        // a layer's clip: a smoke event at 1 s of the clip, started from what the renderer offers, ticked with its clock
        using var scope = new Sadk.Engine.Mods.RegistrySet("test");
        ClipEventKinds.Register(scope.For("core.game"));
        var runner = ClipEventRunner.Of(new[] { new AnimationEvent("Particle", 1.0f, 0f, "Smoke", null, null) },
            new ClipEventContext(null, services.Get<IParticles>(), services, kinds: scope.Get(ClipEventKinds.Registry)),
            _ => () => new ClipPlace(null, Godot.Transform3D.Identity))!;
        runner.Tick(clock.Game, 1.5f, 2, allowStart: true);
        var (effect, at) = Assert.Single(particles.Started);
        Assert.Equal("Smoke", effect);
        // dated to its own moment on the renderer's clock: half a clip second late at two clip seconds per second
        Assert.Equal(40.0 - 0.25, at, 9);
    }

    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    /// <summary>
    /// The folders of core.game's map layers and what they share (the clip events, the scene's effects).
    /// </summary>
    static readonly string[] LayerFolders =
    [
        "src/Sadk.Client/Borders", "src/Sadk.Client/Buildings", "src/Sadk.Client/Characters", "src/Sadk.Client/Clips",
        "src/Sadk.Client/Environment", "src/Sadk.Client/FogOfWar", "src/Sadk.Client/Goods", "src/Sadk.Client/Objects",
        "src/Sadk.Client/Particles", "src/Sadk.Client/Streets", "src/Sadk.Client/Terrain", "src/Sadk.Client/Water",
    ];

    /// <summary>
    /// The galleries make a renderer of their own and drive its layers (and count a layer's emitters for their report): they may
    /// look a layer up by its type, as the match does.
    /// </summary>
    static readonly string[] Drivers = ["src/Sadk.Client/Buildings/BuildingGallery.cs", "src/Sadk.Client/Characters/CharacterGallery.cs"];

    static IEnumerable<string> Hits(IEnumerable<string> folders, Regex pattern, string[] allowed)
    {
        var root = Repo();
        foreach (var folder in folders)
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (allowed.Contains(rel)) continue;
                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    var code = lines[i].TrimStart();
                    if (!code.StartsWith("//", StringComparison.Ordinal) && pattern.IsMatch(code)) yield return $"{rel}:{i + 1}: {code}";
                }
            }
    }

    [Fact]
    public void NoLayerLooksAnotherUpByItsType() =>
        Assert.Empty(Hits(LayerFolders, new Regex(@"\.Layer<", RegexOptions.CultureInvariant), Drivers));

    /// <summary>
    /// The interface's reads of the drawn world (the selection, its ring and picture, the hover tooltip, the build mode's picks
    /// and overlay, the minimap's overview) and a mod's camera go through the services, so a mod's layer that serves them
    /// replaces core.game's for the interface too.
    /// </summary>
    [Fact]
    public void TheInterfaceReadsTheLayersThroughTheirServices() =>
        Assert.Empty(Hits(["src/Sadk.Client/Selection", "src/Sadk.Client/Hud", "src/Sadk.Client/BuildMode", "src/Sadk.Client/Minimap",
            "src/Mods/FirstPerson"], new Regex(@"\.Layer<", RegexOptions.CultureInvariant), []));

    /// <summary>
    /// The layers hold the effects and movies they start as the service's handles (<see cref="IEffectHandle"/>,
    /// <see cref="IMovieHandle"/>), never as the particle layer's own classes, so a mod's particle service can give its own.
    /// </summary>
    [Fact]
    public void TheLayersHoldParticleHandles() =>
        Assert.Empty(Hits(LayerFolders.Where(f => !f.EndsWith("/Particles", StringComparison.Ordinal)),
            new Regex(@"\b(EffectEmitter\b(?!\.RotationOf)|MoviePlay\b)", RegexOptions.CultureInvariant), Drivers));

    [Fact]
    public void NoLayerReadsTheProcessClock()
    {
        var hits = Hits([.. LayerFolders, "src/Sadk.Presentation/Rendering"],
                new Regex(@"PresentationClock\.Current\b", RegexOptions.CultureInvariant),
                // the clock itself and its driver
                ["src/Sadk.Presentation/Rendering/PresentationClock.cs"])
            // the renderer's default clock
            .Where(hit => !hit.StartsWith("src/Sadk.Presentation/Rendering/WorldRenderer.cs:", StringComparison.Ordinal)
                          || !hit.EndsWith("public IPresentationClock Clock { get; init; } = PresentationClock.Current;", StringComparison.Ordinal))
            .ToList();
        Assert.Empty(hits);
    }
}
