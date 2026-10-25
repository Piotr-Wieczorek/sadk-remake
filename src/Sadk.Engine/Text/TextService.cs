using System.Text;
using Sadk.Engine.Assets;
using Sadk.Formats.Text;

namespace Sadk.Engine.Text;

/// <summary>
/// The game's texts by key (docs/remake/assets.md §8): the engine's lookup, without Godot, for the presentation, Lua and
/// a server alike. The presentation hands the same tables to Godot's <c>TranslationServer</c>
/// (<c>Sadk.Presentation.Text.GodotTranslations</c>), so controls translate their text themselves.
/// <para>
/// <b>Keys.</b> A key is looked up as written; the original's keys carry a leading <c>!</c> (<c>!EXIT</c>,
/// <c>!SINGLE PLAYER</c>), its briefing keys do not (<c>B5_5_5</c>). <see cref="Localize"/> applies the original's rule for
/// texts in layouts: a text whose first character is <c>!</c> is a key, any other text is shown as it is. A mod's own
/// keys start with <c>!</c> and its id (<c>!tools.assetbrowser.browse</c>), so they meet no other mod's.
/// </para>
/// <para>
/// <b>Game scope</b>: <c>game/language/&lt;lang&gt;/*.txt</c> of every layer of the file system, bottom to top, so a mod's table
/// wins over the base game's; within a layer the original's five files in its order (<c>briefings</c>, <c>ui</c>,
/// <c>credits</c>, <c>lobby_ui</c>, <c>lobby_items</c>), then any others by name; a later entry of a key replaces an earlier
/// one. <b>Map scope</b>: <c>locale/&lt;lang&gt;/*.txt</c> of the map package seen through its overlay folders
/// (<c>map.txt</c> first), while a map is entered.
/// </para>
/// <para>
/// <b>Fallback</b> per key: the chosen language, then the installation's language (<see cref="BaseLanguage"/>), then the key
/// itself, as the original shows a missing key. Map-scope lookups try the map's table before the game's in each
/// language, so a text in the chosen language always wins over one in the base language.
/// </para>
/// <para>
/// The tables are read again by <see cref="Reload"/> whenever the file system's layers change (a mod set is loaded or
/// unloaded); the service keeps only strings, so nothing of an unloaded mod stays alive through it. Lookups may run on
/// any thread.
/// </para>
/// </summary>
public sealed class TextService
{
    /// <summary>
    /// The text files the original loads, in its order (<c>Localization::LoadAllTextFiles</c> S 00496b80).
    /// </summary>
    public static IReadOnlyList<string> OriginalFiles { get; } = new[] { "briefings.txt", "ui.txt", "credits.txt", "lobby_ui.txt", "lobby_items.txt" };

    const string GamePrefix = "game/language/";
    const string MapPrefix = "locale/";

    /// <summary>
    /// The language of a table file by its place: <c>de</c> for <c>game/language/de/ui.txt</c> (game scope) or
    /// <c>locale/de/map.txt</c> (a map package's own files); null for a table elsewhere.
    /// </summary>
    public static string? LanguageOf(string logicalPath)
    {
        var key = LogicalPath.Key(logicalPath);
        foreach (var prefix in new[] { GamePrefix, MapPrefix })
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = key[prefix.Length..];
            int slash = rest.IndexOf('/');
            return slash > 0 ? rest[..slash] : null;
        }
        return null;
    }

    readonly VirtualFileSystem vfs;
    volatile Tables game = Tables.Empty;
    volatile Tables? map;
    volatile string language;

    /// <param name="vfs">the game's file system</param>
    /// <param name="baseLanguage">the installation's language folder (<c>de</c> in the reference installation): the fallback
    /// for every key. When it is not known (empty), the one language folder of the bottom layer (the converted
    /// installation) is taken; with none or several it stays empty and every missing key shows as itself.</param>
    /// <param name="language">the player's language; the base language when null or empty</param>
    public TextService(VirtualFileSystem vfs, string? baseLanguage, string? language = null)
    {
        this.vfs = vfs;
        BaseLanguage = string.IsNullOrWhiteSpace(baseLanguage) ? InstalledLanguage(vfs) : Code(baseLanguage);
        this.language = string.IsNullOrWhiteSpace(language) ? BaseLanguage : Code(language);
        Reload();
    }

    /// <summary>
    /// The installation's language: every lookup falls back to it; empty when it is not known.
    /// </summary>
    public string BaseLanguage { get; }

    static string InstalledLanguage(VirtualFileSystem vfs)
    {
        if (vfs.Layers.Count == 0) return "";
        var found = Read(new[] { vfs.Layers[0] }, GamePrefix, "", "").Languages;
        return found.Count == 1 ? found[0] : "";
    }

    /// <summary>
    /// The player's language.
    /// </summary>
    public string Language => language;

    /// <summary>
    /// The languages with game-scope tables in any layer, the base language first, then by code.
    /// </summary>
    public IReadOnlyList<string> Languages => game.Languages;

    /// <summary>
    /// Whether a map's tables are entered (<see cref="EnterMap"/>).
    /// </summary>
    public bool HasMap => map is not null;

    /// <summary>
    /// Raised after the language changed, the tables were read again or a map was entered or left. Code that shows
    /// fetched texts outside Godot's translated controls fetches them again; a mod that subscribes unsubscribes when its
    /// view goes (or in <c>OnUnload</c>), so the service does not keep the mod's code alive.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// Switches the player's language; a language without tables still works (every key falls back).
    /// </summary>
    public void SetLanguage(string code)
    {
        var c = string.IsNullOrWhiteSpace(code) ? BaseLanguage : Code(code);
        if (c == language) return;
        language = c;
        Changed?.Invoke();
    }

    /// <summary>
    /// Reads the game scope again from the file system's current layers.
    /// </summary>
    public void Reload()
    {
        game = Read(vfs.Layers, GamePrefix, "", BaseLanguage);
        Changed?.Invoke();
    }

    /// <summary>
    /// Enters a map's scope: <c>locale/&lt;lang&gt;/*.txt</c> of the package's files (with its overlays, as
    /// <c>PackedAssets.Open</c> or <c>MapPackage.Files</c> give them).
    /// </summary>
    public void EnterMap(VirtualFileSystem mapFiles)
    {
        map = Read(mapFiles.Layers, MapPrefix, "map.txt", BaseLanguage);
        Changed?.Invoke();
    }

    /// <summary>
    /// Leaves the map's scope (the match ended).
    /// </summary>
    public void LeaveMap()
    {
        if (map is null) return;
        map = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// A game-scope text: the key's value in the player's language, else in the base language, else the key itself;
    /// an empty key gives an empty text (<c>Localization::GetText</c> S 00496070).
    /// </summary>
    public string Fetch(string key) => TryFetch(key, out var v) ? v : key;

    /// <summary>
    /// A game-scope text, or false when no table has the key.
    /// </summary>
    public bool TryFetch(string key, out string value)
    {
        value = "";
        if (string.IsNullOrEmpty(key)) return key is not null;
        var g = game;
        var lang = language;
        return g.TryGet(lang, key, out value) || (lang != BaseLanguage && g.TryGet(BaseLanguage, key, out value));
    }

    /// <summary>
    /// A text for a map's script or briefing: map scope, then game scope, per language (the player's, then the base
    /// language), else the key itself.
    /// </summary>
    public string FetchMap(string key) => TryFetchMap(key, out var v) ? v : key;

    /// <summary>
    /// A map-scope text, or false when no table has the key.
    /// </summary>
    public bool TryFetchMap(string key, out string value)
    {
        value = "";
        if (string.IsNullOrEmpty(key)) return key is not null;
        var g = game;
        var m = map;
        var lang = language;
        if (m is not null && m.TryGet(lang, key, out value)) return true;
        if (g.TryGet(lang, key, out value)) return true;
        if (lang == BaseLanguage) return false;
        return (m is not null && m.TryGet(BaseLanguage, key, out value)) || g.TryGet(BaseLanguage, key, out value);
    }

    /// <summary>
    /// A text as a layout writes it: a text starting with <c>!</c> is a game-scope key, any other text stays as it is
    /// (the original's XML rule, <c>nUi::Text</c> S 004b46d0).
    /// </summary>
    public string Localize(string text) => text is { Length: > 0 } && text[0] == '!' ? Fetch(text) : text ?? "";

    /// <summary>
    /// Whether the base language has the key, map scope included (<c>txt.isValid</c>): what the simulation may depend on,
    /// the same on every machine whatever language its player chose (docs/remake/lua.md §6.1).
    /// </summary>
    public bool IsValid(string key) =>
        !string.IsNullOrEmpty(key) && ((map?.TryGet(BaseLanguage, key, out _) ?? false) || game.TryGet(BaseLanguage, key, out _));

    /// <summary>
    /// The logical path of a file in the language folder (<c>fonts/Chapter_Garamond.fnt</c> →
    /// <c>game/language/de/fonts/Chapter_Garamond.fnt</c>): the player's language when a layer has the file, else the base
    /// language's (fonts, localised textures and voices follow the language with the same fallback as the texts).
    /// </summary>
    public string LanguageFile(string relative)
    {
        var rel = LogicalPath.Normalize(relative);
        var own = $"{GamePrefix}{language}/{rel}";
        if (language != BaseLanguage && vfs.Find(own) is null) return $"{GamePrefix}{BaseLanguage}/{rel}";
        return own;
    }

    /// <summary>
    /// Where the player's language keeps its variant of a file outside the language folder:
    /// <c>game/gfx/techtree_egypt.dds</c> → <c>game/language/en/gfx/techtree_egypt.dds</c>; null for a file in the language
    /// folder or outside <c>game/</c>. Pictures with words on them follow the language as fonts do, and a translation adds
    /// its pictures beside the base language's instead of replacing them (the original has no such lookup: a translation
    /// of it replaces the file in place). The caller resolves the path; the variant may be in another format.
    /// </summary>
    public string? LocalizedPath(string logicalPath)
    {
        var path = LogicalPath.Normalize(logicalPath);
        var key = path.ToLowerInvariant();
        if (!key.StartsWith("game/", StringComparison.Ordinal) || key.StartsWith(GamePrefix, StringComparison.Ordinal)) return null;
        return $"{GamePrefix}{language}/{path["game/".Length..]}";
    }

    /// <summary>
    /// The merged game-scope table of one language, without fallback (for the presentation's translations).
    /// </summary>
    public IReadOnlyDictionary<string, string> GameTable(string language) => game.Of(Code(language));

    /// <summary>
    /// The merged map-scope table of one language, without fallback; empty without a map.
    /// </summary>
    public IReadOnlyDictionary<string, string> MapTable(string language) => map?.Of(Code(language)) ?? Tables.None;

    static string Code(string language) => language.Trim().ToLowerInvariant();

    /// <summary>
    /// The tables under <c>&lt;prefix&gt;&lt;lang&gt;/*.txt</c> of the layers, bottom to top, merged per language.
    /// </summary>
    static Tables Read(IEnumerable<VfsLayer> layers, string prefix, string first, string baseLanguage)
    {
        var byLanguage = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var layer in layers)
        {
            var files = new List<(string Language, string Name, VfsEntry Entry)>();
            foreach (var e in layer.Entries)
            {
                var key = e.Key;
                if (!key.StartsWith(prefix, StringComparison.Ordinal) || !key.EndsWith(".txt", StringComparison.Ordinal)) continue;
                var rest = key[prefix.Length..];
                int slash = rest.IndexOf('/');
                if (slash <= 0 || rest.IndexOf('/', slash + 1) >= 0) continue;          // only files right in the language folder
                files.Add((rest[..slash], rest[(slash + 1)..], e));
            }
            foreach (var (lang, _, entry) in files.OrderBy(f => f.Language, StringComparer.Ordinal).ThenBy(f => Rank(f.Name, first)).ThenBy(f => f.Name, StringComparer.Ordinal))
            {
                if (!byLanguage.TryGetValue(lang, out var table)) byLanguage[lang] = table = new Dictionary<string, string>(StringComparer.Ordinal);
                var text = Encoding.UTF8.GetString(layer.ReadAllBytes(entry));
                if (text.Length > 0 && text[0] == '﻿') text = text[1..];
                foreach (var (k, v) in TextTable.Entries(text)) table[k] = v;
            }
        }
        return new Tables(byLanguage, baseLanguage);
    }

    /// <summary>
    /// <c>first</c> (the map's <c>map.txt</c>) before everything, then the original's files in its order, then the others.
    /// </summary>
    static int Rank(string name, string first)
    {
        if (name == first) return -1;
        for (int i = 0; i < OriginalFiles.Count; i++) if (OriginalFiles[i] == name) return i;
        return OriginalFiles.Count;
    }

    /// <summary>
    /// An immutable set of merged tables by language; replaced as a whole, so readers on other threads see one or the
    /// other.
    /// </summary>
    sealed class Tables
    {
        public static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();
        public static readonly Tables Empty = new(new Dictionary<string, Dictionary<string, string>>(), "");

        readonly Dictionary<string, Dictionary<string, string>> byLanguage;

        public IReadOnlyList<string> Languages { get; }

        public Tables(Dictionary<string, Dictionary<string, string>> byLanguage, string baseLanguage)
        {
            this.byLanguage = byLanguage;
            Languages = byLanguage.Keys.OrderBy(l => l == baseLanguage ? 0 : 1).ThenBy(l => l, StringComparer.Ordinal).ToList();
        }

        public bool TryGet(string language, string key, out string value)
        {
            value = "";
            return byLanguage.TryGetValue(language, out var t) && t.TryGetValue(key, out value!);
        }

        public IReadOnlyDictionary<string, string> Of(string language) => byLanguage.TryGetValue(language, out var t) ? t : None;
    }
}
