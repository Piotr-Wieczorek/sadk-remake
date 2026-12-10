using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// Requests for the mirror picture (renderer.md §8.3): a layer whose material reads it — the water, a mirroring terrain
/// pattern, a mod's glass — states the world bounds where it does; the mirror view is drawn only while one of them is in
/// view, as the original draws its reflection scene only while water or ice is visible.
/// </summary>
public sealed class MirrorRequests
{
    readonly Dictionary<object, IReadOnlyList<Aabb>> requests = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Sets the bounds a requester needs the mirror over (replacing its earlier ones); an empty list withdraws.
    /// </summary>
    public void Set(object requester, IReadOnlyList<Aabb> bounds)
    {
        if (bounds.Count == 0) requests.Remove(requester);
        else requests[requester] = bounds;
        Changed?.Invoke();
    }

    /// <summary>
    /// Withdraws a requester's bounds.
    /// </summary>
    public void Remove(object requester)
    {
        if (requests.Remove(requester)) Changed?.Invoke();
    }

    /// <summary>
    /// Whether anyone needs the mirror anywhere.
    /// </summary>
    public bool Any => requests.Count > 0;

    /// <summary>
    /// The requesters, with their bounds.
    /// </summary>
    public IEnumerable<(object Requester, IReadOnlyList<Aabb> Bounds)> All => requests.Select(r => (r.Key, r.Value));

    /// <summary>
    /// How many requested boxes a frustum (<c>Camera3D.GetFrustum()</c>, planes facing out; <see cref="FrustumPlanes"/>)
    /// touches; stops at <c>limit</c>.
    /// </summary>
    public int CountInView(ReadOnlySpan<Plane> frustum, int limit = int.MaxValue)
    {
        int n = 0;
        foreach (var boxes in requests.Values)
            for (int i = 0; i < boxes.Count; i++)
                if (InFrustum(frustum, boxes[i]) && ++n >= limit) return n;
        return n;
    }

    /// <summary>
    /// Raised when a request is set or withdrawn.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Withdraws every request (the world was taken away).
    /// </summary>
    public void Clear()
    {
        if (requests.Count == 0) return;
        requests.Clear();
        Changed?.Invoke();
    }

    /// <summary>
    /// Whether a box is at least partly inside a frustum whose planes face out.
    /// </summary>
    public static bool InFrustum(ReadOnlySpan<Plane> planes, Aabb b)
    {
        foreach (var p in planes)
        {
            bool allOut = true;
            for (int k = 0; k < 8 && allOut; k++) allOut = p.DistanceTo(b.GetEndpoint(k)) > 0;
            if (allOut) return false;
        }
        return true;
    }
}
