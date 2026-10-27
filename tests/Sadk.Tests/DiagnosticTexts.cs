using Sadk.Engine;

namespace Sadk.Tests;

/// <summary>
/// The diagnostics as the log lines a player reads (<see cref="Diagnostic.ToString"/>), for the tests that assert on a
/// message's text.
/// </summary>
static class DiagnosticTexts
{
    public static List<string> Texts(this IEnumerable<Diagnostic> diagnostics) => diagnostics.Select(d => d.ToString()).ToList();
}
