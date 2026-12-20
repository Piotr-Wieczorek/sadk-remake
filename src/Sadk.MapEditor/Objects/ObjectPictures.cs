using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Assets;
using Sadk.Engine.Registry;

namespace Core.MapEditor.Objects;

/// <summary>
/// The pictures of the object list's entries in an open editor (docs/remake/map-editor.md §4.2), made once and kept. A texture is
/// shown as a tile of its ground: the diffuse texture the terrain draws the pattern with, found as the terrain finds it (the
/// pattern records of <see cref="TerrainMesher.BuildRecords"/>, an alias drawing with its base pattern's texture) through the
/// render context's texture cache, drawn small with its mipmaps; a pattern without one shows a swatch of its minimap colour
/// (<c>PatternDef.MiniMapColor</c>).
/// <para>
/// The objects (deposits, doodads, caves, animals: <see cref="Model(PictureSubject)"/>) are drawn by the game's renderer, once each, in the editor's
/// studio (<see cref="PictureStudio"/>), <see cref="ModelSide"/> pixels square, in the map's own light, and only when their row is
/// seen (<see cref="Want"/>): until then, and while it is drawn, the row shows the picture's empty texture, which takes the picture
/// when it comes (<see cref="Drawn"/>). What an entry's picture shows comes from the picture kinds (<see cref="Kinds"/>). A drawn
/// picture is kept in the user folder (<c>cache/mapeditor/pictures/</c>: a PNG and the files it was drawn from) and read from
/// there in the next session, unless one of those files now resolves to another one (a mod's, a changed one), the subject's
/// definition changed or the map's light differs; then it is drawn again. An ambient sound shows the editor's sound icon
/// (<see cref="SoundIcon"/>, <see cref="AmbientSection"/>).
/// </para>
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
    /// The side of an object's picture as the studio draws and the cache keeps it, in pixels.
    /// </summary>
    public static int ModelSide { get; set; } = 64;

    /// <summary>
    /// The side of an object's picture in the list's rows, in pixels (the tooltip shows it whole, <see cref="ModelSide"/>).
    /// </summary>
    public static int ModelShown { get; set; } = 40;

    /// <summary>
    /// How many kept pictures are read from the user folder in one frame, at most.
    /// </summary>
    public static int ReadsPerFrame { get; set; } = 16;

    /// <summary>
    /// The icon of an ambient sound.
    /// </summary>
    public const string SoundIcon = "mapeditor/icons/sound.svg";

    // the cache's layout: drawn again when this changes
    const int CacheFormat = 1;

    // an object's picture: its texture (empty until drawn), whether it is drawn, asked for
    sealed class ModelPicture(PictureSubject subject, ImageTexture texture)
    {
        public readonly PictureSubject Subject = subject;
        public readonly ImageTexture Texture = texture;
        public bool Done, Asked;
    }

    readonly Dictionary<PictureSubject, ModelPicture> models = new();
    readonly Dictionary<Texture2D, ModelPicture> byTexture = new();
    readonly Queue<ModelPicture> asked = new();
    PictureStudio? studio;

    /// <summary>
    /// Raised when pictures got their image (the list draws its rows again).
    /// </summary>
    public event Action? Drawn;

    /// <summary>
    /// The folder of the kept pictures.
    /// </summary>
    public static string CacheFolder => System.IO.Path.Combine(UserData.Root, "cache", "mapeditor", "pictures");

    /// <summary>
    /// What draws the pictures of the registry's entries (docs/remake/map-editor.md §4.2): by a name, the subject the game's renderer
    /// draws for an entry's definition, or null when the kind is not the entry's; asked in their order, the first answer counts.
    /// core.mapeditor's: a deposit's, a doodad's and a spawn point's landscape element, an animal. A mod whose definitions have a
    /// visual adds its kind.
    /// <code><![CDATA[
    /// ctx.Register(ObjectPictures.Kinds, new PictureKind("mymod.beacon", 900, e => e.Definition is BeaconDef b ? new PictureSubject(false, b.GfxName) : null));
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<PictureKind> Kinds = EditorEntries.Key<PictureKind>("core.mapeditor.pictureKinds");

    /// <summary>
    /// core.mapeditor's picture kinds, which it registers when it loads: the landscape elements of deposits, doodads and spawn points
    /// (their <c>GfxName</c> in <c>map_objects.xml</c>) and the animals of <c>animals.xml</c>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static IReadOnlyList<PictureKind> Own { get; } =
    [
        new("core.mapeditor.picture.deposit", 100, e => e.Definition is DepositDef d ? new PictureSubject(false, d.GfxName) : null),
        new("core.mapeditor.picture.doodad", 200, e => e.Definition is DoodadDef d ? new PictureSubject(false, d.GfxName) : null),
        new("core.mapeditor.picture.spawnpoint", 300, e => e.Definition is SpawnPointTypeDef d ? new PictureSubject(false, d.GfxName) : null),
        new("core.mapeditor.picture.animal", 400, e => e.Definition is AnimalDef a ? new PictureSubject(true, a.GfxName) : null),
    ];

    /// <summary>
    /// The subject of an entry's picture: the first answer of the picture kinds (<see cref="Kinds"/>), or null.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static PictureSubject? SubjectOf(RegistryEntry entry)
    {
        foreach (var kind in Kinds.All())
            if (kind.Subject(entry) is { } subject) return subject;
        return null;
    }

    /// <summary>
    /// An entry's picture drawn by the game's renderer (<see cref="SubjectOf"/>), the empty texture until it is drawn
    /// (<see cref="Want"/>); null for an entry without a subject or a visual's name.
    /// </summary>
    public Texture2D? Model(RegistryEntry entry) => SubjectOf(entry) is { } subject ? Model(subject) : null;

    /// <summary>
    /// A subject's picture drawn by the game's renderer, the empty texture until it is drawn (<see cref="Want"/>); null for one
    /// without a visual's name.
    /// </summary>
    [ModApi(Since = "0.4")]
    public Texture2D? Model(PictureSubject subject)
    {
        if (subject.Name is not { Length: > 0 }) return null;
        if (models.TryGetValue(subject, out var known)) return known.Texture;
        var texture = ImageTexture.CreateFromImage(Image.CreateEmpty(ModelSide, ModelSide, false, Image.Format.Rgba8));
        var picture = new ModelPicture(subject, texture);
        models[subject] = picture;
        byTexture[texture] = picture;
        return texture;
    }

    /// <summary>
    /// Whether a picture is an object's (<see cref="Model(PictureSubject)"/>), shown at <see cref="ModelShown"/>.
    /// </summary>
    public bool IsModel(Texture2D? picture) => picture is not null && byTexture.ContainsKey(picture);

    /// <summary>
    /// Asks for an object's picture to be drawn (its row is seen): read from the user folder or drawn in the studio over the next
    /// frames, in the order asked. Nothing for a picture that is not an object's or is drawn or asked already.
    /// </summary>
    public void Want(Texture2D? picture)
    {
        if (picture is null || !byTexture.TryGetValue(picture, out var p) || p.Done || p.Asked) return;
        p.Asked = true;
        asked.Enqueue(p);
        if (studio is null || !GodotObject.IsInstanceValid(studio) || !studio.IsInsideTree())
        {
            // the studio lives with the map's renderer, which the editor frees when it closes
            studio = new PictureStudio(c, ModelSide, Take, Done);
            c.Renderer.AddChild(studio);
        }
    }

    // the studio's next subjects: the kept pictures that are still good read on the way (a few per frame)
    List<PictureSubject> Take(int most)
    {
        var take = new List<PictureSubject>();
        int reads = 0;
        while (take.Count < most && reads < ReadsPerFrame && asked.TryDequeue(out var p))
        {
            if (Kept(p.Subject) is { } image)
            {
                reads++;
                Show(p, image);
            }
            else take.Add(p.Subject);
        }
        if (reads > 0) Drawn?.Invoke();
        return take;
    }

    void Done(PictureSubject subject, Image? image, IReadOnlyList<PictureSource> from)
    {
        if (!models.TryGetValue(subject, out var p)) return;
        if (image is null)
        {
            p.Done = true;
            return;
        }
        Show(p, image);
        Drawn?.Invoke();
        Keep(subject, image, from);
    }

    static void Show(ModelPicture p, Image image)
    {
        p.Done = true;
        p.Texture.SetImage(image);
    }

    /// <summary>
    /// The name of a subject's kept picture: a hash of what it shows (its definition, the map's own light, the picture's side and
    /// the cache's layout); null when its definition is not known.
    /// </summary>
    public string? CacheName(PictureSubject s)
    {
        var text = new System.Text.StringBuilder();
        text.Append(CacheFormat).Append('|').Append(ModelSide).Append('|').Append(s).Append('|');
        if (!s.Animal)
        {
            if (!c.Shown.Settings.Elements.TryGetValue(s.Name, out var e)) return null;
            text.Append(e.Mesh).Append('|').Append(e.Shader).Append('|').Append(e.Type).Append('|').Append(e.BlendMode).Append('|')
                .Append(e.MeshExtended).Append('|').Append(e.Transparent).Append('|').Append(e.MeshNone);
        }
        else
        {
            if (Core.Game.Rendering.Characters.CharacterLibrary.Of(c.Render).Settings.Animals.Find(a => a.Name == s.Name) is not { } a) return null;
            text.Append(a.Model).Append('|').Append(a.Mesh).Append('|').Append(a.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        var env = c.Renderer.Environment;
        text.Append('|').Append(Rounded(env.WorldsOwn.LightColor)).Append('|').Append(Rounded(env.WorldsOwn.Ambient)).Append('|')
            .Append(Rounded(env.Sun.Transform.Basis.Z)).Append('|').Append(env.Environment.TonemapExposure.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        return CacheNameOf(text.ToString());
    }

    /// <summary>
    /// The file name (without extension) of a kept picture whose subject, definition, light and side a text describes: 32 hex digits
    /// of its SHA-256.
    /// </summary>
    public static string CacheNameOf(string description) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(description)))[..32];

    static string Rounded(Vector3 v) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{v.X:0.###},{v.Y:0.###},{v.Z:0.###}");

    /// <summary>
    /// A file's identity in a kept picture's list of sources: its layer, path, size and time.
    /// </summary>
    public static string Identity(VfsEntry e) => $"{e.Layer.Name}\t{e.Path}\t{e.Size}\t{e.ModifiedUtc.Ticks}";

    // a kept picture whose sources resolve as when it was drawn, or null
    Image? Kept(PictureSubject s)
    {
        if (CacheName(s) is not { } name) return null;
        string png = System.IO.Path.Combine(CacheFolder, name + ".png"), list = System.IO.Path.Combine(CacheFolder, name + ".txt");
        try
        {
            if (!System.IO.File.Exists(png) || !System.IO.File.Exists(list)) return null;
            foreach (var line in System.IO.File.ReadLines(list))
            {
                var parts = line.Split('\t');
                if (parts.Length != 6 || AssetKinds.ByName(parts[0]) is not { } kind) return null;
                // the reference as the picture named it, resolved again: the same file, or the picture is drawn again
                if (c.Render.Find(parts[1], kind) is not { } now || Identity(now) != string.Join('\t', parts[2..])) return null;
            }
            var image = Image.LoadFromFile(png);
            return image is { } i && i.GetWidth() == ModelSide && i.GetHeight() == ModelSide ? i : null;
        }
        catch (Exception x) when (x is System.IO.IOException or UnauthorizedAccessException) { return null; }
    }

    // the picture and its sources kept in the user folder, written off the main thread
    void Keep(PictureSubject s, Image image, IReadOnlyList<PictureSource> from)
    {
        if (CacheName(s) is not { } name) return;
        var lines = from.Select(f => $"{f.Kind.Name}\t{f.Reference}\t{Identity(f.Entry)}").ToList();
        string folder = CacheFolder;
        Task.Run(() =>
        {
            try
            {
                System.IO.Directory.CreateDirectory(folder);
                image.SavePng(System.IO.Path.Combine(folder, name + ".png"));
                System.IO.File.WriteAllLines(System.IO.Path.Combine(folder, name + ".txt"), lines);
            }
            catch (Exception x) when (x is System.IO.IOException or UnauthorizedAccessException)
            {
                GD.PushWarning($"core.mapeditor: the picture {name} is not kept: {x.Message}");
            }
        });
    }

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

/// <summary>
/// A kind of picture of the object list (<see cref="ObjectPictures.Kinds"/>): its id, its order, and the subject the game's renderer
/// draws for a registry entry, or null when the entry is not of the kind.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record PictureKind(string Id, int Order, Func<RegistryEntry, PictureSubject?> Subject) : IEditorEntry;
