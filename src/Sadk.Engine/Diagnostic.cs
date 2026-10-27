namespace Sadk.Engine;

/// <summary>
/// How much a <see cref="Diagnostic"/> matters: an error stops the load of its stage, a warning is reported and the load
/// goes on.
/// </summary>
[ModApi]
public enum DiagnosticSeverity
{
    Error,
    Warning,
}

/// <summary>
/// One problem a load stage found (mod set, catalog, load order, registry, intents, simulation catalog, data files, mod
/// code): who it concerns, how severe it is, where it was found and what is wrong.
/// </summary>
/// <param name="Owner">The mod (or the engine) the problem belongs to; empty when it belongs to no mod.</param>
/// <param name="Severity">Whether it stops the load.</param>
/// <param name="Source">Where it was found when the stage knows: a file and line (<c>defs/x.xml:12</c>), a source position
/// (<c>src/File.cs(5,60)</c>), a registry entry or a folder; null otherwise.</param>
/// <param name="Message">What is wrong.</param>
[ModApi]
public sealed record Diagnostic(string Owner, DiagnosticSeverity Severity, string? Source, string Message)
{
    /// <summary>
    /// The log line: <c>[owner] source: message</c>, each part left out when there is none.
    /// </summary>
    public override string ToString() =>
        (Owner.Length > 0 ? $"[{Owner}] " : "") + (Source is { Length: > 0 } ? $"{Source}: " : "") + Message;
}
