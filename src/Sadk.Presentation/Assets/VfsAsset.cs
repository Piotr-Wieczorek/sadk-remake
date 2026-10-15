using System.Diagnostics.CodeAnalysis;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Text;

namespace Sadk.Presentation.Assets;

/// <summary>
/// An asset Godot has no resource type for, as a Godot resource: the object the game's <c>AssetCache</c> holds (an
/// <c>XDocument</c>, a <c>LuaSource</c>, a <c>PfxFile</c>, a <c>MapPackage</c>, shader text, or what a mod's own kind
/// decodes to), with its logical path and kind. <c>ResourceLoader.Load("vfs://…")</c> returns one for every such
/// file, and <c>ResourceLoader.Load("doc://…")</c> for a merged and patched presentation document, so a scene or
/// resource file can name any asset and code can load anything one way:
/// <code><![CDATA[
/// var doc = ResourceLoader.Load<VfsAsset>("doc://game/settings/graphics.xml").As<XDocument>();
/// var fx = ResourceLoader.Load<VfsAsset>("vfs://game/scripts/effects/fire.pfx").As<PfxFile>();
/// ]]></code>
/// The object is shared with the cache: read it, do not change it.
/// </summary>
public partial class VfsAsset : Resource
{
    /// <summary>
    /// For Godot, which makes a script type's objects itself in some cases; an asset is always made with its value.
    /// </summary>
    public VfsAsset() { }

    public VfsAsset(object value, string assetPath, string kind)
    {
        Value = value;
        AssetPath = assetPath;
        Kind = kind;
    }

    /// <summary>
    /// The decoded asset, the same object the <c>AssetCache</c> (or the presentation documents) hold.
    /// </summary>
    public object Value { get; } = null!;

    /// <summary>
    /// The logical path of the file it was read from.
    /// </summary>
    public string AssetPath { get; } = "";

    /// <summary>
    /// The asset kind's name (<c>xml</c>, <c>lua</c>, <c>effect</c>, <c>map</c>, <c>glsl</c>, a mod's kind), or <c>document</c>
    /// for a merged presentation document.
    /// </summary>
    public string Kind { get; } = "";

    /// <summary>
    /// The value as a type; an <c>InvalidCastException</c> names the path when it is something else.
    /// </summary>
    public T As<T>() where T : class =>
        Value as T ?? throw new InvalidCastException($"{AssetPath}: a {Value?.GetType().Name ?? "nothing"}, not a {typeof(T).Name}");

    /// <summary>
    /// The value as a type, if it is one.
    /// </summary>
    public bool TryAs<T>([NotNullWhen(true)] out T? value) where T : class
    {
        value = Value as T;
        return value is not null;
    }

    public override string ToString() => $"{Kind} {AssetPath} ({Value?.GetType().Name})";
}

/// <summary>
/// A text table (<c>.txt</c>) as a Godot <c>Translation</c>: the table's keys are the messages (the keys as written,
/// leading <c>!</c> included, as in <c>GodotTranslations</c>), its locale is the language folder it lies in
/// (<c>game/language/de/…</c> → <c>de</c>; Godot's default when it lies elsewhere). <c>Table</c> is the object the
/// <c>AssetCache</c> holds. One file's table only: the game's merged tables per language are <c>GodotTranslations</c>.
/// </summary>
public partial class VfsTextTable : Translation
{
    /// <summary>
    /// For Godot, which makes a script type's objects itself in some cases; a table is always made with its contents.
    /// </summary>
    public VfsTextTable() { }

    public VfsTextTable(TextTableAsset table, string assetPath)
    {
        Table = table;
        AssetPath = assetPath;
        if (TextService.LanguageOf(assetPath) is { } language) Locale = language;
        foreach (var (key, value) in table.Entries) AddMessage(key, value);
    }

    /// <summary>
    /// The table, the same object the <c>AssetCache</c> holds.
    /// </summary>
    public TextTableAsset Table { get; } = null!;

    /// <summary>
    /// The logical path of the file it was read from.
    /// </summary>
    public string AssetPath { get; } = "";
}
