using System.Text;
using System.Xml.Linq;
using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Rendering;
using Core.Game.Rendering.Characters;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Settings;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// What the original's render logic turns a standing figure toward, measured on a shipped map with the shipped data
/// (MP_2P_steinfjord, player 0): a builder hammering faces its site's entrance (<c>CharacterConstructor::Update</c>
/// S 006c8480, <see cref="ISettlerWorkView.SiteTarget"/>); a worker idling outside its workplace faces its flag (the look-at cell
/// <c>Settler +0x70</c> that <c>IdleOutside</c> sets, <c>CharacterSettler::Update</c> S 006c7640). Each test reports how far
/// the direction of the figure's last step (all the remake's figures showed before: the feed turned only toward steps) lies
/// from the original's target, and checks that the turn of <see cref="CharacterTurn"/> reaches the target within the
/// ticks the figure stands.
/// </summary>
public sealed class FacingTests(ITestOutputHelper output)
{
    const int StonePit = 70354419;

    static XDocument? Document(string path) =>
        MatchKit.Vfs.Find(path) is { } e ? XDocument.Parse(Encoding.Latin1.GetString(MatchKit.Vfs.ReadAllBytes(e)).TrimStart('﻿')) : null;

    // the drawn map's geometry (graphics.xml <Map scaling>), for the world positions FaceTowards reads
    static MapGeometry Geometry(LoadedMap map)
    {
        var settings = GameSettings.Load(name => Document("game/settings/" + name));
        Assert.NotNull(settings.MapScaling);
        return new MapGeometry(map.Map, settings.MapScaling!.Value);
    }

    static void Step(World world)
    {
        world.BeginTick();
        world.UpdateSystems();
        world.TakeEvents();
    }

    // the smaller angle between two yaws
    static float Apart(float a, float b) => MathF.Abs(Mathf.AngleDifference(a, b));

    // a figure's yaw as the feed turns it from what the logic shows each tick: the render logic's target (null: none), then
    // a running step's direction, the wrap, the turn (CharacterEvasion.Motion and UpdateLogic)
    static void Turn(ref CharacterTurn turn, MotionSample m, float? target)
    {
        if (target is { } t)
        {
            turn.Target = t;
            turn.Snap = false;
        }
        bool step = m.Moving && m.From != m.To;
        if (step) turn.Target = CharacterTurn.HexYaw(m.Heading);
        if (!m.Moving || step) turn.Wrap();
        turn.Update();
    }

    [Fact]
    public void ABuilderHammersFacingTheEntranceOfItsSite()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var geometry = Geometry(map);
        var world = MatchKit.Build(map);
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Construction.ConstructionTime: > 0, Size: 7 } d
            && d.Construction.FrameCost.Count > 0 && d.Construction.Cost.Count > 0);
        var def = (BuildingDef)type.Definition;
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        var cell = HexGrid.Spiral(castle.Cell, 7).First(c => HexGrid.Distance(c, castle.Cell) >= 4
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)
            && queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var site = village.BuildingAt(cell)!;
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var settlers = world.System<SettlerSystem>();
        CharacterTurn turn = default;
        bool seen = false;
        int strokes = 0, hammering = 0, turned = 0, wrongBefore = 0;
        float worstBefore = 0;
        for (int i = 0; i < 6000 && site.UnderConstruction; i++)
        {
            Step(world);
            if (settlers.ById(site.Builder) is not Constructor b || !world.TryGet<ISettlerView>(b.Id, out var v)) continue;
            if (!seen)
            {
                turn = CharacterTurn.At(0f);
                seen = true;
            }
            var pos = geometry.Vertex(b.FinePos.X, b.FinePos.Y);
            float? target = null;
            if (b.Timer.Kind == ActionKinds.Work)
            {
                var at = world.View<ISettlerWorkView>()!.SiteTarget(b.Id);
                Assert.Equal(HexGrid.SampleVertex(site.Entrance), at);
                target = CharacterTurn.Towards(pos, geometry.Vertex(at!.Value.X, at.Value.Y));
            }
            Turn(ref turn, v.Motion, target);
            if (target is not { } t) continue;
            hammering++;
            // what the remake drew before: the direction of the builder's last step
            float before = CharacterTurn.HexYaw(v.Motion.Heading);
            if (b.Timer.Remaining == b.Timer.Total)
            {
                strokes++;
                output.WriteLine($"  stroke at tick {world.Tick}: builder at {b.FinePos} ({pos.X:0.0}, {pos.Z:0.0}), last step yaw {before:0.00}, " +
                                 $"toward the entrance {t:0.00}");
                if (Apart(before, t) > MathF.PI / 6) wrongBefore++;
                worstBefore = MathF.Max(worstBefore, Apart(before, t));
            }
            if (MathF.Abs(turn.Current - t) < 1e-5f || Apart(turn.Current, t) < 1e-5f) turned++;
        }
        output.WriteLine($"site {site.Definition.Name} at {site.Cell}, entrance {site.Entrance}: {strokes} strokes over {hammering} ticks; " +
                         $"the last step's direction more than 30° off the entrance at {wrongBefore} strokes (worst {worstBefore * 180 / MathF.PI:0}°); " +
                         $"the turned yaw on the target in {turned} of the {hammering} ticks");
        Assert.False(site.UnderConstruction);
        Assert.True(strokes > 0);
        // a turn takes at most 8 ticks (π / 0.43982297), a stroke lasts constructTime: the yaw is on the target most of the time
        Assert.True(turned >= hammering - 8 * strokes, $"{turned} of {hammering}");
    }

    [Fact]
    public void AnIdleWorkerOutsideFacesTheFlagOfHisWorkplace()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var geometry = Geometry(map);
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } });
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        if (tribe.Buildings.Select(r => r.Entry).FirstOrDefault(e => e?.OriginalId == StonePit)?.Definition is not BuildingDef def) return;
        var resources = world.System<ResourceSystem>();
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        // a stone pit without stone in its radius: its worker finds no work and idles outside (IdleOutside, look-at = its flag)
        var cell = HexGrid.Spiral(castle.Cell, 12).FirstOrDefault(c => HexGrid.Distance(c, castle.Cell) >= 4
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)
            && def.Production.Product.Good?.Entry is { } stone && resources.FindNearestFreeDeposit(c, stone, def.Production.WorkingRadius) is null
            && queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2, MapPos.None);
        if (cell.IsNone) return;
        Assert.True(world.Execute(new PlaceBuilding(StonePit, cell.X, cell.Y), 0).Accepted);
        var pit = village.BuildingAt(cell)!;
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        var settlers = world.System<SettlerSystem>();
        var turns = new Dictionary<EntityId, CharacterTurn>();
        var states = new SortedSet<string>();
        int standing = 0, turned = 0, idles = 0;
        float worstBefore = 0;
        for (int i = 0; i < 4000; i++)
        {
            Step(world);
            var w = settlers.All.OfType<Worker>().FirstOrDefault(x => x.WorkplaceBuilding == pit.Id);
            if (w is null || !world.TryGet<ISettlerView>(w.Id, out var v)) continue;
            if (!turns.TryGetValue(w.Id, out var turn)) turn = CharacterTurn.At(0f);
            var pos = geometry.Vertex(w.FinePos.X, w.FinePos.Y);
            float? target = null;
            if (!v.Motion.Moving && w.LookAt is { X: not -1 } look)
            {
                var at = HexGrid.SampleVertex(look);
                target = CharacterTurn.Towards(pos, geometry.Vertex(at.X, at.Y));
            }
            Turn(ref turn, v.Motion, target);
            turns[w.Id] = turn;
            // IdleOutside S 0077aec0 sets the look-at cell when its second walk ends; it stays through the rest that follows
            if (w.LookAt == village.WorkerJobs.WorkplaceFlagCell(w)) idles++;
            states.Add($"{w.State:x2}/{w.LookAt}");
            if (target is not { } t) continue;
            standing++;
            worstBefore = MathF.Max(worstBefore, Apart(CharacterTurn.HexYaw(v.Motion.Heading), t));
            if (Apart(turn.Current, t) < 1e-5f) turned++;
        }
        output.WriteLine($"stone pit at {cell}: {idles} ticks looking at the flag {village.EntranceFlagCell(pit)}; standing with a " +
                         $"look-at cell {standing} ticks, the last step up to {worstBefore * 180 / MathF.PI:0}° off; the turned yaw on the target in {turned}");
        output.WriteLine("states/look-at seen: " + string.Join(" ", states));
        Assert.True(idles > 0, "the worker never idled outside");
        Assert.True(standing > 0 && turned >= standing - 8);
    }
}
