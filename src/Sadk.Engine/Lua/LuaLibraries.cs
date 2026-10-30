namespace Sadk.Engine.Lua;

/// <summary>
/// The kinds of Lua state (lua.md §2.2): the data stage, a match, the short-lived recording states (cutscene paths,
/// <c>menu.cfg</c>, info pages), and the UI.
/// </summary>
[ModApi]
public enum LuaContext { DataStage, Match, Recording, Ui }

/// <summary>
/// A library installed into every new state of a context: usually a global table of functions (<c>properties</c>,
/// <c>logic</c>, a mod's own). <c>Owner</c> is the mod id (or <c>engine</c>), so unloading a mod removes its libraries.
/// </summary>
public sealed record LuaLibraryEntry(string Name, string Owner, Action<LuaState> Install);

/// <summary>
/// The libraries per context, in registration order (= load order). A later library of the same name replaces an
/// earlier one and the replacement is reported (mods.md §6.7).
/// </summary>
public sealed class LuaLibraries
{
    readonly Dictionary<LuaContext, List<LuaLibraryEntry>> byContext = new();
    public event Action<string>? Log;

    public void Add(LuaContext context, LuaLibraryEntry library)
    {
        if (!byContext.TryGetValue(context, out var list)) byContext[context] = list = new List<LuaLibraryEntry>();
        int i = list.FindIndex(l => l.Name == library.Name);
        if (i >= 0)
        {
            Log?.Invoke($"Lua library {library.Name} ({context}) of {list[i].Owner} replaced by {library.Owner}");
            list[i] = library;
        }
        else list.Add(library);
    }

    public IReadOnlyList<LuaLibraryEntry> For(LuaContext context) =>
        byContext.TryGetValue(context, out var list) ? list : Array.Empty<LuaLibraryEntry>();

    public void RemoveOwner(string owner)
    {
        foreach (var list in byContext.Values) list.RemoveAll(l => l.Owner == owner);
    }
}
