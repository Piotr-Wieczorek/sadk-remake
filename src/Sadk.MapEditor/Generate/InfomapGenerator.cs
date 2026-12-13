using Core.Game.Editing;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Generate;

/// <summary>
/// The original editor's "Infomap" tool as a generator of the Generate menu (docs/remake/map-editor.md §3, Generate, §3.2;
/// sadk-resurrected docs/sim/map-editor-devtools.md §3.11): <c>nMenu::Debug::Tool_GenerateFromImageMaps</c> S 006048f0, its two
/// passes in one map-update batch (the remake: one edit, one undo step), ported whole from the disassembly [known]. The two
/// pictures are the user's: the info map (heights from its blue channel, and from the heights the ground, fish, water and stones)
/// and the land map (rock with coal, gold and iron ore, stones, trees, start positions by colour). Either may be left empty; its
/// pass is then left out.
/// <para>
/// <b>Pass 1, the info map</b> (<c>MapEditor_ApplyInfoMapImage</c> S 006033d0). The pixel (x, y) is the vertex (x, y); for every
/// pixel whose vertex lies in the grid, row by row: <c>h = ((blue − 90) / 255) · 30000 + (rand() % 400 − 200)</c> (the low byte of the
/// <c>A8R8G8B8</c> word; the double constants 255.0 S 007df6e0 and 30000.0 S 007f05a8; every step a float), the vertex's height
/// <c>trunc(h)</c>, then by the untruncated <c>h</c>, on the cell of the vertex (<c>MapPos::SetFromFinePos</c> S 00675160) when it is
/// in the map (the band edges S 007df110, S 007f05a0, S 007f059c, S 007f0598, S 007f0590):
/// <list type="table">
/// <item><term>h &lt; 20</term><description><c>AddResourceAtCell(fish 0x4012E5A3, rand() % 6 + 1)</c></description></item>
/// <item><term>20 … 3000</term><description><c>pattern_meadow1</c> 0x4545FAC1 when <c>rand() % 100 ≤ 40</c>, else <c>pattern_meadow</c>
/// 0xBFE4E8E3; then when <c>rand() % 100 &gt; 95</c> and no doodad lies on the vertex, doodad <c>{stones_0, stones_1,
/// stones_2}[rand() % 3]</c> (0x455C1F4E, 0xEA36023E, 0x9F41D88E) there</description></item>
/// <item><term>3000 … 5000</term><description><c>AddResourceAtCell(water 0xA9676263, 1)</c>, then <c>pattern_meadow</c></description></item>
/// <item><term>5000 … 9000</term><description>water 1, then <c>pattern_meadow3</c> 0x4545FAC3</description></item>
/// <item><term>9000 … 15000</term><description><c>{pattern_rock 0xD00FAFFE, pattern_rock1 0xDEADBEEF, pattern_rock2
/// 0xCAFECAFE}[rand() % 3]</c></description></item>
/// <item><term>≥ 15000</term><description><c>pattern_snow</c> 0x0FADE0FF</description></item>
/// </list>
/// Then for every pixel again, whose cell (of its vertex) is in the map and water (bit 0x4): <c>pattern_seaground</c> 0xBABEB00B on
/// the cell and on its neighbours in the directions 5, 6, 4, 3, 2, 7, 1, 0 (<c>MapPos::StepDirection</c> S 00675000) that lie in the
/// map. The fish and water resource types are the ids the code stores before each call (S 00603695, S 006037ed, S 00603844),
/// which answers map-editor-devtools.md §10 question 8.
/// </para>
/// <para>
/// <b>Pass 2, the land map</b> (<c>Tool_ApplyLandMapImage</c> S 00603d60), colours compared as whole <c>0xAARRGGBB</c> words, on the
/// cell of every pixel's vertex when it is in the map and not water. Loop A: red 0xFFFF0000, yellow 0xFFFFFF00 or magenta 0xFFFF00FF
/// → <c>{pattern_rock, pattern_rock1, pattern_rock2}[rand() % 3]</c>. Loop B: red, yellow, magenta → one <c>rand()</c> drawn and
/// dropped, <c>pattern_rock3</c> 0xCAFECAFF, <c>AddResourceAtCell(coal 0x7068DCD3 / gold 0x4F41C633 / ironOre 0xEC5020BE, rand() %
/// 6 + 1)</c>; blue 0xFF0000FF → stones (<c>MapEditor_PlaceRandomDepositSetB</c> S 006025d0); green 0xFF00FF00 → when the vertex is in
/// the grid, <c>rand() % 100 &gt; 70</c> and no doodad lies on it, doodad <c>{doodad_grass_0 0x3AD137AE, doodad_plants_5
/// 0xA12431CE}[rand() % 2]</c> there; then always trees (<c>MapEditor_PlaceRandomDepositSetA</c> S 00601750); white 0xFFFFFFFF → a
/// start position (<c>MapInfo::AddStartPosition</c> S 005294c0).
/// </para>
/// <para>
/// The random numbers are the C runtime's <c>rand()</c> (MSVC's generator, <see cref="ScriptRandom"/>), seeded with the dialog's
/// seed (the runtime's own start value is 1), drawn in the original's order.
/// </para>
/// <para>
/// [original-bug] S 006033d0, S 00603d60: the original takes both pictures from the UI resource manager by name (<c>infoMap</c>,
/// <c>landMap</c>; <c>UiResourceManager::GetOrLoadTexture</c> S 00494000), which loads <c>[data]\gfx\&lt;name&gt;.dds</c> but resolves
/// the file by its name alone (<c>FileScanHolder::ResolvePath</c> S 006e3fd0), so on a shipped install <c>infoMap</c> is the in-game
/// info map's 512 × 64 DXT3 overlay (<c>map\textures\infomap.dds</c>), whose locked level holds one byte per pixel; pass 1 reads
/// <c>width · height</c> 32-bit words from it, ignoring the lock's pitch and format, and faults once the read leaves mapped memory
/// (S 006035a1, a crash dump of 2026-10-29 at row 42). <c>landMap</c> resolves to nothing, and pass 2 calls into the null texture
/// (S 00603e80). The remake reads the pictures the user picks from their files, every format turned into 32-bit pixels first, and
/// leaves out the pass of a picture not given.
/// </para>
/// <para>
/// [original-bug] S 00603d60: a white area adds one start position per pixel, so sixteen or more on the same cell
/// (<c>MapInfo::AddStartPosition</c> without the duplicate test the Start Positions tool makes, S 00529870); the remake adds a cell
/// once (<see cref="MapEditing.AddStartPosition"/>).
/// </para>
/// <para>
/// Remake additions: the height formula's offset (90), scale (30000) and noise (±200) are parameters with the original's values as
/// their defaults; Where limits the generator (a pixel is skipped with its random numbers when its vertex lies outside it in pass 1,
/// when its cell does in the sea ground loop and in pass 2; a cell outside it is not changed); an id the registry does not hold is left out and named afterwards. The original also moves the game
/// cursor to the cell of every pixel of pass 2 (<c>nGame::Cursor::SetCell</c> S 00787900), leaving it on the last one; the remake's
/// cursor follows the mouse and the generator leaves it alone.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class InfomapGenerator : MapGenerator
{
    /// <summary>
    /// The generator's id (its presets: <c>generator.core.mapeditor.infomap</c>).
    /// </summary>
    public const string Id = "core.mapeditor.infomap";

    // the exe's ids (S 006033d0, S 00603d60, S 00601750, S 006025d0)
    const int Meadow = unchecked((int)0xBFE4E8E3), Meadow1 = 0x4545FAC1, Meadow2 = 0x4545FAC2, Meadow3 = 0x4545FAC3,
        Meadow4 = 0x4545FAC4, Meadow5 = 0x4545FAC5, Rock = unchecked((int)0xD00FAFFE), Rock1 = unchecked((int)0xDEADBEEF),
        Rock2 = unchecked((int)0xCAFECAFE), Rock3 = unchecked((int)0xCAFECAFF), Snow = 0x0FADE0FF, Seaground = unchecked((int)0xBABEB00B);
    const int Fish = 0x4012E5A3, WaterGood = unchecked((int)0xA9676263), Coal = 0x7068DCD3, Gold = 0x4F41C633, IronOre = unchecked((int)0xEC5020BE);
    static readonly int[] Rocks = [Rock, Rock1, Rock2];
    static readonly int[] Stones = [0x455C1F4E, unchecked((int)0xEA36023E), unchecked((int)0x9F41D88E), unchecked((int)0xA7CBBE6E)];
    static readonly int[] Plants = [0x3AD137AE, unchecked((int)0xA12431CE), unchecked((int)0x89F5AE33)];
    static readonly int[] Trees = [0x063287B3, 0x489CCB83, 0x119F47B3, unchecked((int)0xE6CF21D3), unchecked((int)0xADEF44C3), 0x732D0E73];
    static readonly int[] StoneDeposits =
        [unchecked((int)0x9F1BD60E), 0x5BB1115E, 0x21EF5BEE, 0x1946CD8E, 0x5D936A9E, unchecked((int)0xE42BA2FE)];
    // the directions of the seaground paint around a water cell, in the original's order (S 006039d2 … S 00603c5d)
    static readonly int[] SeagroundDirections = [5, 6, 4, 3, 2, 7, 1, 0];

    const uint Red = 0xFFFF0000, Yellow = 0xFFFFFF00, Magenta = 0xFFFF00FF, Blue = 0xFF0000FF, Green = 0xFF00FF00, White = 0xFFFFFFFF;

    static readonly string[] Pictures = ["*.png, *.bmp, *.tga, *.jpg, *.jpeg, *.webp, *.dds ; Pictures"];

    public override IReadOnlyList<GeneratorParameter> Parameters { get; } =
    [
        new("infomap", "!core.mapeditor.generate.infomap.infomap", GeneratorParameterKind.File, "")
            { Filters = Pictures, Tooltip = "!core.mapeditor.generate.infomap.infomap.tip" },
        new("landmap", "!core.mapeditor.generate.infomap.landmap", GeneratorParameterKind.File, "")
            { Filters = Pictures, Tooltip = "!core.mapeditor.generate.infomap.landmap.tip" },
        new("offset", "!core.mapeditor.generate.infomap.offset", GeneratorParameterKind.Integer, "90")
            { Min = -255, Max = 255, Tooltip = "!core.mapeditor.generate.infomap.offset.tip" },
        new("scale", "!core.mapeditor.generate.infomap.scale", GeneratorParameterKind.Number, "30000")
            { Min = -1e6, Max = 1e6, Step = 10, Tooltip = "!core.mapeditor.generate.infomap.scale.tip" },
        new("noise", "!core.mapeditor.generate.infomap.noise", GeneratorParameterKind.Integer, "200")
            { Min = 0, Max = 16383, Tooltip = "!core.mapeditor.generate.infomap.noise.tip" },
        new("seed", "!core.mapeditor.generate.infomap.seed", GeneratorParameterKind.Seed, "1")
            { Tooltip = "!core.mapeditor.generate.infomap.seed.tip" },
    ];

    public override string? Generate(GeneratorRun run)
    {
        var info = run.Image("infomap");
        var land = run.Image("landmap");
        if (info is null && land is null) return "!core.mapeditor.generate.infomap.nopictures";
        var pass = new Pass(run, new ScriptRandom(unchecked((int)run.Values.Seed("seed"))));
        if (info is not null) pass.Info(info, run.Values.Integer("offset"), run.Values.Number("scale"), run.Values.Integer("noise"));
        if (land is not null) pass.Land(land);
        if (pass.Missing.Count > 0)
            run.Notes.Add(string.Format(Locale.Fetch("!core.mapeditor.generate.infomap.missing"),
                string.Join(", ", pass.Missing)));
        return null;
    }

    /// <summary>
    /// The info map's picture (the land map's when there is no info map), as the dialog's preview.
    /// </summary>
    public override RasterImage? Preview(GeneratorValues values, int side, Func<string, RasterImage> images)
    {
        var path = values.Text("infomap") is { Length: > 0 } i ? i : values.Text("landmap");
        return path.Length > 0 ? images(path) : null;
    }

    // one run of the two passes: the world, the random numbers, the ids the registry lacks
    sealed class Pass(GeneratorRun run, ScriptRandom rand)
    {
        readonly MapEditing edit = run.Edit;
        readonly Registry registry = run.Registry;
        public readonly SortedSet<string> Missing = new(StringComparer.Ordinal);

        int Rand() => rand.Next();

        bool Known(string kind, int id, out RegistryEntry entry)
        {
            if (registry.TryGetById(kind, id, out entry)) return true;
            Missing.Add($"{kind} 0x{(uint)id:X8}");
            return false;
        }

        void Pattern(MapPos cell, int id)
        {
            if (run.InScope(cell) && Known(BaseKinds.Pattern, id, out _)) edit.SetPattern(cell, id);
        }

        void Resource(MapPos cell, int good, int n)
        {
            if (run.InScope(cell) && Known(BaseKinds.Good, good, out _)) edit.AddResource(cell, good, n);
        }

        // a doodad by id where none lies (FindDoodadAtFinePos S 00544080, AddDoodadAtFinePos S 00544e00)
        void Doodad(FinePos v, int id)
        {
            if (run.InScope(v) && Known(BaseKinds.Doodad, id, out var type)) edit.AddDoodad(type, v);
        }

        bool Water(MapPos cell) => (edit.Map.GridStateAt(cell) & GridBits.Water) != 0;

        /// <summary>
        /// <c>MapEditor_ApplyInfoMapImage</c> S 006033d0.
        /// </summary>
        public void Info(RasterImage image, int offset, float scale, int noise)
        {
            var map = edit.Map;
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                {
                    var v = new FinePos(x, y);
                    if (!map.InVertexGrid(v) || !run.InScope(v)) continue;
                    uint pixel = image.Argb(x, y);
                    int r = Rand();
                    int jitter = noise > 0 ? r % (2 * noise) - noise : 0;
                    float h = (int)(pixel & 0xFF) - offset;
                    h /= 255f;
                    h *= scale;
                    h += jitter;
                    edit.SetHeight(v, (int)h);
                    var cell = HexGrid.CellOfVertex(v);
                    if (!map.InMap(cell)) continue;
                    if (h < 20f) Resource(cell, Fish, Rand() % 6 + 1);
                    else if (h < 3000f)
                    {
                        Pattern(cell, Rand() % 100 <= 40 ? Meadow1 : Meadow);
                        if (Rand() % 100 > 95 && edit.DoodadAt(v) is null) Doodad(v, Stones[Rand() % 3]);
                    }
                    else if (h < 5000f)
                    {
                        Resource(cell, WaterGood, 1);
                        Pattern(cell, Meadow);
                    }
                    else if (h < 9000f)
                    {
                        Resource(cell, WaterGood, 1);
                        Pattern(cell, Meadow3);
                    }
                    else if (h < 15000f) Pattern(cell, Rocks[Rand() % 3]);
                    else if (h >= 15000f) Pattern(cell, Snow);
                }
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                {
                    var cell = HexGrid.CellOfVertex(new FinePos(x, y));
                    if (!map.InMap(cell) || !Water(cell)) continue;
                    Pattern(cell, Seaground);
                    foreach (int d in SeagroundDirections)
                    {
                        var n = HexGrid.Step(cell, d);
                        if (map.InMap(n)) Pattern(n, Seaground);
                    }
                }
        }

        /// <summary>
        /// <c>Tool_ApplyLandMapImage</c> S 00603d60.
        /// </summary>
        public void Land(RasterImage image)
        {
            var map = edit.Map;
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                {
                    var cell = HexGrid.CellOfVertex(new FinePos(x, y));
                    if (!map.InMap(cell) || Water(cell) || !run.InScope(cell)) continue;
                    uint pixel = image.Argb(x, y);
                    if (pixel is Red or Yellow or Magenta) Pattern(cell, Rocks[Rand() % 3]);
                }
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                {
                    var v = new FinePos(x, y);
                    var cell = HexGrid.CellOfVertex(v);
                    if (!map.InMap(cell) || Water(cell) || !run.InScope(cell)) continue;
                    switch (image.Argb(x, y))
                    {
                        case Red: Ore(cell, Coal); break;
                        case Yellow: Ore(cell, Gold); break;
                        case Magenta: Ore(cell, IronOre); break;
                        case Blue: StonesAt(cell); break;
                        case Green:
                            if (map.InVertexGrid(v) && Rand() % 100 > 70 && edit.DoodadAt(v) is null) Doodad(v, Plants[Rand() % 2]);
                            TreesAt(cell);
                            break;
                        case White: edit.AddStartPosition(cell); break;
                    }
                }
        }

        // red, yellow, magenta of loop B: one draw dropped, pattern_rock3, the ore
        void Ore(MapPos cell, int good)
        {
            Rand();
            Pattern(cell, Rock3);
            Resource(cell, good, Rand() % 6 + 1);
        }

        /// <summary>
        /// <c>MapEditor_PlaceRandomDepositSetA</c> S 00601750: when a tree may stand on the cell (<c>CanPlaceDepositAt</c> S 0052eb10
        /// with <c>tree_02</c>'s property), a tree <c>{tree_02 … tree_07}[rand() % 6]</c> (the table's seventh entry, <c>tree_08</c>
        /// 0xE6CF0E73, is never drawn), <c>pattern_meadow5</c> or <c>pattern_meadow4</c> by <c>rand() % 2</c>, and from the cell's sample
        /// vertex <c>rand() % 2</c> steps (drawn first) in direction <c>rand() % 6</c> a doodad <c>{doodad_grass_0, doodad_plants_5,
        /// doodad_plants_6}[rand() % 3]</c> where the vertex is in the grid and free.
        /// </summary>
        void TreesAt(MapPos cell) => Cluster(cell, Trees, () => Rand() % 2 != 0 ? Meadow5 : Meadow4, Plants, 3);

        /// <summary>
        /// <c>MapEditor_PlaceRandomDepositSetB</c> S 006025d0: <see cref="TreesAt"/>'s shape with the test on <c>stone_01</c>, the stones
        /// <c>{stone_01 … stone_06}[rand() % 6]</c>, <c>pattern_meadow2</c> (no draw) and the doodads <c>{doodad_stones_0 …
        /// doodad_stones_3}[rand() % 4]</c>.
        /// </summary>
        void StonesAt(MapPos cell) => Cluster(cell, StoneDeposits, () => Meadow2, Stones, 4);

        void Cluster(MapPos cell, int[] deposits, Func<int> pattern, int[] doodads, int doodadCount)
        {
            if (!edit.Map.InMap(cell) || !run.InScope(cell)) return;
            if (!Known(BaseKinds.Deposit, deposits[0], out var test) || !edit.CanPlaceDepositAsOriginal(cell, test)) return;
            if (Known(BaseKinds.Deposit, deposits[Rand() % 6], out var deposit)) edit.AddDeposit(deposit, cell, full: true);
            Pattern(cell, pattern());
            int steps = Rand() % 2;
            var v = HexGrid.Step(cell.SampleVertex, Rand() % 6, steps);
            if (!edit.Map.InVertexGrid(v) || edit.DoodadAt(v) is not null) return;
            Doodad(v, doodads[Rand() % doodadCount]);
        }
    }
}
