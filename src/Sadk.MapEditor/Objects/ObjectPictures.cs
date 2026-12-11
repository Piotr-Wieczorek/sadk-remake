using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.MapEditor.Objects;

/// <summary>
/// The pictures of the object list's entries in an open editor (docs/remake/map-editor.md §4.2), made once and kept. A texture is
/// shown as a tile of its ground: the diffuse texture the terrain draws the pattern with, found as the terrain finds it (the
/// pattern records of <see cref="TerrainMesher.BuildRecords"/>, an alias drawing with its base pattern's texture) through the
/// render context's texture cache, drawn small with its mipmaps; a pattern without one shows a swatch of its minimap colour
/// (<c>PatternDef.MiniMapColor</c>). [TODO] the objects' pictures (deposits, doodads, animals, caves, sounds): the draft asks for
/// each rendered once by the game's renderer; that needs an offscreen render of the object layer's visual of each entry (its
/// mesh, its shader and the globals the shader reads) in a viewport of its own, which the renderer does not offer yet. Until
/// then those sections show no picture.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ObjectPictures
{
    static readonly Dictionary<Rgba, Texture2D> swatches = new();
    readonly EditorContext c;
    Dictionary<int, TerrainRecord>? records;
    Image? atlas;
    readonly Dictionary<int, Texture2D?> icons = new();

    public ObjectPictures(EditorContext c) => this.c = c;

    /// <summary>
    /// The side of a picture in the list, in pixels.
    /// </summary>
    public static int Size { get; set; } = 20;

    /// <summary>
    /// A texture's picture: its ground texture, or its minimap colour's swatch when the terrain has no texture for it; null for an
    /// entry that is not a pattern.
    /// </summary>
    public Texture2D? Ground(RegistryEntry pattern)
    {
        if (pattern.Definition is not PatternDef def) return null;
        records ??= TerrainMesher.BuildRecords(
                c.Registry.EntriesById(BaseKinds.Pattern).Select(e => (e.Id, (e.Definition as PatternDef)?.GfxName)), c.Shown.Settings.Patterns)
            .ToDictionary(r => r.MapPatternId);
        if (records.TryGetValue(pattern.Id, out var r) && (r.TextureSource ?? r.Pattern) is { Texture: { } path } && c.Render.Texture(path) is { } t)
            return t;
        return Swatch(def.MiniMapColor);
    }

    /// <summary>
    /// One of the game's construction-place icons (<see cref="ConstructionIcons"/>: the build overlay's atlas, 88 pixels each;
    /// the second row, <see cref="ConstructionIcons.FirstRow"/> on, has them without the flag ring: large, medium, small,
    /// mine, harbour, flag) scaled to the list's picture size; null when the installation has no atlas.
    /// </summary>
    public Texture2D? ConstructionIcon(int index)
    {
        if (icons.TryGetValue(index, out var made)) return made;
        if (atlas is null && (c.Render.Texture(ConstructionIcons.Atlas) ?? c.Render.Texture(ConstructionIcons.CursorAtlas)) is { } t
            && t.GetImage() is { } image)
        {
            if (image.IsCompressed()) image.Decompress();
            atlas = image;
        }
        Texture2D? icon = null;
        if (atlas is not null)
        {
            var r = ConstructionIcons.Pixels(index);
            float scale = atlas.GetWidth() / ConstructionIcons.AtlasSize;
            var part = atlas.GetRegion(new Rect2I((int)(r.Position.X * scale), (int)(r.Position.Y * scale), (int)(r.Size.X * scale), (int)(r.Size.Y * scale)));
            // the picture without the tile's empty margin, kept square and centred
            var used = part.GetUsedRect();
            if (used.Size.X > 0 && used.Size.Y > 0)
            {
                int side = Math.Max(used.Size.X, used.Size.Y);
                var square = Image.CreateEmpty(side, side, false, part.GetFormat());
                square.BlitRect(part, used, new Vector2I((side - used.Size.X) / 2, (side - used.Size.Y) / 2));
                part = square;
            }
            part.Resize(Size, Size, Image.Interpolation.Lanczos);
            icon = ImageTexture.CreateFromImage(part);
        }
        return icons[index] = icon;
    }

    /// <summary>
    /// A square of a colour with a dark border.
    /// </summary>
    public static Texture2D Swatch(Rgba colour)
    {
        lock (swatches)
        {
            if (swatches.TryGetValue(colour, out var known)) return known;
            var image = Image.CreateEmpty(Size, Size, false, Image.Format.Rgba8);
            image.Fill(new Color(0.1f, 0.1f, 0.1f));
            image.FillRect(new Rect2I(1, 1, Size - 2, Size - 2), Color.Color8(colour.R, colour.G, colour.B));
            var texture = ImageTexture.CreateFromImage(image);
            swatches[colour] = texture;
            return texture;
        }
    }
}
