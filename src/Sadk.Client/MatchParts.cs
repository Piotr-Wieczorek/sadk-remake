using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// The client parts a match installs after its own (mods.md §14): a mod's part that needs the running match but no element of
/// the layout (a camera of its own, a key, a picture over the world) registers here when the mod loads; every match that
/// starts afterwards calls it once its HUD is built, with the match's <see cref="MatchContext"/>, and disposes what it returns
/// when the match closes (before the match's own parts are undone). A lower <c>order</c> is installed first; a registration of
/// a name already registered replaces that part until it is disposed. A part that throws is reported and left out; the match
/// goes on.
/// <code><![CDATA[
/// ctx.Own(MatchParts.Register("mymod.view", c => new MyView(c)));   // MyView : IDisposable
/// ]]></code>
/// A match started before a registration does not get the part.
/// </summary>
[ModApi]
public static class MatchParts
{
    sealed record Entry(string Name, int Order, Func<MatchContext, IDisposable?> Install);

    static readonly NamedRegistry<Entry> parts = new();

    /// <summary>
    /// Registers a part with the order 1000; dispose the result to take it away.
    /// </summary>
    /// <param name="name">the part's name, for example the mod's id and a word</param>
    /// <param name="install">what installs the part in a match, returning its undo (or null)</param>
    public static IDisposable Register(string name, Func<MatchContext, IDisposable?> install) => Register(name, 1000, install);

    /// <summary>
    /// Registers a part; dispose the result to take it away.
    /// </summary>
    /// <param name="name">the part's name</param>
    /// <param name="order">the installation's order (lower first)</param>
    /// <param name="install">what installs the part in a match, returning its undo (or null)</param>
    public static IDisposable Register(string name, int order, Func<MatchContext, IDisposable?> install) =>
        parts.Register(name, new Entry(name, order, install));

    /// <summary>
    /// The registered parts' names in installation order.
    /// </summary>
    public static IReadOnlyList<string> Registered => Ordered().Select(e => e.Name).ToList();

    static IEnumerable<Entry> Ordered() =>
        parts.Entries.Select(e => e.Value).OrderBy(e => e.Order).ThenBy(e => e.Name, StringComparer.Ordinal);

    /// <summary>
    /// Installs every registered part in a match, in order; the result undoes them in the reverse order.
    /// </summary>
    internal static IDisposable InstallAll(MatchContext c)
    {
        var installed = new MatchInstalls();
        foreach (var e in Ordered())
        {
            try
            {
                if (e.Install(c) is { } undo) installed.Add(new Guarded(e.Name, undo));
            }
            catch (Exception ex)
            {
                GD.PrintErr($"core.game.match: the part {e.Name} failed to install: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return installed;
    }

    // a part's undo that throws is reported, and the other parts are still undone
    sealed class Guarded(string name, IDisposable undo) : IDisposable
    {
        public void Dispose()
        {
            try { undo.Dispose(); }
            catch (Exception ex) { GD.PrintErr($"core.game.match: the part {name} failed to close: {ex.GetType().Name}: {ex.Message}"); }
        }
    }
}
