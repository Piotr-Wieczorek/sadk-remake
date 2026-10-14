// Parses every .KEX and .pfx under a folder with Sadk.Formats and reports any that fail or do not end exactly.
// Usage: dotnet run --project tools/KexCheck -- <game data folder>
using Sadk.Formats.Kex;

if (args.Length < 1) { Console.Error.WriteLine("usage: KexCheck <data folder> [<decrypted reference folder>]"); return 2; }
int ok = 0, bad = 0, meshes = 0, skeletons = 0, animations = 0;
foreach (var path in Directory.EnumerateFiles(args[0], "*", SearchOption.AllDirectories)
                              .Where(p => p.EndsWith(".kex", StringComparison.OrdinalIgnoreCase)).Order())
{
    try
    {
        var f = KexReader.Load(path);
        ok++; meshes += f.Meshes.Count; skeletons += f.Skeletons.Count; animations += f.Animations.Count;
        foreach (var m in f.Meshes)
        {
            if (m.Stream(KexStreamType.Position) is { } pos && pos.Data.Length != m.VertexCount * 12)
                throw new InvalidDataException($"mesh {m.Name}: position stream does not match the vertex count");
            if (m.Indices.Any(i => i >= m.VertexCount))
                throw new InvalidDataException($"mesh {m.Name}: index out of range");
        }
    }
    catch (Exception e) { bad++; Console.WriteLine($"BAD {Path.GetRelativePath(args[0], path)}: {e.Message}"); }
}
Console.WriteLine($"{ok} parsed exactly, {bad} failed; {meshes} meshes, {skeletons} skeletons, {animations} animations");

// Containers: decrypt every encrypted file and compare with the reference decryption when one is given.
int enc = 0, encBad = 0, same = 0, diff = 0;
string? reference = args.Length > 1 ? args[1] : null;
foreach (var path in Directory.EnumerateFiles(args[0], "*", SearchOption.AllDirectories).Order())
{
    using (var fs = File.OpenRead(path)) { var head = new byte[8]; if (fs.Read(head) < 8 || !Sadk.Formats.Container.SadkContainer.IsEncrypted(head)) continue; }
    enc++;
    try
    {
        var plain = Sadk.Formats.Container.SadkContainer.ReadFile(path);
        if (reference is not null)
        {
            var refPath = Path.Combine(reference, Path.GetRelativePath(args[0], path));
            if (File.Exists(refPath)) { if (File.ReadAllBytes(refPath).AsSpan().SequenceEqual(plain)) same++; else { diff++; Console.WriteLine($"DIFF {refPath}"); } }
        }
    }
    catch (Exception e) { encBad++; Console.WriteLine($"BAD {Path.GetRelativePath(args[0], path)}: {e.Message}"); }
}
Console.WriteLine($"{enc} encrypted files, {encBad} failed; against the reference: {same} equal, {diff} different");

// every particle effect parses to its last byte (Sadk.Formats.Effects.PfxFile)
int pfx = 0, pfxBad = 0;
foreach (var path in Directory.EnumerateFiles(args[0], "*.pfx", SearchOption.AllDirectories).Order())
{
    try { Sadk.Formats.Effects.PfxFile.Load(path); pfx++; }
    catch (Exception e) { pfxBad++; Console.WriteLine($"BAD {Path.GetRelativePath(args[0], path)}: {e.Message}"); }
}
Console.WriteLine($"{pfx} particle effects parsed exactly, {pfxBad} failed");

// the settlers' palettes: the first palette of a process for bavarian_carrier takes the variants of
// animation-models.md §3.15 part 4 (its test vector)
int paletteBad = 0;
try
{
    var settings = Sadk.Formats.Settings.GameSettings.Load(args[0]);
    var colours = Sadk.Formats.Settings.SettlerColours.Load(settings);
    var gen = new Sadk.Formats.Settings.PaletteGenerator();
    gen.Build(colours, "bavarian_carrier");
    var want = new[] { 15, 10, 14, 14, 3, 11, 11, 2, 1, 10, 0, 10, 14, 12, 2, 2 };
    bool match = gen.LastVariants.SequenceEqual(want);
    if (!match) paletteBad++;
    Console.WriteLine($"settler colours: {colours.Characters.Count} characters, {colours.RampGroups.Count} ramp groups, {colours.ColourMaps.Count} colour maps; "
        + $"first bavarian_carrier palette variants {string.Join(",", gen.LastVariants)} {(match ? "as expected" : "DIFFER from " + string.Join(",", want))}");
    foreach (var l in colours.Log) Console.WriteLine(l);
}
catch (Exception e) { paletteBad++; Console.WriteLine($"BAD settler colours: {e.Message}"); }
return bad == 0 && encBad == 0 && diff == 0 && pfxBad == 0 && paletteBad == 0 ? 0 : 1;
