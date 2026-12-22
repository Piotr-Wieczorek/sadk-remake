using Core.Game.Rendering.Characters;
using Godot;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The record consumers' shortcuts change no result (docs/remake/performance.md §3.5): the character layer's world boxes are
/// Godot's <c>Transform3D * Aabb</c> bit for bit, and the street evasion's figures at rest, whose logic update it skips, end
/// every frame as figures it updates every tick would.
/// </summary>
public sealed class ConsumerShortcutTests
{

    [Fact]
    public void TheCharacterBoxIsGodotsTransformedBoxBitForBit()
    {
        var random = new Random(7);
        float R(float span) => (float)(random.NextDouble() * 2 - 1) * span;
        for (int i = 0; i < 20000; i++)
        {
            var box = new Aabb(new Vector3(R(2), R(2), R(2)), new Vector3(Math.Abs(R(3)), Math.Abs(R(3)), Math.Abs(R(3))));
            // the layer's instance transforms (a turn about y, a uniform scale) and any basis at all
            float s = 0.5f + Math.Abs(R(2));
            var basis = i % 2 == 0
                ? new Basis(Vector3.Up, R(MathF.PI * 2)).Scaled(new Vector3(s, s, s))
                : new Basis(new Vector3(R(2), R(2), R(2)), new Vector3(R(2), R(2), R(2)), new Vector3(R(2), R(2), R(2)));
            var t = new Transform3D(basis, new Vector3(R(1000), R(50), R(1000)));
            var godot = t * box;
            var ours = Core.Game.Rendering.WorldBoxes.Transformed(t, box);
            Assert.Equal(Bits(godot.Position), Bits(ours.Position));
            Assert.Equal(Bits(godot.Size), Bits(ours.Size));
        }
    }

    static (int, int, int) Bits(Vector3 v) =>
        (BitConverter.SingleToInt32Bits(v.X), BitConverter.SingleToInt32Bits(v.Y), BitConverter.SingleToInt32Bits(v.Z));

    [Fact]
    public void FiguresAtRestEndEveryFrameAsFiguresUpdatedEveryTick()
    {
        // two evasions fed the same: in the second every figure is kept from resting (a facing written again as it was
        // clears the rest and changes nothing else), so its logic update runs every tick as before the shortcut
        var resting = new CharacterEvasion(new CharacterLayer());
        var updated = new CharacterEvasion(new CharacterLayer());
        var random = new Random(11);
        const int Figures = 40;
        for (long id = 1; id <= Figures; id++)
        {
            var pose = new CharacterPose(new Vector3(id, 0, -id), 0f);
            resting.Add(id, pose);
            updated.Add(id, pose);
            // a new figure's first target is drawn from one generator for the process: both get the same one
            float first = CharacterTurn.HexYaw((int)(id % 6));
            resting.Face(id, first, snap: true);
            updated.Face(id, first, snap: true);
        }
        // a figure walks in bursts and stands in between, so most of the time many figures rest
        var walking = new bool[Figures + 1];
        int tick = 100;
        int rests = 0;
        for (int frame = 0; frame < 400; frame++)
        {
            int records = 1 + random.Next(5);
            for (int r = 0; r < records; r++)
            {
                tick++;
                bool last = r == records - 1;
                if (last)
                {
                    KeepFromResting(updated, Figures);
                    resting.CatchUp(tick - 1);
                    updated.CatchUp(tick - 1);
                }
                for (long id = 1; id <= Figures; id++)
                {
                    if (random.Next(20) == 0) walking[id] = !walking[id];
                    int what = random.Next(30);
                    if (walking[id] || what == 0)
                    {
                        var from = new FinePos(random.Next(100), random.Next(100));
                        var to = new FinePos(from.X + random.Next(3) - 1, from.Y + random.Next(3) - 1);
                        float progress = walking[id] ? (float)random.NextDouble() : -1f;
                        var m = new MotionSample(new EntityId(id), from, to, progress, EntityId.None, (byte)random.Next(7), MotionFlags.None);
                        var pose = new CharacterPose(new Vector3(from.X + progress, 0, -from.Y), 0f);
                        resting.MotionAndSample(id, m, tick, pose);
                        updated.MotionAndSample(id, m, tick, pose);
                    }
                    else if (what == 1)
                    {
                        float yaw = (float)(random.NextDouble() * 8 - 4);
                        bool snap = random.Next(2) == 0;
                        resting.Face(id, yaw, snap);
                        updated.Face(id, yaw, snap);
                    }
                    else if (what == 2)
                    {
                        var at = new Vector3(random.Next(100), 0, -random.Next(100));
                        resting.FaceTowards(id, at);
                        updated.FaceTowards(id, at);
                    }
                    else if (what == 3)
                    {
                        float height = random.Next(3) == 0 ? 0f : -(float)random.NextDouble();
                        resting.SetHeight(id, height);
                        updated.SetHeight(id, height);
                    }
                    else if (what == 4)
                    {
                        resting.SnapPosition(id);
                        updated.SnapPosition(id);
                    }
                }
                if (!last) continue;
                KeepFromResting(updated, Figures);
                resting.Tick(tick);
                updated.Tick(tick);
            }
            for (long id = 1; id <= Figures; id++)
            {
                var a = resting.TurnOf(id)!.Value;
                var b = updated.TurnOf(id)!.Value;
                Assert.Equal((Bits(a.Yaw), Bits(a.Target), Bits(a.Previous), Bits(a.Current), a.Snap),
                    (Bits(b.Yaw), Bits(b.Target), Bits(b.Previous), Bits(b.Current), b.Snap));
                Assert.Equal(Bits(resting.LogicPosition(id)!.Value), Bits(updated.LogicPosition(id)!.Value));
                Assert.Equal(Bits(resting.LateralOf(id)), Bits(updated.LateralOf(id)));
                // what each handed to the layer last: the same poses, sent in the same frames
                var sentA = resting.SentOf(id)!.Value;
                var sentB = updated.SentOf(id)!.Value;
                Assert.Equal((Bits(sentA.Position), Bits(sentA.Heading), Bits(sentA.Lateral), Bits(sentA.Height)),
                    (Bits(sentB.Position), Bits(sentB.Heading), Bits(sentB.Lateral), Bits(sentB.Height)));
                if (a.Rests) rests++;
            }
        }
        // the shortcut was taken
        Assert.True(rests > 1000, $"{rests} figures at rest");
    }

    [Fact]
    public void AFrameOfTheEvasionMakesNoGarbage()
    {
        // a frame of three records over a hundred figures, half of them walking: the samples, the catch-up and the tick
        var evasion = new CharacterEvasion(new CharacterLayer());
        for (long id = 1; id <= 100; id++) evasion.Add(id, new CharacterPose(new Vector3(id, 0, 0), 0f));
        int tick = 10;
        void Frame()
        {
            for (int r = 0; r < 3; r++)
            {
                tick++;
                if (r == 2) evasion.CatchUp(tick - 1);
                for (long id = 1; id <= 100; id += 2)
                {
                    var m = new MotionSample(new EntityId(id), new FinePos(tick, 0), new FinePos(tick + 1, 0), 0.5f, EntityId.None, 1, MotionFlags.None);
                    evasion.MotionAndSample(id, m, tick, new CharacterPose(new Vector3(tick, 0, id), 0f));
                }
            }
            evasion.Tick(tick);
        }
        for (int i = 0; i < 20; i++) Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Frame();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

    static void KeepFromResting(CharacterEvasion evasion, int figures)
    {
        for (long id = 1; id <= figures; id++)
            if (evasion.TurnOf(id) is { } turn) evasion.Face(id, turn.Target, turn.Snap);
    }
}
