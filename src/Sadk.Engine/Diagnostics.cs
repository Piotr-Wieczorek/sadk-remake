using System.Collections;

namespace Sadk.Engine;

/// <summary>
/// The sink the load stages of one mod set report into (mod catalog, load order, registry, intents, simulation
/// catalog, data files and mod code): errors and warnings in the order they were found, each with its owner and source,
/// so a tool can show one mod's problems or only the errors.
/// </summary>
public sealed class Diagnostics : IReadOnlyList<Diagnostic>
{
    readonly List<Diagnostic> items = new();

    public int Count => items.Count;
    public Diagnostic this[int index] => items[index];
    public IEnumerator<Diagnostic> GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Whether any error was reported (warnings do not count).
    /// </summary>
    public bool HasErrors => items.Exists(d => d.Severity == DiagnosticSeverity.Error);

    public IEnumerable<Diagnostic> Errors => items.Where(d => d.Severity == DiagnosticSeverity.Error);
    public IEnumerable<Diagnostic> Warnings => items.Where(d => d.Severity == DiagnosticSeverity.Warning);

    /// <summary>
    /// The diagnostics of one mod (or of the engine: its id), as <see cref="Diagnostic.Owner"/> names it.
    /// </summary>
    public IEnumerable<Diagnostic> Of(string owner) => items.Where(d => d.Owner == owner);

    public void Add(Diagnostic diagnostic) => items.Add(diagnostic);
    public void AddRange(IEnumerable<Diagnostic> diagnostics) => items.AddRange(diagnostics);

    public void Error(string owner, string message, string? source = null) =>
        items.Add(new Diagnostic(owner, DiagnosticSeverity.Error, source, message));

    public void Warning(string owner, string message, string? source = null) =>
        items.Add(new Diagnostic(owner, DiagnosticSeverity.Warning, source, message));
}
