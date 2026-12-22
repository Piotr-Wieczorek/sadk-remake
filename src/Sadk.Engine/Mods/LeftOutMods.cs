using Sadk.Engine.Text;

namespace Sadk.Engine.Mods;

/// <summary>
/// Why an enabled mod is left out of the player's set (<see cref="LeftOutMod"/>).
/// </summary>
public enum LeftOutReason
{
    /// <summary>
    /// The profile names it and it is not in the mods folder (removed, or retired as <c>refined</c> was).
    /// </summary>
    NotInstalled,

    /// <summary>
    /// It asks for another version of the game: its <c>&lt;Engine&gt;</c> range, or the range it names for a built-in mod.
    /// </summary>
    GameVersion,

    /// <summary>
    /// A mod it requires is not installed.
    /// </summary>
    RequiredNotInstalled,

    /// <summary>
    /// A mod it requires is installed and switched off.
    /// </summary>
    RequiredOff,

    /// <summary>
    /// A mod it requires is there in a version it does not name.
    /// </summary>
    RequiredVersion,

    /// <summary>
    /// A mod it requires is left out itself.
    /// </summary>
    RequiredLeftOut,

    /// <summary>
    /// A mod it works with (<c>Optional</c>) is on in a version it does not name.
    /// </summary>
    WorksWithVersion,

    /// <summary>
    /// It names a mod that is on as incompatible.
    /// </summary>
    Incompatible,

    /// <summary>
    /// The load order cannot place it: a cycle, or <c>LoadBefore</c> names a built-in mod.
    /// </summary>
    Order,

    /// <summary>
    /// Its load failed: its code, its data or one of its registrations (<see cref="PlayerSetLoad"/>).
    /// </summary>
    Failed,
}

/// <summary>
/// An enabled mod the player's set is loaded without (docs/remake/mods.md §5, <see cref="LoadOrder.ResolveUsable"/>): the start's
/// message, the mods screen's row and the log name it.
/// </summary>
/// <param name="Id">the mod's id</param>
/// <param name="Title">its title; the id when it has none or is not installed</param>
/// <param name="Version">its version; null when it is not installed</param>
/// <param name="Reason">why it is out</param>
/// <param name="Problem">the reason as a diagnostic for the log, in English, after the mod's id</param>
public sealed record LeftOutMod(string Id, string Title, SemVer? Version, LeftOutReason Reason, string Problem)
{
    /// <summary>
    /// The other mod the reason is about (its title), empty when there is none.
    /// </summary>
    public string OtherTitle { get; init; } = "";

    /// <summary>
    /// The versions asked for, null when the reason is no version.
    /// </summary>
    public VersionRange? Range { get; init; }

    /// <summary>
    /// The version that is there, null when there is none.
    /// </summary>
    public SemVer? OtherVersion { get; init; }

    internal static LeftOutMod Of(ModSource mod, LeftOutReason reason, string problem) => new(mod.Id, TitleOf(mod), mod.Manifest.Version, reason, problem);

    internal static string TitleOf(ModSource mod) => mod.Manifest.Title is { Length: > 0 } title ? title : mod.Id;

    /// <summary>
    /// The text key of the reason (the engine's texts, <c>!engine.mods.LeftOutReason.*</c>): <c>{0}</c> the mod with its version,
    /// <c>{1}</c> the versions it asks for in words, <c>{2}</c> the version that is there, <c>{3}</c> the other mod's title,
    /// <c>{4}</c> the first line of what a failed load said.
    /// </summary>
    public static string TextKey(LeftOutReason reason) => $"!engine.mods.LeftOutReason.{reason}";

    /// <summary>
    /// The line for the player, in the game's language: which mod, what it asks for and what is there.
    /// </summary>
    public string Text => Locale.Format(TextKey(Reason), Version is null ? Title : $"{Title} {Version}",
        Range is null ? "" : VersionWords.Of(Range), OtherVersion?.ToString() ?? "", OtherTitle, FirstLine(Problem));

    // a load's failure may carry a stack trace, which is the log's; a line longer than the message box bears is cut
    static string FirstLine(string text)
    {
        const int Longest = 300;
        var line = text.Split('\n')[0].Trim();
        return line.Length <= Longest ? line : line[..Longest] + " …";
    }

    /// <summary>
    /// The text key of the message about left-out mods: <c>{0}</c> the lines (<see cref="Text"/>), <c>{1}</c> the file for mod authors.
    /// </summary>
    public const string MessageKey = "!engine.modsleftout";

    /// <summary>
    /// The message for the player about the mods left out: each with its reason, what to do about it, and where a mod's author
    /// reads on.
    /// </summary>
    /// <param name="mods">the mods left out</param>
    /// <param name="authorsFile">the file of the SDK that lists what changed for mods, as a path in the game folder</param>
    public static string Message(IEnumerable<LeftOutMod> mods, string authorsFile) =>
        Locale.Format(MessageKey, string.Join("\n", mods.Select(m => "– " + m.Text)), authorsFile);

    /// <summary>
    /// The line of the log.
    /// </summary>
    public override string ToString() => $"[{Id}] left out: {Problem}";
}

/// <summary>
/// The outcome of loading the player's set (<see cref="PlayerSetLoad.Load"/>).
/// </summary>
/// <param name="Loaded">the ids of the mods that are loaded, in load order</param>
/// <param name="LeftOut">the enabled mods the set is without</param>
/// <param name="Errors">why nothing is loaded: a problem no mod can be left out for; empty when the set is loaded</param>
public sealed record PlayerSetResult(IReadOnlyList<string> Loaded, IReadOnlyList<LeftOutMod> LeftOut, IReadOnlyList<Diagnostic> Errors);

/// <summary>
/// Loads the player's own set (docs/remake/mods.md §5): what cannot be used is left out, before the load by the manifests
/// (<see cref="LoadOrder.ResolveUsable"/>) and, when a mod's own code or data fails, by loading again without it and without the
/// mods that require it. A map's and a room's set are loaded as they are asked for or not at all
/// (<see cref="LoadOrder.Resolve"/>): there a mod left out would be another game than the others play.
/// </summary>
public static class PlayerSetLoad
{
    /// <summary>
    /// Loads the usable ones of the enabled mods.
    /// </summary>
    /// <param name="catalog">the player's mods</param>
    /// <param name="enabled">the ids the player switched on</param>
    /// <param name="load">loads a set in its load order and returns the load's errors, nothing loaded then; empty when it is loaded</param>
    public static PlayerSetResult Load(ModCatalog catalog, IEnumerable<string> enabled, Func<IReadOnlyList<ModSource>, IReadOnlyList<Diagnostic>> load)
    {
        var ids = enabled.ToList();
        var failed = new List<LeftOutMod>();
        while (true)
        {
            var (order, leftOut, errors) = LoadOrder.ResolveUsable(catalog, ids, failed);
            if (errors.HasErrors) return new(Array.Empty<string>(), leftOut, errors.Errors.ToList());
            var problems = load(order).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
            if (problems.Count == 0) return new(order.Select(m => m.Id).ToList(), leftOut, Array.Empty<Diagnostic>());
            // the mods the errors name; an error of nobody's or of the base game's cannot be left out
            var culprits = order.Where(m => m.Origin != ModOrigin.BuiltIn && problems.Exists(p => p.Owner == m.Id))
                .Select(m => LeftOutMod.Of(m, LeftOutReason.Failed, string.Join("\n", problems.Where(p => p.Owner == m.Id)
                    .Select(p => string.IsNullOrEmpty(p.Source) ? p.Message : $"{p.Source}: {p.Message}")))).ToList();
            if (culprits.Count == 0) return new(Array.Empty<string>(), leftOut, problems);
            failed.AddRange(culprits);
        }
    }
}
