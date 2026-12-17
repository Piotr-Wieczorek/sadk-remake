using System.Collections;
using System.Reflection;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The read model's differential checker (sim-boundary.md §4.4): every view a publisher registers, read from the live world and
/// from a frame of the same tick, compared member by member: every property of the view interface and its base interfaces (lists
/// element by element, nested views member by member), every <see cref="PublishedOverAttribute"/> method over its whole range,
/// the entities of every published kind (the same ids in the same order) and the session. Returns the differences, empty when the
/// frame equals the world.
/// </summary>
static class FrameDiff
{
    static readonly MethodInfo ViewOf = typeof(IWorldView).GetMethod(nameof(IWorldView.View))!;
    static readonly MethodInfo TryGetOf = typeof(IWorldView).GetMethod(nameof(IWorldView.TryGet))!;

    public static List<string> Compare(IWorldView live, IWorldFrame frame, PublisherSet publishers)
    {
        var diffs = new List<string>();
        if (live.Tick != frame.Tick) diffs.Add($"tick: live {live.Tick}, frame {frame.Tick}");
        CompareView(typeof(ISessionView), live.Session, frame.Session, "session", diffs);
        foreach (var p in publishers.Systems)
        {
            var view = ViewOf.MakeGenericMethod(p.View);
            var a = view.Invoke(live, null);
            var b = view.Invoke(frame, null);
            if (a is null || b is null)
            {
                if (a is not null || b is not null) diffs.Add($"{p.View.Name}: live {(a is null ? "none" : "a view")}, frame {(b is null ? "none" : "a view")}");
                continue;
            }
            CompareView(p.View, a, b, p.View.Name, diffs);
        }
        foreach (var p in publishers.Entities)
            foreach (var kind in p.Kinds)
            {
                var all = new GridRect(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);
                List<EntityId> liveIds = new(), frameIds = new();
                live.Query(kind, all, liveIds);
                frame.Query(kind, all, frameIds);
                if (!liveIds.SequenceEqual(frameIds)) diffs.Add($"{kind.Name}: live ids {string.Join(",", liveIds)}, frame ids {string.Join(",", frameIds)}");
                var tryGet = TryGetOf.MakeGenericMethod(p.View);
                foreach (var id in liveIds)
                {
                    object?[] la = { id, null }, fa = { id, null };
                    bool inLive = (bool)tryGet.Invoke(live, la)!, inFrame = (bool)tryGet.Invoke(frame, fa)!;
                    if (inLive != inFrame) diffs.Add($"{kind.Name} {id}: {p.View.Name} live {inLive}, frame {inFrame}");
                    else if (inLive) CompareView(p.View, la[1]!, fa[1]!, $"{kind.Name} {id}", diffs);
                }
            }
        return diffs;
    }

    /// <summary>
    /// The members of a view interface and its base interfaces, compared.
    /// </summary>
    public static void CompareView(Type view, object live, object frame, string path, List<string> diffs)
    {
        foreach (var iface in new[] { view }.Concat(view.GetInterfaces()))
        {
            foreach (var property in iface.GetProperties())
            {
                if (property.GetIndexParameters().Length > 0 || property.GetMethod is not { IsStatic: false }) continue;
                CompareValue(property.PropertyType, property.GetValue(live), property.GetValue(frame), $"{path}.{property.Name}", diffs);
            }
            foreach (var method in iface.GetMethods())
            {
                if (method.IsSpecialName || method.IsStatic || method.IsGenericMethod) continue;
                var parameters = method.GetParameters();
                var counts = parameters.Select(p => p.GetCustomAttribute<PublishedOverAttribute>()?.Count).ToArray();
                if (parameters.Length == 0 || counts.Any(c => c is null)) continue;
                var ranges = counts.Select(c => (int)(new[] { view }.Concat(view.GetInterfaces()).Select(i => i.GetProperty(c!)).First(p => p is not null)!.GetValue(live)!)).ToArray();
                foreach (var args in Combinations(ranges))
                    CompareValue(method.ReturnType, method.Invoke(live, args), method.Invoke(frame, args), $"{path}.{method.Name}({string.Join(",", args)})", diffs);
            }
        }
    }

    static void CompareValue(Type type, object? a, object? b, string path, List<string> diffs)
    {
        if (type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type))
        {
            var la = a is null ? new List<object?>() : ((IEnumerable)a).Cast<object?>().ToList();
            var lb = b is null ? new List<object?>() : ((IEnumerable)b).Cast<object?>().ToList();
            if (la.Count != lb.Count) diffs.Add($"{path}: live {la.Count} elements, frame {lb.Count}");
            else
                for (int i = 0; i < la.Count; i++)
                    if (!Equals(la[i], lb[i])) diffs.Add($"{path}[{i}]: live {la[i]}, frame {lb[i]}");
            return;
        }
        if (type.IsInterface && type.GetCustomAttribute<PublishedAttribute>() is not null && a is not null && b is not null)
        {
            CompareView(type, a, b, path, diffs);
            return;
        }
        if (!Equals(a, b)) diffs.Add($"{path}: live {a ?? "null"}, frame {b ?? "null"}");
    }

    static IEnumerable<object[]> Combinations(int[] ranges)
    {
        var at = new int[ranges.Length];
        if (ranges.Any(r => r <= 0)) yield break;
        while (true)
        {
            yield return at.Select(i => (object)i).ToArray();
            int d = ranges.Length - 1;
            while (d >= 0 && ++at[d] == ranges[d]) at[d--] = 0;
            if (d < 0) yield break;
        }
    }
}
