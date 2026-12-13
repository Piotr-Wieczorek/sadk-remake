using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Images;

namespace Core.MapEditor.Content;

/// <summary>
/// The map's own textures and sounds made, changed and removed in an open editor (docs/remake/map-editor.md §4.4, §4.2), as the
/// dialogs and the intents do it: the content mod in the map's mods (<see cref="EditorContext.ApplyContent"/>, which saves the map and
/// opens it again for the registry to have the entries), and before that, as one undo step, what the map's cells need: a changed
/// texture's ground flags given to its cells' bits, a removed texture's or sound's places given a base one.
/// </summary>
[ModApi(Since = "0.3")]
public static class OwnContentEdits
{
    /// <summary>
    /// Keeps a texture of the request: a new one, or the one of its key changed. Returns what to say; <paramref name="ask"/> false saves
    /// and opens the map again without the question.
    /// </summary>
    public static string Keep(EditorContext c, TextureRequest request, Func<string, RgbaImage>? load = null, bool ask = true)
    {
        if (c.Session.Format != MapFormat.Remake) return Locale.Fetch("!core.mapeditor.remakeonly");
        var content = c.Session.OwnContentOrNew();
        var old = request.Key is { } k ? content.Texture(k) : null;
        if (request.Key is not null && old is null) return string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), request.Key);
        return Keep(c, request.Make(KeyFor(c, request), old, load), ask);
    }

    /// <summary>
    /// The key a texture of the request gets: its own when it changes one, else a new one made from its name.
    /// </summary>
    public static string KeyFor(EditorContext c, TextureRequest request) =>
        request.Key ?? c.Session.OwnContentOrNew().FreeKey(NameOf(request.Names), "texture");

    /// <summary>
    /// Keeps a texture made (<see cref="TextureRequest.Make"/>): a new one, or in place of the one of its key. Returns what to say.
    /// </summary>
    public static string Keep(EditorContext c, OwnTexture texture, bool ask = true)
    {
        if (c.Session.Format != MapFormat.Remake) return Locale.Fetch("!core.mapeditor.remakeonly");
        var content = c.Session.OwnContentOrNew();
        var old = content.Texture(texture.Key);
        var key = texture.Key;
        if (old is not null && (old.Blocked, old.ForBuilding, old.ForMining, old.ForShip) != (texture.Blocked, texture.ForBuilding, texture.ForMining, texture.ForShip))
            if (!GiveFlags(c, content.KeyOf(key), texture)) return Locale.Fetch("!core.mapeditor.file.editopen");
        return c.ApplyContent(content.With(texture), old is null ? "!core.mapeditor.content.texture.made" : "!core.mapeditor.content.changed", ask);
    }

    /// <summary>
    /// Keeps a sound of the request: a new one, or the one of its key changed. Returns what to say.
    /// </summary>
    public static string Keep(EditorContext c, SoundRequest request, Func<string, byte[]>? read = null, bool ask = true)
    {
        if (c.Session.Format != MapFormat.Remake) return Locale.Fetch("!core.mapeditor.remakeonly");
        var content = c.Session.OwnContentOrNew();
        var old = request.Key is { } k ? content.Sound(k) : null;
        if (request.Key is not null && old is null) return string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), request.Key);
        var key = request.Key ?? content.FreeKey(NameOf(request.Names), "sound");
        var sound = request.Make(key, old, BaseAmbient(c), read);
        return c.ApplyContent(content.With(sound), old is null ? "!core.mapeditor.content.sound.made" : "!core.mapeditor.content.changed", ask);
    }

    /// <summary>
    /// The base game's first ambient sound, whose values a new sound takes (<see cref="SoundRequest.Defaults"/>).
    /// </summary>
    public static SoundDef? BaseAmbient(EditorContext c) =>
        c.Registry.EntriesById(BaseKinds.Sound).Where(e => MapFormats.InOriginal(e, c.Mod.Simulation)).Select(e => e.Definition)
            .OfType<SoundDef>().FirstOrDefault(s => s.Type == SoundType.Ambient);

    /// <summary>
    /// How often the map uses a texture or sound of its own: the cells it covers, the places it sounds at; 0 when the registry does not
    /// have it (not loaded yet).
    /// </summary>
    public static int Uses(EditorContext c, string key)
    {
        if (c.Session.OwnContent is not { } content || Entry(c, content, key) is not { } entry) return 0;
        if (entry.Kind.Name == BaseKinds.Sound) return c.Edit.Ambients.Count(a => a.Sound == entry.Id);
        int n = 0;
        var grid = c.Map;
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
                if (grid.PatternAt(new MapPos(x, y)) == entry.Id) n++;
        return n;
    }

    /// <summary>
    /// The registry entry of an own texture or sound, or null.
    /// </summary>
    public static RegistryEntry? Entry(EditorContext c, OwnContent content, string key) =>
        content.Texture(key) is not null ? c.Registry.TryGet(BaseKinds.Pattern, content.KeyOf(key), out var p) ? p : null
        : content.Sound(key) is not null && c.Registry.TryGet(BaseKinds.Sound, content.KeyOf(key), out var s) ? s : null;

    /// <summary>
    /// Removes a texture or sound of the map's own: where the map uses it, <paramref name="replacement"/> takes its place (a texture
    /// needs one; a sound without one is taken away), one undo step; then the content without it. Returns what to say.
    /// </summary>
    public static string Remove(EditorContext c, string key, RegistryEntry? replacement, bool ask = true)
    {
        if (c.Session.OwnContent is not { } content || content.Texture(key) is null && content.Sound(key) is null)
            return string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), key);
        if (c.Edit.Open is not null) return Locale.Fetch("!core.mapeditor.file.editopen");
        if (Entry(c, content, key) is { } entry && Uses(c, key) > 0)
        {
            if (replacement is null && entry.Kind.Name == BaseKinds.Pattern) return Locale.Fetch("!core.mapeditor.content.needreplacement");
            if (replacement is not null && replacement.Kind != entry.Kind) return Locale.Fetch("!core.mapeditor.content.needreplacement");
            c.BeginEdit("!core.mapeditor.content.removed.step");
            RemakeOnly.Replace(c.Edit, new Dictionary<RegistryEntry, RegistryEntry?> { [entry] = replacement });
            c.EndEdit();
        }
        return c.ApplyContent(content.Without(key), "!core.mapeditor.content.removed", ask);
    }

    // the cells of a changed texture given its new flags' bits, one undo step; false while another edit is open
    static bool GiveFlags(EditorContext c, string fullKey, OwnTexture texture)
    {
        if (!c.Registry.TryGet(BaseKinds.Pattern, fullKey, out var entry)) return true;
        if (c.Edit.Open is not null) return false;
        var flags = new PatternDef
        {
            Blocked = texture.Blocked, ForBuilding = texture.ForBuilding, ForMining = texture.ForMining, ForShip = texture.ForShip,
            ForPlanting = texture.ForPlanting,
        };
        c.BeginEdit("!core.mapeditor.content.flags");
        var grid = c.Map;
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
                if (grid.PatternAt(new MapPos(x, y)) == entry.Id) c.Edit.RefreshPatternBits(new MapPos(x, y), flags);
        c.EndEdit();
        return true;
    }

    // the name a key is made from: the player's language's, else the first
    static string NameOf(IReadOnlyDictionary<string, string> names) =>
        names.TryGetValue(Locale.Language, out var n) && n.Trim().Length > 0 ? n : names.Values.FirstOrDefault(v => v.Trim().Length > 0) ?? "";
}
