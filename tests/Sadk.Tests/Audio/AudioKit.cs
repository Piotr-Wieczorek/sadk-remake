using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Audio;

namespace Sadk.Tests.Audio;

/// <summary>
/// The base game's audio rules as a loaded set resolves them (<see cref="PresentationRules.Resolve"/> over core.game's client
/// code), for sound systems made by tests.
/// </summary>
static class AudioKit
{
    static readonly Lazy<PresentationRules> coreGame = new(() =>
    {
        var diagnostics = new Diagnostics();
        var types = AssemblyTypes.LoadableTypes(typeof(Core.Game.Rendering.Audio.CoreGameAudible).Assembly).OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        var rules = PresentationRules.Resolve(new[] { ("core.game", (IReadOnlyList<Type>)types) }, null, diagnostics);
        if (diagnostics.Count > 0) throw new InvalidOperationException(string.Join("\n", diagnostics.Texts()));
        return rules;
    });

    /// <summary>
    /// core.game's presentation rules, resolved once.
    /// </summary>
    public static PresentationRules CoreGame => coreGame.Value;

    /// <summary>
    /// core.game's audio rules.
    /// </summary>
    public static AudioRules Rules { get; } = AudioRules.From(CoreGame, line => throw new InvalidOperationException(line));
}
