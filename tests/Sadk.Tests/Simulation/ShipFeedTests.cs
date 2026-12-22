using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Rendering.Characters;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The ship feed (Renderer/Characters/ShipFeed.cs; animation-models.md §3.17) on MP_6P_ship_ahoi: a ship of the simulation
/// appears in the character layer's ship family with its owner's tribe and colour, follows its motion samples on the water
/// level turned a quarter beyond its step, plays idle / move with the swell of rest / way, sink once when it sinks, and goes
/// when the ship goes.
/// </summary>
public sealed class ShipFeedTests
{
    const string Map = "MP_6P_ship_ahoi";
    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051);
    const float WaterY = -12.5f;

    sealed class Recorder : ICharacterTarget
    {
        public readonly Dictionary<long, CharacterSpec> Added = new();
        public readonly List<(long Id, int Tick, CharacterPose Pose)> Samples = new();
        public readonly List<(long Id, ClipRequest Clip)> Clips = new();
        public readonly Dictionary<long, float> Values = new();
        public readonly Dictionary<long, (double? Tick, double Offset)> Times = new();
        public readonly List<long> Removed = new();

        public bool Add(long id, CharacterSpec spec, int tick, CharacterPose pose) => Added.TryAdd(id, spec);
        public bool Sample(long id, int tick, CharacterPose pose) { Samples.Add((id, tick, pose)); return true; }
        public bool Play(long id, ClipRequest clip) { Clips.Add((id, clip)); return true; }
        public bool SetInstanceValue(long id, float value) { Values[id] = value; return true; }
        public bool SetInstanceTime(long id, double? tick, double offset) { Times[id] = (tick, offset); return true; }
        public bool Remove(long id) { Removed.Add(id); return Added.Remove(id); }
    }

    static Godot.Vector3 Vertex(FinePos p) => new(p.X, 99f, p.Y);

    static void Step(World world, ShipFeed feed, int n = 1)
    {
        var motion = new List<MotionSample>();
        for (int i = 0; i < n; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            // as the tick driver: the motion samples and the render inputs' announcements, then the tick's events
            motion.Clear();
            world.CollectMotion(motion);
            var events = world.TakeEvents().ToArray();
            feed.Apply(new TickRecord(world.Tick, false, events, null, world.Tick, motion.ToArray()));
        }
    }

    [Heavy]
    [Fact]
    public void TheShipFeedShowsShips()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(Map));
        var target = new Recorder();
        var feed = new ShipFeed(target, Vertex, WaterY);
        var start = world.TakeEvents().ToArray();
        feed.Apply(new TickRecord(-1, false, start, null, -1));
        var owner = start.OfType<PlayerAdded>().First(p => p.Index == 0);
        var navy = world.System<NavySystem>();
        Step(world, feed);
        var home = navy.HarbourById(HomeHarbour)!;
        world.System<MapSystem>().AddTerritorySource(navy.HarbourById(FarHarbour)!.Cell, 4, 0, true);
        Step(world, feed);
        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        long id = ship.Id.Value;
        // made between two ticks: as the host after a gap's commands, the announcements and then the gap's record
        world.AnnounceRenderInputs();
        feed.Apply(new TickRecord(world.Tick, true, world.TakeEvents().ToArray(), null, world.Tick));
        // added in the ship family with the owner's tribe name (ships.xml <Ship tribe>) and colour, idle, at rest
        Assert.Equal(1, feed.Count);
        var spec = target.Added[id];
        Assert.Equal(CharacterFamily.Ship, spec.Family);
        Assert.Equal((owner.Tribe!.Definition as TribeDef)!.Name, spec.Type);
        Assert.Equal(owner.Colour, spec.Owner);
        // its height is its family's to decide (CoreGameShipClass: the samples' own)
        Assert.Null(spec.FollowGround);
        Assert.Equal("idle", target.Clips.First(c => c.Id == id).Clip.Clip);
        // the feed's first ship has the swell phase 0, its advance starting at the tick it came (offset 0 within the period)
        Assert.Equal(0f, feed.PhaseOf(id));
        Assert.Equal(((double?)world.Tick, 0.0), target.Times[id]);
        // the ship sails to an anchorage (and later takes up ferry service): move, the swell of way, samples on the water turned a
        // quarter beyond the step
        for (int i = 0; i < 2000 && feed.ClipOf(id) != "move"; i++) Step(world, feed);
        Assert.Equal("move", feed.ClipOf(id));
        Assert.Equal(2f, target.Values[id]);
        var (_, _, pose) = target.Samples.Last(s => s.Id == id);
        Assert.Equal(WaterY, pose.Position.Y);
        var m = ship.Movement;
        // the yaw turns toward the step's hex direction (the yaw table) by at most 0.43982297 per tick, and is drawn a quarter
        // turn further
        var turn = feed.TurnOf(id)!.Value;
        Assert.Equal(CharacterTurn.HexYaw(HexGrid.DirectionTo(m.Cell, m.Next)), turn.Target, 5);
        Assert.Equal(turn.Current + ShipFeed.YawOffset, pose.Heading, 5);
        Assert.True(MathF.Abs(turn.Current - turn.Previous) <= CharacterTurn.Step);

        // docked: idle again with the swell of rest
        for (int i = 0; i < 3000 && ship.State != ShipStates.WaitForPassengers; i++) Step(world, feed);
        Assert.Equal("idle", feed.ClipOf(id));
        Assert.Equal(1f, target.Values[id]);
        Assert.Contains(target.Clips, c => c.Id == id && c.Clip is { Clip: "move", Once: false });
        // sinking (ship states 6, 7): the sink clip, played once and held
        navy.ScheduleSinkingNoDelay(ship);
        for (int i = 0; i < 20 && feed.ClipOf(id) != "sink"; i++) Step(world, feed);
        Assert.Equal(ShipStates.Sinking, ship.State);
        Assert.Equal(new ClipRequest("sink", world.Tick, true), target.Clips.Last(c => c.Id == id).Clip);
        // removed with the ship
        navy.EraseShip(ship.Id);
        Step(world, feed);
        Assert.Equal(0, feed.Count);
        Assert.Contains(id, target.Removed);
    }

    // ── the swell's phase (S2CG::Ship +0x74) ────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void EveryShipStartsTheSwellAtTheGlobalWhichAdvancesByTwoSeventhsOfPi()
    {
        // the constructor S 006a5222: phase = global (S 0088d9b0, 0 at first); global += float π × double 2/7, at 24-bit precision
        Assert.Equal(0.89759797f, ShipSwell.Step);
        Assert.Equal(BitConverter.SingleToInt32Bits(0.89759797f), BitConverter.SingleToInt32Bits(ShipSwell.Step));
        var seeds = new ShipSwell();
        var phases = Enumerable.Range(0, 6).Select(_ => seeds.Take()).ToArray();
        Assert.Equal(new[] { 0f, 0.89759797f, 1.7951959f, 2.6927938f, 3.5903919f, 4.48799f }, phases);
        // the advance per second: 0.25 × 2π (S 007e5df8, S 00882840), so the shader's phase (t − start) × π/2 repeats after the
        // 200 s period, and the offset puts the phase at the start: Rate × (0 − offset) ≡ phase (mod 100π)
        Assert.Equal(Math.PI / 2, ShipSwell.Rate, 6);
        foreach (float phase in phases)
        {
            double offset = ShipSwell.Offset(phase);
            Assert.InRange(offset, 0, ShipSwell.Period);
            double shown = ShipSwell.Rate * (ShipSwell.Period - offset) % (100 * Math.PI);
            Assert.Equal(phase, shown, 4);
        }
    }

    [Fact]
    public void TheFeedHandsEachShipTheNextPhaseInTheOrderTheyCome()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(Map));
        var target = new Recorder();
        var seeds = new ShipSwell();
        seeds.Take();
        var feed = new ShipFeed(target, Vertex, WaterY, swell: seeds);
        feed.Apply(new TickRecord(-1, false, world.TakeEvents().ToArray(), null, -1));
        var navy = world.System<NavySystem>();
        var home = navy.HarbourById(HomeHarbour)!;
        var a = navy.CreateShip(0, home.Exits[0].Cell);
        var b = navy.CreateShip(0, home.Exits[0].Cell);
        Step(world, feed);
        // a sequence that gave one phase already: the next ones in creation order
        Assert.Equal(ShipSwell.Step, feed.PhaseOf(a.Id.Value));
        Assert.Equal(ShipSwell.Step + ShipSwell.Step, feed.PhaseOf(b.Id.Value));
        Assert.Equal(ShipSwell.Offset(feed.PhaseOf(b.Id.Value)), target.Times[b.Id.Value].Offset);
        Assert.Equal(3 * ShipSwell.Step, seeds.Next, 5);
    }
}
