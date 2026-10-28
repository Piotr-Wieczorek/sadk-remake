using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sadk.Audit;

public sealed partial class Audit
{
    /// <summary>
    /// The creation of an event (category 7), collected per file, reported per event.
    /// </summary>
    /// <param name="Event">the event type</param>
    /// <param name="Area">the creating area</param>
    /// <param name="File">its file</param>
    /// <param name="Line">its line</param>
    /// <param name="Container">the creating member</param>
    /// <param name="Emitted">whether the creation is an argument of an <c>Emit</c> call</param>
    sealed record EventSite(INamedTypeSymbol Event, string Area, string File, int Line, string Container, bool Emitted);

    /// <summary>
    /// A subscription (<c>World.On</c>, <c>SimSystem.On</c>).
    /// </summary>
    sealed record Subscription(INamedTypeSymbol Event, string Area, string File, int Line, string Container);

    readonly ConcurrentBag<EventSite> eventSites = [];
    readonly ConcurrentBag<Subscription> subscriptions = [];

    /// <summary>
    /// The base game's walk: categories 1, 2, 3 (static uses), 5 and the events.
    /// </summary>
    void WalkBaseGame(TreeContext t)
    {
        CrossSystemCalls(t);
        ClosedDispatch(t);
        FixedLimits(t);
        WalkEvents(t);
    }

    /// <summary>
    /// A mod's walk: category 6 and the events.
    /// </summary>
    void WalkMod(TreeContext t)
    {
        UnmarkedSurface(t);
        WalkEvents(t);
    }

    /// <summary>
    /// The event creations and the subscriptions in one file.
    /// </summary>
    void WalkEvents(TreeContext t)
    {
        foreach (var node in t.Tree.GetRoot().DescendantNodes())
        {
            switch (node)
            {
                case BaseObjectCreationExpressionSyntax creation when t.Model.GetTypeInfo(creation).Type is INamedTypeSymbol type && IsEvent(type):
                    var emitted = creation.Ancestors().TakeWhile(a => a is not StatementSyntax)
                                          .OfType<InvocationExpressionSyntax>().Any(i => LastName(i.Expression) == "Emit");
                    eventSites.Add(new EventSite((INamedTypeSymbol)type.OriginalDefinition, t.Area, t.File, t.Line(creation), t.Container(creation), emitted));
                    break;
                case InvocationExpressionSyntax inv when LastName(inv.Expression) == "On" &&
                        t.Model.GetSymbolInfo(inv).Symbol is IMethodSymbol { Name: "On", TypeArguments: [INamedTypeSymbol e] } on &&
                        on.ContainingType.Name is "World" or "SimSystem" && on.ContainingNamespace.ToDisplayString() == "Sadk.Engine.Simulation":
                    subscriptions.Add(new Subscription((INamedTypeSymbol)e.OriginalDefinition, t.Area, t.File, t.Line(inv), t.Container(inv)));
                    break;
            }
        }
    }

    static bool IsEvent(INamedTypeSymbol type)
    {
        for (var b = type.BaseType; b is not null; b = b.BaseType)
        {
            if (b.Name == "SimEvent" && b.ContainingNamespace.ToDisplayString() == "Sadk.Engine.Simulation") return true;
        }
        return false;
    }

    /// <summary>
    /// Category 7: every event type of the repository (rule <c>event</c>, at its declaration, with its counts), each
    /// creation (<c>emit</c>, or <c>create</c> when it is not passed to <c>Emit</c> directly) and each subscription
    /// (<c>handler</c>).
    /// </summary>
    void FinishEvents()
    {
        var events = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        foreach (var p in ws.Projects)
        {
            foreach (var type in AllTypes(p.Compilation.Assembly.GlobalNamespace))
            {
                if (type.Locations.Any(l => l.IsInSource) && !type.IsAbstract && IsEvent(type)) events[type.GetDocumentationCommentId()!] = type;
            }
        }
        var sites = eventSites.GroupBy(s => s.Event.GetDocumentationCommentId()!).ToDictionary(g => g.Key, g => g.ToList());
        var handlers = subscriptions.GroupBy(s => s.Event.GetDocumentationCommentId()!).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (id, type) in events)
        {
            var (file, line, area) = Place(type);
            var name = Name(type);
            var s = sites.GetValueOrDefault(id) ?? [];
            var h = handlers.GetValueOrDefault(id) ?? [];
            var emitters = s.Select(x => x.Area).Distinct().Order(StringComparer.Ordinal);
            var listeners = h.Select(x => x.Area).Distinct().Order(StringComparer.Ordinal);
            findings.Add(new Finding(Category.Events, s.Count == 0 ? "never-created" : "event", area, file, line, name, name, area,
                $"created at {s.Count} place(s) ({string.Join(", ", emitters)}), handled by {h.Count} subscription(s) ({string.Join(", ", listeners)})",
                s.Count == 0 ? "an emit site (or the event removed)" : ""));
            foreach (var x in s)
            {
                findings.Add(new Finding(Category.Events, x.Emitted ? "emit" : "create", x.Area, x.File, x.Line, x.Container, name, area,
                    x.Emitted ? "emitted" : "created (emitted elsewhere or returned)", ""));
            }
            foreach (var x in h)
            {
                findings.Add(new Finding(Category.Events, "handler", x.Area, x.File, x.Line, x.Container, name, area, "subscribed", ""));
            }
        }
    }
}
