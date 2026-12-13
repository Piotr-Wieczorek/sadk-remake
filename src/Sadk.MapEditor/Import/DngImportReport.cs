using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor.Import;

/// <summary>
/// What an import of a DnG map did (docs/remake/map-editor.md §6.5), shown after it in a dialog and written to the log
/// (<see cref="Lines"/>): what converted, what was swapped and what was left out, counted by kind.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class DngImportReport
{
    /// <summary>
    /// The map's name in the editor (the file's).
    /// </summary>
    public string Name { get; init; } = "";

    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>
    /// The versions the DnG file's map info and logic system were read with (map-format.md §4.2, §4.3).
    /// </summary>
    public int MapInfoVersion { get; init; }

    public int LogicVersion { get; init; }

    /// <summary>
    /// What went into the map, by kind (<see cref="DngImportKinds"/>).
    /// </summary>
    public List<DngImportCount> Converted { get; } = new();

    /// <summary>
    /// What was put in place of what (a texture the import swaps, a texture AdK lacks).
    /// </summary>
    public List<DngImportSwap> Swapped { get; } = new();

    /// <summary>
    /// What was left out, by kind and reason (<see cref="DngImportReasons"/>).
    /// </summary>
    public List<DngImportLeftOut> LeftOut { get; } = new();

    /// <summary>
    /// How many of a kind went into the map (0 when none).
    /// </summary>
    public int ConvertedOf(string kind) => Converted.Where(c => c.Kind == kind).Sum(c => c.Count);

    /// <summary>
    /// How many of a kind were left out for a reason (any reason when null).
    /// </summary>
    public int LeftOutOf(string kind, string? reason = null) =>
        LeftOut.Where(l => l.Kind == kind && (reason is null || l.Reason == reason)).Sum(l => l.Count);

    /// <summary>
    /// The report as text lines in the player's language: a head line, then the three parts, each line indented under its part.
    /// </summary>
    public IEnumerable<string> Lines()
    {
        yield return string.Format(Locale.Fetch("!core.mapeditor.import.report"), Name, Width, Height, MapInfoVersion);
        yield return Locale.Fetch("!core.mapeditor.import.converted");
        foreach (var c in Converted)
            yield return "  " + string.Format(Locale.Fetch("!core.mapeditor.import.kind." + c.Kind), c.Count);
        yield return Locale.Fetch("!core.mapeditor.import.swapped");
        if (Swapped.Count == 0) yield return "  " + Locale.Fetch("!core.mapeditor.import.nothing");
        foreach (var s in Swapped)
            yield return "  " + string.Format(Locale.Fetch("!core.mapeditor.import.swap"), s.From, s.To, s.Count);
        yield return Locale.Fetch("!core.mapeditor.import.leftout");
        if (LeftOut.Count == 0) yield return "  " + Locale.Fetch("!core.mapeditor.import.nothing");
        foreach (var l in LeftOut)
            yield return "  " + string.Format(Locale.Fetch("!core.mapeditor.import.reason." + l.Reason),
                Locale.Fetch("!core.mapeditor.import.what." + l.Kind), l.Count, l.Detail);
    }
}

/// <summary>
/// A count of a kind (<see cref="DngImportKinds"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record DngImportCount(string Kind, int Count);

/// <summary>
/// A swap of the import: what (a registry key, or an id in hex AdK lacks) became what, on how many places.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record DngImportSwap(string Kind, string From, string To, int Count);

/// <summary>
/// What was left out: its kind (<see cref="DngImportKinds"/>), why (<see cref="DngImportReasons"/>), how many and what in
/// particular (an id, a good, the names).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record DngImportLeftOut(string Kind, string Reason, int Count, string Detail = "");

/// <summary>
/// The kinds a DnG import counts; each has a text <c>!core.mapeditor.import.kind.&lt;kind&gt;</c> (what converted) and
/// <c>!core.mapeditor.import.what.&lt;kind&gt;</c> (what is left out).
/// </summary>
[ModApi(Since = "0.3")]
public static class DngImportKinds
{
    public const string Cells = "cells";
    public const string Textures = "textures";
    public const string Resources = "resources";
    public const string Deposits = "deposits";
    public const string Animals = "animals";
    public const string Doodads = "doodads";
    public const string Ambients = "ambients";
    public const string Starts = "starts";
    public const string Triggers = "triggers";
    public const string Tribes = "tribes";
}

/// <summary>
/// Why a DnG import left something out; each has a text <c>!core.mapeditor.import.reason.&lt;reason&gt;</c> taking the kind, the
/// count and the detail.
/// </summary>
[ModApi(Since = "0.3")]
public static class DngImportReasons
{
    /// <summary>
    /// The registry has no entry of the id (the detail: the id in hex).
    /// </summary>
    public const string Unknown = "unknown";

    /// <summary>
    /// Its place lies outside the map, or is taken (a second deposit on a cell, a second doodad on a vertex).
    /// </summary>
    public const string Place = "place";

    /// <summary>
    /// A ground resource on a cell whose ground does not hold its good (the detail: the good).
    /// </summary>
    public const string Ground = "ground";

    /// <summary>
    /// AdK has no such thing (the triggers; the detail: their names).
    /// </summary>
    public const string Missing = "missing";

    /// <summary>
    /// The players' nations: DnG's are not AdK's tribes, the match setup chooses them (the detail: the slots).
    /// </summary>
    public const string Setup = "setup";

    /// <summary>
    /// An entry the editor no longer offers (<see cref="DngImportRules.Obsolete"/>; the detail: its name).
    /// </summary>
    public const string Obsolete = "obsolete";
}
