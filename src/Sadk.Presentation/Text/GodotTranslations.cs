using Godot;
using Sadk.Engine.Text;

namespace Sadk.Presentation.Text;

/// <summary>
/// The presentation's half of the texts (docs/remake/assets.md §8): the engine's tables as Godot <c>Translation</c>
/// resources in the <c>TranslationServer</c>, so that every control translates its own text. A <c>Button</c> whose text is the
/// key <c>!EXIT</c> shows <c>SPIEL BEENDEN</c>, and a language switch updates every visible control without any code of the
/// mod that made it.
/// <para>
/// <b>Message ids are the keys as written</b>, leading <c>!</c> included (<c>!EXIT</c>, <c>B5_5_5</c>,
/// <c>!tools.assetbrowser.browse</c>). Each language's translation holds the base language's table with the language's own
/// on top, so the engine's per-key fallback (language, then the installation's language) holds in Godot too; a key no
/// table has is shown as itself, as in the original.
/// </para>
/// <para>
/// <b>Map scope</b>: while a map is entered, the domain <see cref="MapDomain"/> holds one translation for the player's
/// language with the engine's map-scope order (map, then game, per language). A control that shows a map's texts (a
/// briefing) sets <c>TranslationDomain = GodotTranslations.MapDomain</c>.
/// </para>
/// <para>
/// The translations are rebuilt whenever the service changes (a language switch, a mod set loaded or unloaded, a map
/// entered or left) and removed by <see cref="Dispose"/>, so nothing of an unloaded mod's tables stays in Godot.
/// </para>
/// </summary>
public sealed class GodotTranslations : IDisposable
{
    /// <summary>
    /// The translation domain of map-scope texts.
    /// </summary>
    public const string MapDomain = "sadk.map";

    readonly TextService text;
    readonly List<Translation> added = new();
    Translation? mapTranslation;

    public GodotTranslations(TextService text)
    {
        this.text = text;
        text.Changed += OnChanged;
        Rebuild();
    }

    /// <summary>
    /// The number of messages per language in the main domain after the last rebuild.
    /// </summary>
    public IReadOnlyDictionary<string, int> Counts => added.ToDictionary(t => t.Locale, t => t.GetMessageCount());

    // the TranslationServer belongs to the main thread; a change raised elsewhere is applied there at the frame's end
    void OnChanged()
    {
        if (OS.GetThreadCallerId() == OS.GetMainThreadId()) Rebuild();
        else Callable.From(Rebuild).CallDeferred();
    }

    void Rebuild()
    {
        RemoveAll();
        var baseTable = text.GameTable(text.BaseLanguage);
        foreach (var language in text.Languages.Append(text.Language).Distinct())
        {
            var t = new Translation { Locale = language };
            Add(t, baseTable);
            if (language != text.BaseLanguage) Add(t, text.GameTable(language));
            TranslationServer.AddTranslation(t);
            added.Add(t);
        }
        if (text.HasMap)
        {
            // lowest priority first: game base, map base, game language, map language (TextService.TryFetchMap)
            var t = new Translation { Locale = text.Language };
            Add(t, baseTable);
            Add(t, text.MapTable(text.BaseLanguage));
            if (text.Language != text.BaseLanguage)
            {
                Add(t, text.GameTable(text.Language));
                Add(t, text.MapTable(text.Language));
            }
            TranslationServer.GetOrAddDomain(MapDomain).AddTranslation(t);
            mapTranslation = t;
        }
        TranslationServer.SetLocale(text.Language);
    }

    static void Add(Translation t, IReadOnlyDictionary<string, string> table)
    {
        foreach (var (key, value) in table) t.AddMessage(key, value);
    }

    void RemoveAll()
    {
        foreach (var t in added) TranslationServer.RemoveTranslation(t);
        added.Clear();
        if (mapTranslation is not null)
        {
            if (TranslationServer.HasDomain(MapDomain)) TranslationServer.GetOrAddDomain(MapDomain).RemoveTranslation(mapTranslation);
            mapTranslation = null;
        }
    }

    public void Dispose()
    {
        text.Changed -= OnChanged;
        RemoveAll();
        if (TranslationServer.HasDomain(MapDomain)) TranslationServer.RemoveDomain(MapDomain);
    }
}
