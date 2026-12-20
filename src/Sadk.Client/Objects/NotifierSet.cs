using System.Diagnostics;
using Godot;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// The visibility notifiers of one layer's objects (docs/remake/renderer.md §4.7): a node-free notifier of the rendering
/// server per tracked object, with its <see cref="ObjectView"/>. The set owns the notifiers and their instances: it puts
/// the ones made since the last frame into the world's scenario on the layer's render layer (which the main and the mirror
/// camera both see), settles each once two frames were drawn with it (Godot never reports a notifier that was out of view
/// from the start), keeps every box reaching along the shadows of the sun as it turns
/// (<see cref="NotifierBoxes.For"/>), and hands each change of an object's view to the layer:
/// <code><![CDATA[
/// notifiers = new NotifierSet<Thing>(RenderLayers.Objects, renderer.Environment.Sun, t => (t.WorldBounds, t.Foot), Apply);
/// t.View = notifiers.Track(t);   // made, or its box set again where the thing went
/// notifiers.Frame(renderer.GetWorld3D().Scenario);   // once per frame
/// notifiers.Untrack(t);          // the thing goes
/// ]]></code>
/// A report that comes for an object no longer tracked (or tracked anew since) is dropped.
/// </summary>
/// <typeparam name="TKey">the layer's record of an object, compared by reference</typeparam>
public sealed class NotifierSet<TKey> where TKey : class
{
    sealed class Entry
    {
        public Rid Notifier, Instance;
        public readonly ObjectView View = new();
    }

    readonly Dictionary<TKey, Entry> entries = new((IEqualityComparer<TKey>)ReferenceEqualityComparer.Instance);
    // notifiers not yet in the world's scenario, and those that have not answered yet
    readonly List<(TKey Key, Entry Entry)> unplaced = new(), unsettled = new();
    readonly uint layers;
    readonly Node3D sun;
    readonly Func<TKey, (Aabb Bounds, float FootY)> box;
    readonly Action<TKey, ViewChange> changed;
    // the direction the sunlight travels that the boxes were made for
    Vector3 lightTravel;
    long reportTicks;

    /// <param name="layers">the render layers the notifiers are tested on (the cameras that see the layer's objects)</param>
    /// <param name="sun">the light whose shadows the boxes reach along</param>
    /// <param name="box">an object's drawn bounds in world space and the height it stands on</param>
    /// <param name="changed">what a change of an object's view asks of the layer (a report, or the settling)</param>
    public NotifierSet(uint layers, Node3D sun, Func<TKey, (Aabb Bounds, float FootY)> box, Action<TKey, ViewChange> changed)
    {
        this.layers = layers;
        this.sun = sun;
        this.box = box;
        this.changed = changed;
        lightTravel = LightTravel();
    }

    /// <summary>
    /// The objects tracked.
    /// </summary>
    public int Count => entries.Count;

    /// <summary>
    /// The objects whose notifier has not answered yet.
    /// </summary>
    public int Pending => unplaced.Count + unsettled.Count;

    /// <summary>
    /// An object's view, or null when it is not tracked.
    /// </summary>
    public ObjectView? View(TKey key) => entries.TryGetValue(key, out var e) ? e.View : null;

    /// <summary>
    /// Tracks an object: its notifier is made once (it joins the scenario in the next <see cref="Frame"/>), and its box is
    /// set from where the object is now.
    /// </summary>
    public ObjectView Track(TKey key)
    {
        if (!entries.TryGetValue(key, out var e))
        {
            e = new Entry { Notifier = RenderingServer.VisibilityNotifierCreate() };
            var entry = e;
            RenderingServer.VisibilityNotifierSetCallbacks(e.Notifier,
                Callable.From(() => Report(key, entry, entry.View.Enter())), Callable.From(() => Report(key, entry, entry.View.Exit())));
            entries[key] = e;
            unplaced.Add((key, e));
        }
        SetBox(key, e);
        return e.View;
    }

    /// <summary>
    /// The object moved or changed its bounds: its box is set again (nothing for an object not tracked).
    /// </summary>
    public void Refit(TKey key)
    {
        if (entries.TryGetValue(key, out var e)) SetBox(key, e);
    }

    /// <summary>
    /// <see cref="Refit(TKey)"/> with bounds the caller has at hand.
    /// </summary>
    public void Refit(TKey key, Aabb bounds, float footY)
    {
        if (entries.TryGetValue(key, out var e))
            RenderingServer.VisibilityNotifierSetAabb(e.Notifier, NotifierBoxes.For(bounds, footY, lightTravel));
    }

    /// <summary>
    /// The object goes: its notifier and its instance are freed, its reports dropped.
    /// </summary>
    public void Untrack(TKey key)
    {
        if (entries.Remove(key, out var e)) Free(e);
    }

    /// <summary>
    /// Every notifier goes.
    /// </summary>
    public void Clear()
    {
        foreach (var e in entries.Values) Free(e);
        entries.Clear();
        unplaced.Clear();
        unsettled.Clear();
    }

    /// <summary>
    /// Once per frame: the boxes follow a turned sun, the notifiers made since the last frame join
    /// <paramref name="scenario"/>, and the objects whose notifier was tested in a drawn frame without a report are settled
    /// (one never reported in view is out of view).
    /// </summary>
    public void Frame(Rid scenario)
    {
        FollowLight();
        if (unplaced.Count > 0)
        {
            ulong settleAfter = (ulong)Godot.Engine.GetFramesDrawn() + 2;
            foreach (var (key, e) in unplaced)
            {
                if (!e.Notifier.IsValid || e.Instance.IsValid || !Current(key, e)) continue;
                e.Instance = RenderingServer.InstanceCreate2(e.Notifier, scenario);
                RenderingServer.InstanceSetLayerMask(e.Instance, layers);
                e.View.SettleAfter = settleAfter;
                unsettled.Add((key, e));
            }
            unplaced.Clear();
        }
        if (unsettled.Count == 0) return;
        ulong drawn = (ulong)Godot.Engine.GetFramesDrawn();
        // the settled and the stale ones taken out in order, the rest kept in theirs (RemoveAll's walk, without the closure a
        // lambda would make at every call of this method)
        int kept = 0;
        for (int i = 0; i < unsettled.Count; i++)
        {
            var u = unsettled[i];
            if (!Current(u.Key, u.Entry)) continue;
            changed(u.Key, u.Entry.View.Settle(drawn));
            if (u.Entry.View.Settled) continue;
            unsettled[kept++] = u;
        }
        unsettled.RemoveRange(kept, unsettled.Count - kept);
    }

    /// <summary>
    /// The time the notifiers' reports took the layer since the last call (Stopwatch ticks), for the statistics; the
    /// settling in <see cref="Frame"/> counts with the frame.
    /// </summary>
    public long TakeReportTicks()
    {
        long t = reportTicks;
        reportTicks = 0;
        return t;
    }

    bool Current(TKey key, Entry e) => entries.TryGetValue(key, out var current) && current == e;

    // a notifier's report, after the frame was drawn
    void Report(TKey key, Entry e, ViewChange change)
    {
        if (!Current(key, e)) return;
        long start = Stopwatch.GetTimestamp();
        changed(key, change);
        reportTicks += Stopwatch.GetTimestamp() - start;
    }

    void SetBox(TKey key, Entry e)
    {
        var (bounds, foot) = box(key);
        RenderingServer.VisibilityNotifierSetAabb(e.Notifier, NotifierBoxes.For(bounds, foot, lightTravel));
    }

    static void Free(Entry e)
    {
        if (e.Instance.IsValid) RenderingServer.FreeRid(e.Instance);
        if (e.Notifier.IsValid) RenderingServer.FreeRid(e.Notifier);
        e.Instance = e.Notifier = default;
    }

    Vector3 LightTravel()
    {
        var basis = sun.IsInsideTree() ? sun.GlobalTransform.Basis : sun.Transform.Basis;
        return -basis.Z;
    }

    // the boxes reach along the shadows: a turned sun sets them again
    void FollowLight()
    {
        var travel = LightTravel();
        if (travel.DistanceSquaredTo(lightTravel) < 1e-4f) return;
        lightTravel = travel;
        foreach (var (key, e) in entries) SetBox(key, e);
    }
}
