using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Content.Properties;

/// <summary>
/// <c>Str_ParseHexUInt32</c> S 005455b0 (properties-data.md §2.2): the id parser of every <c>*_create</c>. At most 32
/// characters; <c>0x2a..0x3f</c> give their low nibble (<c>0</c>..<c>9</c>, but also <c>*</c>..<c>/</c>, <c>:</c>..<c>?</c>), <c>a</c>..<c>f</c> and <c>A</c>..<c>F</c> give
/// <c>(c &amp; 0xf) + 9</c>; the first other character ends the number; digits combine most significant first, so only the last
/// eight count. The result is the signed interpretation.
/// </summary>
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

/// <summary>
/// One <c>*_create</c> call of the data stage, in call order (lua.md §2.2, §3.3): the registry's definition order and the
/// recording the vocabulary replay checks a match state's creates against.
/// </summary>
public sealed record CreateCall(string Function, string Argument, int Id, string Kind, bool Replaced);

/// <summary>
/// The state behind the <c>properties</c> bindings during a data stage: the registry being filled, the singleton blocks,
/// the create recording and the naming of entries from globals. The original's <c>PropertiesDb</c> (properties-data.md
/// §2.1) with the registry as storage.
/// </summary>
public class PropertyDatabase
{
    readonly List<CreateCall> creates = new();
    readonly List<RegistryEntry> unnamed = new();
    readonly HashSet<RegistryEntry> named = new();

    /// <summary>
    /// Registers nothing: the kinds must exist (<c>BaseKinds.Register</c>). Defines the singleton blocks with the ctor
    /// defaults, as the original's <c>PropertiesDb</c> ctor S 00549dd0 creates them.
    /// </summary>
    public PropertyDatabase(Registry.Registry registry, string owner)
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

    public Registry.Registry Registry { get; }

    /// <summary>
    /// The mod whose script is running: owner of the entries its creates define. The data-stage state names the mod
    /// it runs (<c>LuaState.Owner</c>, set by the engine before each mod's step); outside a Lua call the database's own
    /// owner counts, which the engine also sets to the running mod for its C# data stage.
    /// </summary>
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

    /// <summary>
    /// Every <c>*_create</c> call in call order.
    /// </summary>
    public IReadOnlyList<CreateCall> Creates => creates;

    /// <summary>
    /// Entries created by a <c>*_create</c> that no global has named yet; they keep <c>&lt;kind&gt;_&lt;hex id&gt;</c>.
    /// </summary>
    public IReadOnlyList<RegistryEntry> Unnamed => unnamed;

    /// <summary>
    /// <c>X_create(hex)</c> (properties-data.md §3.1 item 1-2): parses the id, creates the record with the ctor's defaults
    /// under the key <c>&lt;kind&gt;_&lt;hex id&gt;</c> until a global names it, and returns the id. Over an existing id a pointer table
    /// (<c>replace</c>) gets a new record and loses every earlier value; an inline table (doodads, remains, sounds) keeps
    /// its record (S 0054fe10, S 0054fa80, S 00550880).
    /// <para>
    /// An id that an earlier <c>X_createNamed</c> derived for another mod's record is a Lua error naming both: a mod that
    /// needs no other mod may load before the one whose scripts create that hex id, and the original's replace rule would
    /// silently take the named record over.
    /// </para>
    /// </summary>
    public int Create<T>(string function, string kind, string argument, bool replace, Action<T, RegistryEntry>? init = null)
        where T : Def, new()
    {
        int id = HexId.Parse(argument);
        bool replaced = false;
        if (Registry.TryGetByOriginalId(kind, id, out var entry))
        {
            if (named.Contains(entry) && entry.Owner != Owner)
                throw new LuaBindingException(
                    $"{function}(\"{argument}\"): id {(uint)id:x8} is the named record '{entry.Key}' of {entry.Owner}, whose id was derived " +
                    "from its name before this create ran; rename that record");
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

    /// <summary>
    /// <c>X_createNamed(name)</c>, the remake's addition (lua.md §3.3): a record whose id comes from its name
    /// (<see cref="NamedIds"/>), so a mod needs no hex id of its own and two mods do not collide by accident. The key is
    /// the name when it holds a dot (<c>"marble.marble_00"</c>), else the running mod's id, a dot and the name. A name that
    /// exists in the kind gives its record's id again; over it a pointer table (<c>replace</c>) gets a new record, as
    /// <c>X_create</c> over an existing id does. Returns the id.
    /// </summary>
    public int CreateNamed<T>(string function, string kind, string name, bool replace, Action<T, RegistryEntry>? init = null)
        where T : Def, new()
    {
        if (string.IsNullOrWhiteSpace(name)) throw new LuaBindingException($"{function}: a name is needed");
        var key = name.Contains('.') ? name : $"{Owner}.{name}";
        if (Registry.TryGet(kind, key, out var existing))
        {
            if (existing.OriginalId is not int known) throw new LuaBindingException($"{function}: {kind} '{key}' has no id");
            if (replace)
            {
                var fresh = new T();
                Registry.Replace(existing, fresh);
                init?.Invoke(fresh, existing);
            }
            creates.Add(new CreateCall(function, name, known, kind, replace));
            return known;
        }
        long taken = Registry.Entries(kind).Count(e => e.OriginalId is not null);
        int id = NamedIds.Find(kind, key, i => Registry.TryGetByOriginalId(kind, i, out _), taken)
                 ?? throw new LuaBindingException($"{function}: every {kind} id is taken");
        var def = new T();
        RegistryEntry entry;
        try
        {
            entry = Registry.Define(kind, key, def, Owner, id);
        }
        catch (RegistryException e)
        {
            throw new LuaBindingException($"{function}: {e.Message}");
        }
        named.Add(entry);
        init?.Invoke(def, entry);
        creates.Add(new CreateCall(function, name, id, kind, false));
        return id;
    }

    /// <summary>
    /// The record with this id: the original's unchecked <c>operator[]</c> (§3.1 item 3), which faults or silently creates a
    /// default record for an id never created; [deviation: crash]: here a Lua error (lua.md §3.3).
    /// </summary>
    public T Record<T>(string kind, int id) where T : Def
    {
        if (Registry.TryGetByOriginalId(kind, id, out var e) && e.Definition is T def) return def;
        throw new LuaBindingException($"properties: no {kind} with id {(uint)id:x8}");
    }

    /// <summary>
    /// A reference to the record with this id: the entry itself when it exists, else pending until the freeze.
    /// </summary>
    public Ref<T> RefTo<T>(string kind, int id) where T : Def =>
        Registry.TryGetByOriginalId(kind, id, out var e) ? Ref<T>.To(e) : Ref<T>.ById(kind, id);

    /// <summary>
    /// As <c>RefTo</c>, with the original's "no record" -1 as null.
    /// </summary>
    public Ref<T>? RefOrNone<T>(string kind, int id) where T : Def => id == -1 ? null : RefTo<T>(kind, id);

    /// <summary>
    /// The key naming (lua.md §3.3, mods.md §6.4): the host calls this for every assignment to a global of the
    /// data-stage state (a <c>__newindex</c> hook on a proxy of the globals). The first global assigned the id of a create
    /// call not yet named gives that entry its key (<c>brauhaus = properties.bp_create("…")</c> → <c>brauhaus</c>); the latest
    /// such create wins when several share the id. A key that exists in the kind is a Lua error at the assignment.
    /// </summary>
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
