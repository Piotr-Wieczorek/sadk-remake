using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The scene's effect callbacks in a match (sadk-resurrected docs/sim/particles.md §3.13; docs/remake/renderer.md §16): the
/// world's events of the published tick records start the original's effects through the renderer's particles
/// (<see cref="IParticles"/>), on the places of its buildings and characters (<see cref="IBuildingPlaces"/>,
/// <see cref="ICharacterPlaces"/>).
/// <list type="bullet">
/// <item><description><see cref="SacrificeState"/> (callback slots +0xa0..+0xb4, <c>S2CG::Scene</c> S 00681850..S 00681930): the
/// sacrifice building plays one movie at a time (<c>SacrificeBuilding +0x218</c>): the definition's <c>gfxName</c> while a
/// sacrifice runs, <c>sacrificeResearchGfx</c> while a research runs, <c>sacrificeWaitForGoodsGfx</c> while an order collects
/// its goods; the end of each stops it.</description></item>
/// <item><description><see cref="SacrificeEffectApplied"/> (slots +0xb8..+0xc4): the definition's <c>buffGfxName</c> on the
/// subject: a movie on the sinking ship, the healed soldier and the revealed building, a particle one-shot of that name at a
/// revealed harbour's cell when the viewing player has explored it.</description></item>
/// <item><description><see cref="StrikeLanded"/> (slot +0x30, <c>Scene::OnFightStrike</c> S 006835e8): <c>HitDamage</c> at the
/// striker.</description></item>
/// <item><description><see cref="ProjectileAdded"/> and <see cref="ProjectileEnded"/>: a projectile's <c>flightPFX</c> along its
/// arc and, for a catapult stone, its <c>impactPFX</c> and <c>impactSound</c> where it lands (<see cref="ProjectileFlight"/>; in
/// the shipped data the catapult stone's <c>BoulderFly</c>, <c>BoulderHit</c> and <c>catapult impact</c>).</description></item>
/// <item><description>The building buffs of <c>Building::Update</c> S 006abcf0 (<see cref="BuildingBuffs"/>): each building's
/// tests as the simulation made them against the owners' modifier tables, from its render inputs
/// (<see cref="BuildingRenderInputsChanged"/>), applied once per frame with the frame's last record.</description></item>
/// </list>
/// Everything comes with the tick records (docs/remake/sim-boundary.md §4.4); the effects read nothing of the world but the
/// explored state of a cell, which <see cref="Explored"/> answers from the grid mirror.
/// </summary>
public sealed class SceneEffects
{
    /// <summary>
    /// The movie of an order collecting its goods (<c>SacrificeBuilding::StartWaitForGoodsEffect</c> S 006ad050, string
    /// S 007fa8bc).
    /// </summary>
    public const string WaitForGoodsMovie = "sacrificeWaitForGoodsGfx";

    /// <summary>
    /// The movie of a research (<c>SacrificeBuilding::StartResearchEffect</c> S 006acf70, string S 007fa8a4).
    /// </summary>
    public const string ResearchMovie = "sacrificeResearchGfx";

    /// <summary>
    /// The effect of a strike (<c>Scene::OnFightStrike</c> S 006835e8, string S 007f9254).
    /// </summary>
    public const string StrikeEffect = "HitDamage";

    sealed class Site(int buffs)
    {
        public bool Scaffold, Upgrading;
        // the building's buff tests as the records last gave them (BuildingRenderInputs.Buffs)
        public BuildingBuffState Tests;
        public readonly IEffectHandle?[] Buffs = new IEffectHandle?[buffs];
    }

    /// <summary>
    /// The effects of the match's building buffs by their places (<see cref="BuildingBuffs.EffectsOf"/>; the bits of
    /// <see cref="BuildingBuffState"/>).
    /// </summary>
    public required string[] BuffEffects { get; init; }

    sealed class Flight
    {
        public required ProjectileAdded Added;
        public required ProjectileLook Look;
        public required Vector3 Start;
        public IEffectHandle? Trail;
    }

    readonly MapRenderer renderer;
    readonly MapGeometry geometry;
    readonly double tickSeconds;
    readonly Dictionary<long, IMovieHandle> sacrificeMovies = new();
    readonly Dictionary<long, SacrificeDef> running = new();
    readonly Dictionary<long, Site> sites = new();
    readonly Dictionary<long, Flight> flights = new();
    ProjectileLooks? projectileLooks;
    int movies, strikes, buffs;

    /// <param name="renderer">the renderer showing the map, whose services (renderer.md §2.2) show the effects</param>
    /// <param name="geometry">the shown map's geometry</param>
    /// <param name="tickSeconds">the tick length (the back-dating of a movie, time info +8)</param>
    public SceneEffects(MapRenderer renderer, MapGeometry geometry, double tickSeconds)
    {
        this.renderer = renderer;
        this.geometry = geometry;
        this.tickSeconds = tickSeconds;
        // made once the map is shown, when the layers have offered their services
        Particles = renderer.Services.Get<IParticles>();
        Buildings = renderer.Services.Get<IBuildingPlaces>();
        Characters = renderer.Services.Get<ICharacterPlaces>();
    }

    /// <summary>
    /// Whether the viewing player has explored a cell, from the grid mirror the records' patches keep (a revealed harbour's
    /// effect plays only on an explored cell); unset: nowhere.
    /// </summary>
    public Func<MapPos, bool>? Explored { get; set; }

    IParticles? Particles { get; }
    IBuildingPlaces? Buildings { get; }
    ICharacterPlaces? Characters { get; }

    /// <summary>
    /// The events of one published record, in order, then the building buffs (with the frame's last record, <see cref="TickRecord.MoreFollow"/>).
    /// </summary>
    public void Apply(TickRecord record)
    {
        foreach (var e in record.Events.Span) Apply(e, record.Tick);
        // the buffs as the frame's ticks left them: once per frame, with its last record
        if (record.Tick >= 0 && !record.MoreFollow) UpdateBuffs();
    }

    void Apply(SimEvent e, int tick)
    {
        switch (e)
        {
            case BuildingAdded a when a.Type?.Definition is BuildingDef:
                Remove(a.Id.Value);
                sites[a.Id.Value] = new Site(BuffEffects.Length) { Scaffold = a.RemainingA > 0 || a.RemainingB > 0 };
                break;
            case ConstructionChanged c when sites.TryGetValue(c.Id.Value, out var s):
                s.Scaffold = c.RemainingA > 0 || c.RemainingB > 0;
                break;
            case BuildingCompleted c when sites.TryGetValue(c.Id.Value, out var s):
                s.Scaffold = false;
                break;
            case UpgradeStarted u when sites.TryGetValue(u.Id.Value, out var s):
                s.Upgrading = true;
                break;
            case UpgradeCancelled u when sites.TryGetValue(u.Id.Value, out var s):
                s.Upgrading = false;
                break;
            case BuildingRenderInputsChanged i when sites.TryGetValue(i.Building.Value, out var s):
                s.Tests = i.Inputs.Buffs;
                break;
            case EntityRemoved r when r.Kind == EntityKind.Building:
                Remove(r.Id.Value);
                break;
            case SacrificeState s:
                OnSacrificeState(s, tick);
                break;
            case SacrificeEffectApplied a:
                OnSacrificeEffect(a);
                break;
            case StrikeLanded k:
                OnStrike(k);
                break;
            case ProjectileAdded p:
                OnLaunch(p, tick);
                break;
            case ProjectileEnded p:
                OnImpact(p);
                break;
        }
    }

    // the building goes: its buffs and its movie with it (their handles are members of the building object)
    void Remove(long id)
    {
        if (sites.Remove(id, out var s))
            foreach (var b in s.Buffs) Particles?.Stop(b, immediate: true);
        if (sacrificeMovies.Remove(id, out var m)) Particles?.StopMovie(m);
    }

    // ── sacrifices (S 00681850, S 00681890, S 006818d0, S 00681900, S 00681930) ─────────────────────────────────────────────

    void OnSacrificeState(SacrificeState s, int tick)
    {
        long b = s.Building.Value;
        var def = s.Definition?.Definition as SacrificeDef;
        switch (s.State)
        {
            case SacrificeStateKind.Started:
                if (def is null) return;
                running[s.Sacrifice.Value] = def;
                // StartSacrificeEffect S 006acf10: back-dated by duration − remaining ticks, so a movie re-attached after a load
                // stays in phase; the event carries the ticks left when it was announced
                int remaining = s.RemainingTicks >= 0 ? s.RemainingTicks : def.Duration;
                PlayAtBuilding(b, def.GfxName, remaining, def.Duration);
                break;
            case SacrificeStateKind.ResearchStarted:
                if (def is null) return;
                // StartResearchEffect S 006acf70 passes (researchDuration − start, researchDuration): the movie is back-dated by the
                // research's start tick itself, so its keyframes with a duration are past their end and never play (the ignite
                // sound) and the rest start at once. The research starts in the tick that raises the state.
                PlayAtBuilding(b, ResearchMovie, def.ResearchDuration - tick, def.ResearchDuration);
                break;
            case SacrificeStateKind.Ordered:
                PlayAtBuilding(b, WaitForGoodsMovie, 0, 0);
                break;
            case SacrificeStateKind.Removed:
                running.Remove(s.Sacrifice.Value);
                StopAtBuilding(b);
                break;
            case SacrificeStateKind.ResearchEnded:
            case SacrificeStateKind.OrderEnded:
                StopAtBuilding(b);
                break;
        }
    }

    // SacrificeBuilding::StartEffect S 006ace00: the old movie stops, the new one starts back-dated
    void PlayAtBuilding(long building, string movie, int startTick, int endTick)
    {
        StopAtBuilding(building);
        if (Particles is not { } particles || Buildings is not { } layer || layer.Node(building) is not { } node) return;
        double start = EffectMovieTiming.StartTime(renderer.Clock.Game, startTick, endTick, tickSeconds);
        if (particles.Play(movie, node, link => layer.LinkTransform(building, link) ?? Transform3D.Identity, start) is { } play)
        {
            sacrificeMovies[building] = play;
            movies++;
        }
    }

    void StopAtBuilding(long building)
    {
        if (sacrificeMovies.Remove(building, out var m)) Particles?.StopMovie(m);
    }

    // slots +0xb8 (Scene::AddShipEffectInstance S 0067f3b0), +0xbc (OnSacrificeAppliedToSettler S 006819a0), +0xc0
    // (OnSacrificeAppliedToCell S 00681fd0), +0xc4 (OnBuildingRevealedBySacrifice S 00681960): the sacrifice definition's
    // buffGfxName (+0x3c)
    void OnSacrificeEffect(SacrificeEffectApplied a)
    {
        if (Particles is not { } particles) return;
        var def = running.GetValueOrDefault(a.Sacrifice.Value) ?? a.Definition?.Definition as SacrificeDef;
        if (def is null) return;
        string name = def.BuffGfxName;
        long id = a.Subject.Value;
        switch (a.Kind)
        {
            case SacrificeEffectKind.SinkShip:
            case SacrificeEffectKind.HealUnit:
                // a movie on the character's model, placed in world space at its link when each keyframe starts
                if (Characters is not { } characters || characters.Position(id) is null) return;
                if (particles.Play(name, null, link => CharacterLink(characters, id, link)) is not null) movies++;
                break;
            case SacrificeEffectKind.RevealBuilding:
                // Building::AddAttachment: a movie of its own beside the sacrifice movie
                if (Buildings is not { } layer || layer.Node(id) is not { } node) return;
                if (particles.Play(name, node, link => layer.LinkTransform(id, link) ?? Transform3D.Identity) is not null) movies++;
                break;
            case SacrificeEffectKind.RevealNavyObject:
                // a particle effect named like the movie (looked up without regard to case: "explore" is Explore.pfx), at the
                // cell, only when the viewing player has explored it
                if (a.Cell.IsNone || Explored?.Invoke(a.Cell) != true) return;
                particles.OneShot(name, geometry.CellCenter(a.Cell));
                break;
        }
    }

    // a character's link in world space, position and rotation (GetWorldRotationAndPosition S 006c6a60: the bone's node matrix
    // times the character's matrix): the bone's pose of this frame, else the character's own transform, else its sample
    // [inferred: a character not drawn has no posed bones; its latest sample's position, unturned]
    static Transform3D CharacterLink(ICharacterPlaces characters, long id, string? link)
    {
        int bone = string.IsNullOrEmpty(link) ? -1 : characters.BoneIndex(id, link);
        if (characters.TryAttachment(id, bone, out var world)) return world;
        return new Transform3D(Basis.Identity, characters.Position(id) ?? Vector3.Zero);
    }

    // ── fights (S 006835e8) ───────────────────────────────────────────────────────────────────────────────────────────────

    // HitDamage at the striker's drawn position (CCharacterMgr's object of the attacker, gfx +0x84 → +0x58), turned towards the
    // target vertex (a billboard effect, so the turn shows nothing); started and let go at once
    void OnStrike(StrikeLanded k)
    {
        if (Particles is not { } particles || !k.Attacker.IsValid || Characters?.Position(k.Attacker.Value) is not { } sampled) return;
        // drawn: the character's own transform this frame (bone -1), else its latest sample
        var at = Characters.TryAttachment(k.Attacker.Value, -1, out var drawn) ? drawn.Origin : sampled;
        if (particles.OneShot(StrikeEffect, at) is not null) strikes++;
    }

    // ── projectiles (S 006a3a40, S 006a3af0) ─────────────────────────────────────────────────────────────────────────────

    // Projectile::Launch: the flight effect (flightPFX) starts at the launch point and follows the arc to the target point
    void OnLaunch(ProjectileAdded p, int tick)
    {
        projectileLooks ??= ProjectileLooks.Parse(renderer.Context.Document(ProjectileLooks.File));
        if (projectileLooks.Of(p.ProjectileType) is not { } look
            || look.FlightEffect is null && look.ImpactEffect is null && look.ImpactSound is null) return;
        var start = SourcePoint(p);
        var flight = flights[p.Id.Value] = new Flight { Added = p, Look = look, Start = start };
        if (look.FlightEffect is null || Particles is not { } particles) return;
        var path = ProjectileFlight.Launch(start, TargetPoint(p, start), p.ImpactTick - tick, p.ProjectileType);
        double launched = renderer.Clock.Game;
        flight.Trail = particles.Start(look.FlightEffect, null, start);
        particles.Follow(flight.Trail, now => path.At((float)(now - launched)));
    }

    // Scene::OnShipFxEnded S 0067f340 (callback +0x9c): only a catapult stone (the logic projectile's type +0x10 = 1) gets
    // Projectile::OnImpact S 006a3af0, the impact effect (impactPFX) once at the target point and the impact sound
    // (impactSound) there, then the flight effect is released; the other types are removed at once
    void OnImpact(ProjectileEnded p)
    {
        if (!flights.Remove(p.Id.Value, out var f)) return;
        if (f.Added.ProjectileType == (int)ProjectileType.CatapultStone)
        {
            var at = TargetPoint(f.Added, f.Start);
            if (f.Look.ImpactEffect is { } impact) Particles?.OneShot(impact, at);
            if (Sounds is { } sounds) sounds.Play(sounds.IdOf(f.Look.ImpactSound), at);
        }
        Particles?.Stop(f.Trail, immediate: true);
    }

    /// <summary>
    /// The projectiles' impact sounds; the renderer's mod set through the run's audio unless set before.
    /// </summary>
    public Audio.WorldSounds? Sounds
    {
        get => worldSounds ??= Audio.WorldSounds.Of(renderer.Context);
        set => worldSounds = value;
    }

    Audio.WorldSounds? worldSounds;

    // where the projectile leaves [known]: Projectile::ctor S 006a3720 takes its owner link's matrix (the owner's vftable slot 0),
    // Projectile::Update S 006a3400 keeps following it until the launch, and Projectile::Launch S 006a3a40 starts the flight at
    // its translation. The owner is a soldier's projectile template (CCharacter vslot 0x24, launched at once by
    // Scene::OnProjectileSourceSet S 006817a0) or a catapult's link (+0x21c, made when its shoot clip starts,
    // CatapultBuilding::PlayOneShotAnimation S 006d6510, and launched by CatapultBuilding::Update S 006d6000 when the arm reaches
    // its limit). [TODO] S 006a3a40: those link matrices (and the catapult's arm) are not drawn; the source building's box
    // centre or the shooter's position stand in, else the projectile's own fine position
    Vector3 SourcePoint(ProjectileAdded p)
    {
        if (p.Source.IsValid && Buildings?.WorldBounds(p.Source.Value) is { } box) return box.GetCenter();
        if (p.Source.IsValid && Characters?.Position(p.Source.Value) is { } c) return c;
        return geometry.Vertex(p.FinePos.X, p.FinePos.Y);
    }

    // Projectile::GetTargetWorldPos S 006a3890: a building or a character by its box (ComputeImpactPoint), else the cell
    Vector3 TargetPoint(ProjectileAdded p, Vector3 start)
    {
        if (p.Target.IsValid && Buildings?.WorldBounds(p.Target.Value) is { } box) return ProjectileFlight.ImpactPoint(box, start);
        if (p.Target.IsValid && Characters?.Position(p.Target.Value) is { } c) return c;
        return geometry.CellCenter(p.TargetCell);
    }

    // ── building buffs (S 006abcf0) ───────────────────────────────────────────────────────────────────────────────────────

    void UpdateBuffs()
    {
        if (Particles is not { } particles || Buildings is not { } layer) return;
        foreach (var (id, s) in sites)
        {
            if (s.Scaffold || s.Upgrading || layer.Node(id) is not { } node) continue;
            var tests = s.Tests;
            for (int i = 0; i < s.Buffs.Length; i++)
            {
                if (tests[i] is not { } runs) continue;
                var e = s.Buffs[i];
                bool live = e is { Alive: true, Emits: true };
                if (runs && !live)
                {
                    s.Buffs[i] = particles.Start(BuffEffects[i], node, Vector3.Zero);
                    if (s.Buffs[i] is not null) buffs++;
                }
                else if (!runs && e is not null)
                {
                    particles.Stop(e, immediate: true);
                    s.Buffs[i] = null;
                }
            }
        }
    }

    /// <summary>
    /// A line for the renderer's report.
    /// </summary>
    public string Summary => $"scene effects: {movies} movies, {strikes} strikes, {buffs} buffs started; {sacrificeMovies.Count} sacrifice movies playing";
}
