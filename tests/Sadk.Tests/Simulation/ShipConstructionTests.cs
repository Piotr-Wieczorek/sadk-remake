using Core.Game.Navy;
using Core.Game.Rendering.Characters;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A ship on the slipway as the original draws it (Renderer/Characters/ShipConstruction.cs, ShipFeed.cs; animation-models.md
/// §3.17, navy.md §3.3): the frame's stage from <c>remainingFrame</c> (<c>Ship::GetFrameSubsetStart</c> S 006a4c20), the hull's
/// fade value <c>1 − remainingMain</c> eased over the tick (<c>Ship::Update</c> S 006a54c0, <c>UpdateVisuals</c> S 006a5cc0) and
/// its clip plane (<c>Ship::BeginRender</c> S 006a4ae0), until the ship is finished.
/// </summary>
public sealed class ShipConstructionTests
{
    // the shipped frame (PV_R_Ship01ConstructionSite.KEX) has 47 meshes named "0" .. "46"
    const int Subsets = 47;

    [Fact]
    public void TheFrameGrowsWithTheFramePhase()
    {
        // k = toInt((1 − remainingFrame) · n + 0.5), the difference a float32 (S 006a4c20)
        Assert.Equal(0, ShipConstruction.FrameStage(Subsets, 1f));
        Assert.Equal(0, ShipConstruction.FrameStage(Subsets, 0.99f));     // 0.47 + 0.5 → 0
        Assert.Equal(1, ShipConstruction.FrameStage(Subsets, 0.98f));     // 0.94 + 0.5 → 1
        Assert.Equal(24, ShipConstruction.FrameStage(Subsets, 0.5f));     // 23.5 + 0.5 → 24
        Assert.Equal(Subsets, ShipConstruction.FrameStage(Subsets, 0f));
        // the shipped visit in the frame phase adds 31 / 120 (navy.md §3.3): 12, 24, 36, then the whole frame
        float r = 1f;
        var stages = new List<int>();
        for (int visit = 0; visit < 4; visit++)
        {
            for (int stroke = 0; stroke < 31; stroke++)
            {
                r -= 1f / 120f;
                if (r < 0f) r = 0f;
            }
            stages.Add(ShipConstruction.FrameStage(Subsets, r));
        }
        Assert.Equal(new[] { 12, 24, 36, 47 }, stages);
        Assert.Equal(0, ShipConstruction.FrameStage(0, 0.5f));
    }

    [Fact]
    public void TheHullRisesBehindItsClipPlane()
    {
        // the fade value: 0 through the frame phase, 1 − remainingMain after it
        Assert.Equal(0f, ShipConstruction.Clip(1f));
        Assert.Equal(0.75f, ShipConstruction.Clip(0.25f));
        // the plane: min + (size − 0.1) · clip / 0.9 (S 006a4ae0), here a hull from −1 to 3 at scale 1
        Assert.Equal(-1f, ShipConstruction.CutHeight(-1f, 4f, 1f, 0f));
        Assert.Equal(2.9f, ShipConstruction.CutHeight(-1f, 4f, 1f, 0.9f), 5);
        Assert.Equal(-1f + 3.9f / 0.9f, ShipConstruction.CutHeight(-1f, 4f, 1f, 1f), 5);
        // a scaled model: the plane in model units, (2 · 4 − 0.1) · 0.5 / (0.9 · 2) above the bottom
        Assert.Equal(-1f + 7.9f * 0.5f / 1.8f, ShipConstruction.CutHeight(-1f, 4f, 2f, 0.5f), 5);
        // the instance value keeps the slipway (below 0) apart from rest (1) and way (2)
        Assert.Equal(-1f, ShipConstruction.InstanceValue(0f));
        Assert.Equal(-1.5f, ShipConstruction.InstanceValue(0.5f));
        Assert.Equal(-2f, ShipConstruction.InstanceValue(1f));
        // eased over the tick after the write
        Assert.Equal(0.25f, ShipConstruction.Ease(0f, 0.5f, 0.5f));
        Assert.Equal(0.5f, ShipConstruction.Ease(0f, 0.5f, 3f));
    }

    [Fact]
    public void TheFrameMeshesMergeInTheirNumbersOrder()
    {
        // CMesh::LoadMergedFromKFile S 0076d3d0: the mesh named "0", then "1", ...; the file order without such names
        Assert.Equal(new[] { 2, 4, 3 }, ShipConstruction.SubsetOrder(new[] { "14", "15", "0", "2", "1" }));
        Assert.Equal(new[] { 0, 1, 2 }, ShipConstruction.SubsetOrder(new[] { "a", "b", "c" }));
    }

    sealed class Hulls : ICharacterTarget
    {
        public readonly Dictionary<long, float> Values = new();
        public readonly Dictionary<long, (double? Tick, double Offset)> Times = new();
        public bool Add(long id, CharacterSpec spec, int tick, CharacterPose pose) => true;
        public bool Sample(long id, int tick, CharacterPose pose) => true;
        public bool Play(long id, ClipRequest clip) => true;
        public bool SetInstanceValue(long id, float value) { Values[id] = value; return true; }
        public bool SetInstanceTime(long id, double? tick, double offset) { Times[id] = (tick, offset); return true; }
        public bool Remove(long id) => true;
    }

    sealed class Frames : IShipFrameTarget
    {
        public readonly Dictionary<long, int> Stage = new();
        public readonly List<long> Added = new(), Removed = new();
        public readonly Dictionary<long, float> Phase = new();
        public int Add(long id, string type, CharacterPose pose, float phase) { Added.Add(id); Stage[id] = 0; Phase[id] = phase; return Subsets; }
        public void SetStage(long id, int stage) => Stage[id] = stage;
        public void Remove(long id) { Removed.Add(id); Stage.Remove(id); }
    }

    static void Step(World world, ShipFeed feed)
    {
        world.BeginTick();
        world.UpdateSystems();
        // as the tick driver: the motion samples and the render inputs' announcements, then the tick's events
        var motion = new List<MotionSample>();
        world.CollectMotion(motion);
        var events = world.TakeEvents().ToArray();
        feed.Apply(new TickRecord(world.Tick, false, events, null, world.Tick, motion.ToArray()));
    }

    [Fact]
    public void AShipOnTheSlipwayShowsItsFrameAndRisingHullUntilFinished()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var hulls = new Hulls();
        var frames = new Frames();
        var feed = new ShipFeed(hulls, p => new Godot.Vector3(p.X, 0, p.Y), -12.5f, frames);
        feed.Apply(new TickRecord(-1, false, world.TakeEvents().ToArray(), null, -1));
        Step(world, feed);
        var navy = world.System<NavySystem>();
        var harbour = navy.HarbourById(new EntityId(155019))!;
        var ship = navy.CreateShipAtPlacement(0, harbour.Exits[0].Cell, harbour.Cell);
        long id = ship.Id.Value;
        Step(world, feed);
        // on the slipway: the frame shown at stage 0, the hull cut to nothing (clip 0, the value −1)
        Assert.True(feed.IsUnfinished(id));
        Assert.Contains(id, frames.Added);
        Assert.Equal(0, frames.Stage[id]);
        Assert.Equal(-1f, hulls.Values[id]);
        // the swell's phase stands on the slipway (no tick: the shader reads it at time 0), the frame lifted by it
        Assert.Equal(((double?)null, ShipSwell.Offset(feed.PhaseOf(id))), hulls.Times[id]);
        Assert.Equal(feed.PhaseOf(id), frames.Phase[id]);
        Assert.Equal(0.06f, ShipFrames.Lift(0));
        Assert.Equal((MathF.Sin(ShipSwell.Step) + 1) * 0.06f, ShipFrames.Lift(ShipSwell.Step));
        // the frame phase: the stage follows remainingFrame, the hull stays cut
        Shipyards.AddWork(ship, 0.5f);
        Step(world, feed);
        Assert.Equal(24, frames.Stage[id]);
        Assert.Equal(24, feed.StageOf(id));
        Assert.Equal(0f, feed.ClipOfHull(id));
        Shipyards.AddWork(ship, 0.5f);
        Step(world, feed);
        Assert.Equal(Subsets, frames.Stage[id]);
        // the main phase: the fade value 1 − remainingMain, eased from the previous tick's over the tick after the write
        Shipyards.AddWork(ship, 0.4f);
        Step(world, feed);
        Assert.Equal(0.4f, feed.ClipOfHull(id), 5);
        feed.Frame(world.Tick, 0.5f);
        Assert.Equal(-1.2f, hulls.Values[id], 5);
        feed.Frame(world.Tick, 1f);
        Assert.Equal(-1.4f, hulls.Values[id], 5);
        // a later picture tick holds the last value
        feed.Frame(world.Tick + 1, 0.1f);
        Assert.Equal(-1.4f, hulls.Values[id], 5);
        // finished (!Ship constructed): the frame goes, the hull is whole and rocks with the swell (it sets out for an
        // anchorage at once: the swell of way)
        Shipyards.AddWork(ship, 1f);
        Step(world, feed);
        Assert.True(ship.Finished);
        Assert.False(feed.IsUnfinished(id));
        Assert.Contains(id, frames.Removed);
        Assert.Equal(feed.ClipOf(id) == "move" ? 2f : 1f, hulls.Values[id]);
        Assert.Equal(-1, feed.StageOf(id));
        // launched: the phase advances from this tick on
        Assert.Equal(((double?)world.Tick, ShipSwell.Offset(feed.PhaseOf(id))), hulls.Times[id]);
    }
}
