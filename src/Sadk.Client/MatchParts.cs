using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering;

/// <summary>
/// The match's parts (mods.md §14, §14.5): a registry. Every match installs every registered part once its context is built
/// (<see cref="MatchView"/>), in order (lower first), with the match's <see cref="MatchContext"/>, and disposes what each returns
/// when the match closes, in the reverse order. The base game's parts are entries like any mod's, under their names and orders
/// (<see cref="BaseMatchParts"/>: the feeds, the audio, the session, the build mode, the HUD, the end of the game, …, below 1000);
/// a part registered without an order takes <see cref="DefaultOrder"/>, after them. An entry under a name already registered
/// replaces that part while it stands (an entry that returns null leaves it out); <c>ctx.Wrap</c> wraps it; an order between
/// two, or <c>after:</c> / <c>before:</c>, puts a part between them. A part that throws is reported and left out; the match
/// goes on.
/// <code><![CDATA[
/// ctx.Register(MatchParts.Registry, "mymod.view", c => new MyView(c));   // MyView : IDisposable
/// ctx.Register(MatchParts.Registry, "mymod.early", c => Early(c), after: BaseMatchParts.Build);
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
    /// Installs one part in a match: its undo (reported when it throws, so the other parts are still undone), or null when it
    /// returned none or failed (reported).
    /// </summary>
    internal static IDisposable? Install(RegistryEntry<Func<MatchContext, IDisposable?>> part, MatchContext c)
    {
        try
        {
            return part.Value(c) is { } undo ? new Guarded(part.Name, undo) : null;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"core.game.match: the part {part.Name} failed to install: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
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
/// per match, after the parts below <see cref="MatchParts.DefaultOrder"/> (the base game's range) are installed and before the
/// others (<see cref="MatchParts"/>), for its service and handed the one in place to wrap or replace. Entries are asked in the
/// order registered. Then the building and street layers take the match's sources as the services now stand
/// (<see cref="Buildings.IBuildingSource"/>, <see cref="Streets.IStreetSource"/>; <see cref="BaseFeeds"/>).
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

    internal static void ApplyAll(MatchContext c)
    {
        ScopeService<MatchContext>.ApplyAll(c.Registries.Get(Registry), c, c.Services);
        c.Feeds?.TakeSources(c.Services);
    }
}
