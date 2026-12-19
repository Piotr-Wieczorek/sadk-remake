using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// The client parts a match installs after its own (mods.md §14, §14.5): a registry. A mod's part that needs the running match
/// but no element of the layout (a camera of its own, a key, a picture over the world) registers here when the mod loads;
/// every match that starts afterwards calls it once its HUD is built, with the match's <see cref="MatchContext"/>, and
/// disposes what it returns when the match closes (before the match's own parts are undone). A lower <c>order</c> is installed
/// first (the base game's are below 1000; a part registered without an order takes <see cref="DefaultOrder"/>); an entry under a name
/// already registered replaces that part while it stands. A part that throws is reported and left out; the match goes on.
/// <code><![CDATA[
/// ctx.Register(MatchParts.Registry, "mymod.view", c => new MyView(c));   // MyView : IDisposable
/// ]]></code>
/// A match started before a registration does not get the part.
/// </summary>
[ModApi]
public static class MatchParts
{
    /// <summary>
    /// The parts by name: what installs each in a match, returning its undo (or null).
    /// </summary>
    public static readonly RegistryKey<Func<MatchContext, IDisposable?>> Registry = new("core.game.matchParts") { DefaultOrder = 1000 };

    /// <summary>
    /// The order of a part registered without one: after the base game's.
    /// </summary>
    public static int DefaultOrder => Registry.DefaultOrder;

    /// <summary>
    /// The registered parts' names in installation order.
    /// </summary>
    public static IReadOnlyList<string> Registered => RegistrySet.Current.Get(Registry).Entries.Select(e => e.Name).ToList();

    /// <summary>
    /// Installs every registered part in a match, in order; the result undoes them in the reverse order.
    /// </summary>
    internal static IDisposable InstallAll(MatchContext c)
    {
        var installed = new MatchInstalls();
        foreach (var e in c.Registries.Get(Registry).Entries)
        {
            try
            {
                if (e.Value(c) is { } undo) installed.Add(new Guarded(e.Name, undo));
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

/// <summary>
/// The services a mod puts over a match's own (<see cref="MatchContext.Services"/>, mods.md §14.5): each entry is asked once
/// per match, after the base game's parts are installed and before the mods' parts (<see cref="MatchParts"/>), for its service
/// and handed the one in place to wrap or replace. Entries are asked in the order registered.
/// <code><![CDATA[
/// ctx.Register(MatchServices.Registry, "mymod.clock", ScopeService<MatchContext>.Of<IMyClock>((c, below) => new MyClock(c)));
/// // a part of any mod, in its match: c.Services.Get<IMyClock>()
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class MatchServices
{
    /// <summary>
    /// The match services' entries, by a name of the mod's.
    /// </summary>
    public static readonly RegistryKey<ScopeService<MatchContext>> Registry = new("core.game.matchServices", RegistryTie.Registration);

    internal static void ApplyAll(MatchContext c) => ScopeService<MatchContext>.ApplyAll(c.Registries.Get(Registry), c, c.Services);
}
