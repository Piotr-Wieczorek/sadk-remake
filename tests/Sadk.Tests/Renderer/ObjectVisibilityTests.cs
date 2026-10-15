using Core.Game.Rendering.Objects;
using Godot;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The map objects' visibility without a scene tree (docs/remake/renderer.md §4.7): what a notifier's reports and a
/// settled frame do to an object's slots, and how far its box reaches.
/// </summary>
public sealed class ObjectVisibilityTests
{
    // ── An object's view ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ANewObjectIsDrawnUntilAFrameWasDrawnWithItsNotifier()
    {
        var v = new ObjectView { SettleAfter = 10 };
        Assert.True(v.Drawn);
        Assert.Equal(ViewChange.None, v.Settle(9));
        Assert.True(v.Drawn);
        Assert.Equal(ViewChange.Hide, v.Settle(10));
        Assert.False(v.Drawn);
        Assert.True(v.Settled);
        Assert.Equal(ViewChange.None, v.Settle(11));
    }

    [Fact]
    public void AnObjectReportedInViewStaysDrawnWhenItSettles()
    {
        var v = new ObjectView { SettleAfter = 10 };
        Assert.Equal(ViewChange.None, v.Enter());
        Assert.True(v.InView && v.Drawn && v.Settled);
        Assert.Equal(ViewChange.None, v.Settle(10));
        Assert.True(v.Drawn);
    }

    [Fact]
    public void LeavingAndComingBackTakesAndGivesTheSlots()
    {
        var v = new ObjectView { SettleAfter = 10 };
        v.Enter();
        Assert.Equal(ViewChange.Hide, v.Exit());
        Assert.False(v.Drawn || v.InView);
        Assert.Equal(ViewChange.None, v.Exit());
        Assert.Equal(ViewChange.Show, v.Enter());
        Assert.True(v.Drawn && v.InView);
        Assert.Equal(ViewChange.None, v.Enter());
    }

    [Fact]
    public void AnObjectSettledOutOfViewComesBackWhenSeen()
    {
        var v = new ObjectView { SettleAfter = 3 };
        Assert.Equal(ViewChange.Hide, v.Settle(5));
        Assert.Equal(ViewChange.Show, v.Enter());
        Assert.True(v.Drawn);
    }

    // ── The notifier's box ──────────────────────────────────────────────────────────────────────────────────────

    static readonly Aabb Tree = new(new Vector3(-1, 0, -1), new Vector3(2, 10, 2));

    [Fact]
    public void WithoutASunTheBoxIsTheBoundsAndTheMargin()
    {
        var box = NotifierBoxes.For(Tree, 0, Vector3.Zero, margin: 3);
        Assert.Equal(new Vector3(-4, -3, -4), box.Position);
        Assert.Equal(new Vector3(8, 16, 8), box.Size);
    }

    [Fact]
    public void ASunStraightAboveCastsNoShadowBeyondTheObject()
    {
        Assert.Equal(NotifierBoxes.For(Tree, 0, Vector3.Zero, margin: 0), NotifierBoxes.For(Tree, 0, new Vector3(0, -1, 0), margin: 0));
    }

    [Fact]
    public void TheBoxReachesAlongTheShadowAndDownAsFar()
    {
        // light travelling down at 45° towards +x: a 10 high tree's shadow reaches 10 along x
        var box = NotifierBoxes.For(Tree, 0, new Vector3(1, -1, 0), margin: 0);
        Assert.Equal(-1f, box.Position.X, 4);
        Assert.Equal(11f, box.End.X, 4);
        Assert.Equal(-10f, box.Position.Y, 4);
        Assert.Equal(10f, box.End.Y, 4);
        Assert.Equal(-1f, box.Position.Z, 4);
        Assert.Equal(1f, box.End.Z, 4);
    }

    [Fact]
    public void ALowSunsShadowIsFollowedOnlyAsFarAsTheCap()
    {
        var box = NotifierBoxes.For(Tree, 0, new Vector3(0, -0.01f, -1), margin: 0, maxReach: 40);
        Assert.Equal(-41f, box.Position.Z, 4);
    }

    [Fact]
    public void ASunBelowTheHorizonCastsNoShadow()
    {
        Assert.Equal(NotifierBoxes.For(Tree, 0, Vector3.Zero, margin: 1), NotifierBoxes.For(Tree, 0, new Vector3(1, 0.5f, 0), margin: 1));
    }
}
