using Core.Game.Defs;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Core.Game.Properties;

/// `Str_ParseHexUInt32` S 005455b0 (properties-data.md §2.2): the id parser of every `*_create`. At most 32
/// characters; `0x2a..0x3f` give their low nibble (`0`..`9`, but also `*`..`/`, `:`..`?`), `a`..`f` and `A`..`F` give
/// `(c & 0xf) + 9`; the first other character ends the number; digits combine most significant first, so only the last
/// eight count. The result is the signed interpretation.
public static class HexId
{
    public static int Parse(string text)
    {
        uint v = 0;
        for (int i = 0; i < text.Length && i < 32; i++)
        {
            char c = text[i];
            uint nibble;
            if (c >= 0x2a && c <= 0x3f) nibble = (uint)(c & 0xf);
            else if (c is >= 'a' and <= 'f' or >= 'A' and <= 'F') nibble = (uint)((c & 0xf) + 9);
            else break;
            v = unchecked((v << 4) | nibble);
        }
        return unchecked((int)v);
    }
}

/// One `*_create` call of the data stage, in call order (lua.md §2.2, §3.3): the registry's definition order and the
/// recording the vocabulary replay checks a match state's creates against.
public sealed record CreateCall(string Function, string Argument, int Id, string Kind, bool Replaced);

/// The state behind the `properties` bindings during a data stage: the registry being filled, the singleton blocks,
/// the create recording and the naming of entries from globals. The original's `PropertiesDb` (properties-data.md
/// §2.1) with the registry as storage.
public class PropertyDatabase
{
    readonly List<CreateCall> creates = new();
    readonly List<RegistryEntry> unnamed = new();

    /// Registers nothing: the kinds must exist (`BaseKinds.Register`). Defines the singleton blocks with the ctor
    /// defaults, as the original's `PropertiesDb` ctor S 00549dd0 creates them.
    public PropertyDatabase(Registry registry, string owner)
    {
        Registry = registry;
        Owner = owner;
        GameConfig = Single<GameConfigDef>(BaseKinds.GameConfigKey);
        Military = Single<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey);
        Ship = Single<ShipConfigDef>(BaseKinds.ShipConfigKey);
        Signs = Single<SignTableDef>(BaseKinds.SignTableKey);
    }

    T Single<T>(string key) where T : Def, new()
    {
        if (Registry.TryGet(BaseKinds.Config, key, out var e)) return e.As<T>();
        var def = new T();
        Registry.Define(BaseKinds.Config, key, def, Owner);
        return def;
    }

    public Registry Registry { get; }

    /// The mod whose script is running: owner of the entries its creates define. The data-stage state names the mod
    /// it runs (`LuaState.Owner`, set by the engine before each mod's step); outside a Lua call the database's own
    /// owner (core.game) counts.
    public string Owner
    {
        get => Sadk.Engine.Lua.LuaState.Current?.Owner is { Length: > 0 } running ? running : owner;
        set => owner = value;
    }

    string owner = "";

    public GameConfigDef GameConfig { get; }
    public MilitaryConfigDef Military { get; }
    public ShipConfigDef Ship { get; }
    public SignTableDef Signs { get; }

    /// Every `*_create` call in call order.
    public IReadOnlyList<CreateCall> Creates => creates;

    /// Entries created by a `*_create` that no global has named yet; they keep `<kind>_<hex id>`.
    public IReadOnlyList<RegistryEntry> Unnamed => unnamed;

    /// `X_create(hex)` (properties-data.md §3.1 item 1-2): parses the id, creates the record with the ctor's defaults
    /// under the key `<kind>_<hex id>` until a global names it, and returns the id. Over an existing id a pointer table
    /// (`replace`) gets a new record and loses every earlier value; an inline table (doodads, remains, sounds) keeps
    /// its record (S 0054fe10, S 0054fa80, S 00550880).
    public int Create<T>(string function, string kind, string argument, bool replace, Action<T, RegistryEntry>? init = null)
        where T : Def, new()
    {
        int id = HexId.Parse(argument);
        bool replaced = false;
        if (Registry.TryGetByOriginalId(kind, id, out var entry))
        {
            if (replace)
            {
                var def = new T();
                Registry.Replace(entry, def);
                init?.Invoke(def, entry);
                replaced = true;
            }
        }
        else
        {
            var def = new T();
            try
            {
                entry = Registry.Define(kind, BaseKinds.UnnamedKey(kind, id), def, Owner, id);
            }
            catch (RegistryException e)
            {
                throw new LuaBindingException($"{function}: {e.Message}");
            }
            unnamed.Add(entry);
            init?.Invoke(def, entry);
        }
        creates.Add(new CreateCall(function, argument, id, kind, replaced));
        return id;
    }

    /// The record with this id: the original's unchecked `operator[]` (§3.1 item 3), which faults or silently creates a
    /// default record for an id never created; here a Lua error (lua.md §3.3).
    public T Record<T>(string kind, int id) where T : Def
    {
        if (Registry.TryGetByOriginalId(kind, id, out var e) && e.Definition is T def) return def;
        throw new LuaBindingException($"properties: no {kind} with id {(uint)id:x8}");
    }

    /// A reference to the record with this id: the entry itself when it exists, else pending until the freeze.
    public Ref<T> RefTo<T>(string kind, int id) where T : Def =>
        Registry.TryGetByOriginalId(kind, id, out var e) ? Ref<T>.To(e) : Ref<T>.ById(kind, id);

    /// As `RefTo`, with the original's "no record" -1 as null.
    public Ref<T>? RefOrNone<T>(string kind, int id) where T : Def => id == -1 ? null : RefTo<T>(kind, id);

    /// The key naming (lua.md §3.3, mods.md §6.4): the host calls this for every assignment to a global of the
    /// data-stage state (a `__newindex` hook on a proxy of the globals). The first global assigned the id of a create
    /// call not yet named gives that entry its key (`brauhaus = properties.bp_create("…")` → `brauhaus`); the latest
    /// such create wins when several share the id. A key that exists in the kind is a Lua error at the assignment.
    public void OnGlobalAssigned(string name, object? value)
    {
        if (unnamed.Count == 0 || string.IsNullOrEmpty(name)) return;
        double d = value switch
        {
            double x => x,
            float x => x,
            int x => x,
            long x => x,
            _ => double.NaN,
        };
        if (double.IsNaN(d) || d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue) return;
        int id = (int)d;
        for (int i = unnamed.Count - 1; i >= 0; i--)
        {
            var e = unnamed[i];
            if (e.OriginalId != id) continue;
            try
            {
                Registry.Rename(e, name);
            }
            catch (RegistryException ex)
            {
                throw new LuaBindingException(ex.Message);
            }
            unnamed.RemoveAt(i);
            return;
        }
    }
}
