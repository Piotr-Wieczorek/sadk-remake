using Core.MapEditor.Content;

namespace Core.MapEditor;

public sealed partial class EditorSession
{
    MapMods? contentOf;
    OwnContent? contentRead;
    Guid? contentGuid;

    /// <summary>
    /// The map's own textures and sounds (docs/remake/map-editor.md §4.4, §4.2) as the next save writes them: read from the content mod
    /// among its mods (<see cref="Mods"/>, so an undo of the mods undoes them too); null when the map has none.
    /// </summary>
    public OwnContent? OwnContent
    {
        get
        {
            if (!ReferenceEquals(contentOf, Mods))
            {
                contentOf = Mods;
                contentRead = Content.OwnContent.Of(Mods);
            }
            return contentRead;
        }
    }

    /// <summary>
    /// The map's own content, or an empty one with the id of the map's identity, which its first texture or sound starts.
    /// </summary>
    public OwnContent OwnContentOrNew() => OwnContent ?? new OwnContent(Content.OwnContent.IdOf(IdentityGuid()), [], []);

    // the map's identity as it stands (the one a save under another name gave, else the read map's); a map without one gets one
    Guid IdentityGuid()
    {
        if (Identity is { Length: 16 } given) return new Guid(given);
        if (Opened.Info.GuidValid && Opened.Info.Guid is { Length: 16 } read) return new Guid(read);
        return contentGuid ??= Guid.NewGuid();
    }
}
