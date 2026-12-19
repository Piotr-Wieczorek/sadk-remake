using Core.MapEditor.Content;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The map's own textures and sounds (docs/remake/map-editor.md §4.4, §4.2): their dialogs (<see cref="TextureDialog"/>,
/// <see cref="SoundDialog"/>, <see cref="RemoveContentDialog"/>), Check map's rule of them (<see cref="ContentChecks"/>) and the intents
/// that make, show and remove them without the dialogs, for script flows and mods.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadContent(List<IDisposable> registrations)
    {
        // the dialogs open from the object list, not from a menu (order: after the Edit menu's dialogs)
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(TextureDialog.DialogId, "!core.mapeditor.content.texture.title", 900, c => new TextureDialog(c)) { RemakeOnly = true }));
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(SoundDialog.DialogId, "!core.mapeditor.content.sound.title", 901, c => new SoundDialog(c)) { RemakeOnly = true }));
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(RemoveContentDialog.DialogId, "!core.mapeditor.content.remove.title", 902, c => new RemoveContentDialog(c)) { RemakeOnly = true }));
        registrations.Add(ContentChecks.Register());
    }

    /// <summary>
    /// <c>core.mapeditor.content.texture {name, picture, …}</c>: a texture of the map's own made (or the one of <c>key</c> changed) without
    /// the dialog, the map saved and opened again without asking (<see cref="TextureParams"/>).
    /// </summary>
    [Handler("core.mapeditor.content.texture")]
    void MakeTexture(TextureParams p)
    {
        if (View?.Context is not { } c) return;
        TextureRequest r;
        try { r = p.Request(c); }
        catch (FormatException e) { c.Say(e.Message); return; }
        try { c.Say(OwnContentEdits.Keep(c, r, ask: false)); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message));
        }
    }

    /// <summary>
    /// <c>core.mapeditor.content.preview {name, picture, …}</c>: the New texture dialog opened with these values and the texture shown on
    /// the ground around the view's centre (the test patch), nothing kept.
    /// </summary>
    [Handler("core.mapeditor.content.preview")]
    void PreviewTexture(TextureParams p)
    {
        if (View?.Context is not { } c || c.OpenDialog(TextureDialog.DialogId) is not TextureDialog d) return;
        try { d.Take(p.Request(c)); }
        catch (FormatException e) { c.Say(e.Message); return; }
        d.ShowOnGround();
    }

    /// <summary>
    /// <c>core.mapeditor.content.sound {name, file, range?, volume?, key?}</c>: an ambient sound of the map's own made (or the one of
    /// <c>key</c> changed) without the dialog, the map saved and opened again without asking.
    /// </summary>
    [Handler("core.mapeditor.content.sound")]
    void MakeSound(SoundParams p)
    {
        if (View?.Context is not { } c) return;
        var defaults = OwnContentEdits.BaseAmbient(c) is { } like ? SoundRequest.Defaults([like]) : new SoundRequest();
        var r = defaults with
        {
            Key = p.Key, Names = Names(p.Name), File = p.File ?? "", Range = float.IsNaN(p.Range) ? defaults.Range : p.Range,
            Volume = p.Volume >= 0 ? p.Volume : defaults.Volume,
        };
        if (p.Key is { } key && c.Session.OwnContent?.Sound(key) is { } own)
            r = r with { Names = p.Name is null ? own.Names : r.Names, Range = float.IsNaN(p.Range) ? own.Range : p.Range, Volume = p.Volume >= 0 ? p.Volume : own.Volume };
        try { c.Say(OwnContentEdits.Keep(c, r, ask: false)); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message));
        }
    }

    /// <summary>
    /// <c>core.mapeditor.content.remove {key, replacement?}</c>: a texture or sound of the map's own removed, its places given the base
    /// entry of the registry key <c>replacement</c> (a texture needs one; a sound's places go without one).
    /// </summary>
    [Handler("core.mapeditor.content.remove")]
    void RemoveContent(RemoveContentParams p)
    {
        if (View?.Context is not { } c || c.Session.OwnContent is not { } content) return;
        RegistryEntry? instead = null;
        if (p.Replacement is { Length: > 0 } r)
        {
            string kind = content.Texture(p.Key) is not null ? BaseKinds.Pattern : BaseKinds.Sound;
            if (!c.Registry.TryGet(kind, r, out instead))
            {
                c.Say(string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), r));
                return;
            }
        }
        c.Say(OwnContentEdits.Remove(c, p.Key, instead, ask: false));
    }

    // a name for every language the game has
    static SortedDictionary<string, string> Names(string? name)
    {
        var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (name is not { Length: > 0 }) return names;
        foreach (var lang in Locale.Current?.Languages is { Count: > 0 } all ? all : [Locale.Language.Length > 0 ? Locale.Language : "en"]) names[lang] = name;
        return names;
    }

    /// <summary>
    /// The parameters of <c>core.mapeditor.content.texture</c> and <c>.preview</c>: <c>name</c> (in every language), <c>picture</c> (a
    /// file), <c>normal</c> and <c>depth</c> (<c>none</c>, <c>generated</c> or a file), <c>strength</c>, <c>tile</c> (world units a picture
    /// covers), <c>depthunits</c> (parallax depth), <c>type</c>, <c>edge</c> (from 1), the flags <c>blocked</c>, <c>building</c>,
    /// <c>mining</c>, <c>ship</c>, <c>planting</c> (<c>true</c> or <c>false</c>), <c>colour</c> (<c>#rrggbb</c>), <c>key</c> (the texture
    /// changed), <c>look</c> (a named look in place of <c>type</c>: a look of the map's own by its key, or a mod's by its type's name);
    /// what is not given keeps the changed texture's value or a new one's default.
    /// </summary>
    public sealed record TextureParams(string? Name = null, string? Picture = null, string? Normal = null, string? Depth = null,
        float Strength = float.NaN, float Tile = float.NaN, float DepthUnits = float.NaN, int Type = -1, int Edge = 0, string? Blocked = null,
        string? Building = null, string? Mining = null, string? Ship = null, string? Planting = null, string? Colour = null, string? Key = null,
        string? Look = null)
    {
        /// <summary>
        /// The request: a changed texture's values, else a new texture's defaults, with what the parameters give.
        /// </summary>
        public TextureRequest Request(EditorContext c)
        {
            var own = Key is { } k ? c.Session.OwnContent?.Texture(k) : null;
            var r = own is not null ? TextureRequest.Of(own) : TextureRequest.Defaults(c.Shown.Settings.Patterns, Math.Max(0, Type));
            (ReliefSource Source, string File) Relief(string? text, ReliefSource now) => text switch
            {
                null or "" => (now, ""),
                "none" => (ReliefSource.None, ""),
                "generated" => (ReliefSource.Generated, ""),
                _ => (ReliefSource.Given, text),
            };
            var (normal, normalFile) = Relief(Normal, r.Normal);
            var (depth, depthFile) = Relief(Depth, r.Depth);
            Rgba? colour = r.MiniMapColor;
            if (Colour is { Length: > 0 } hex)
            {
                var t = hex.TrimStart('#');
                if (t.Length != 6 || !uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var v))
                    throw new FormatException(string.Format(Locale.Fetch("!core.mapeditor.content.badcolour"), hex));
                colour = new Rgba((byte)(v >> 16), (byte)(v >> 8), (byte)v, 255);
            }
            return r with
            {
                Key = own?.Key, Names = Name is null ? r.Names : Names(Name), Picture = Picture ?? "", Normal = normal, NormalFile = normalFile,
                Depth = depth, DepthFile = depthFile, Strength = float.IsNaN(Strength) ? r.Strength : Strength,
                TileSize = float.IsNaN(Tile) ? r.TileSize : Tile, ParallaxDepth = float.IsNaN(DepthUnits) ? r.ParallaxDepth : DepthUnits,
                Type = Type >= 0 ? Type : r.Type, Look = Look is { Length: > 0 } l ? LookName(c, l) : Type >= 0 ? null : r.Look,
                Transition = Edge > 0 ? Edge - 1 : r.Transition,
                Blocked = Flag(Blocked, r.Blocked), ForBuilding = Flag(Building, r.ForBuilding), ForMining = Flag(Mining, r.ForMining),
                ForShip = Flag(Ship, r.ForShip), ForPlanting = Flag(Planting, r.ForPlanting), MiniMapColor = colour,
            };
        }

        // a look of the map's own by its key, else a type's name as given
        static string LookName(EditorContext c, string look) => c.Session.OwnContent?.Look(look) is { } own ? c.Session.OwnContent.KeyOf(own.Key) : look;

        static bool Flag(string? text, bool now) => text is { Length: > 0 } ? bool.TryParse(text, out var b) ? b : throw new FormatException(text) : now;
    }

    /// <summary>
    /// The parameters of <c>core.mapeditor.content.sound</c>.
    /// </summary>
    public sealed record SoundParams(string? Name = null, string? File = null, float Range = float.NaN, int Volume = -1, string? Key = null);

    /// <summary>
    /// The parameters of <c>core.mapeditor.content.remove</c>.
    /// </summary>
    public sealed record RemoveContentParams(string Key, string? Replacement = null);
}
