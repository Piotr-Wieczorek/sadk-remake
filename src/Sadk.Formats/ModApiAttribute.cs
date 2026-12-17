namespace Sadk.Engine;

/// <summary>
/// Marks the supported surface for mods (mods.md §11 "The supported surface"): the types and members that mods are meant
/// to call, implement or subclass, and that they can rely on across versions.
/// <para>
/// A change to a marked type or member (its removal, a new signature, a changed meaning) is a breaking change and is named
/// in the release notes. On a type the mark covers its public members. Everything else stays public, so a mod can reach
/// it (and change it with HarmonyX where it must), but unmarked code may change in any version without notice.
/// </para>
/// <para>
/// A marked record grows without breaking the mods that build or read it (mod-surface.md §3.1 P3): the positional parameters
/// of a marked query, event or context are frozen (no new one, none reordered or retyped); a new field is a
/// <c>{ get; init; }</c> property whose default means "as the original", so <c>new Query(a, b)</c> and <c>q with { … }</c>
/// keep compiling; a marked enum's values are only appended, their numbers fixed. A member to be removed carries
/// <c>[Obsolete("…", DiagnosticId = "SADKnnnn")]</c> for one released version first (decision 8).
/// </para>
/// <para>
/// The SDK's guide (<c>sdk/README.md</c>, "The supported surface") lists the marked types; the test
/// <c>ModApiSurfaceTests</c> keeps that list and the marks equal, and every type a marked member names in its signature is
/// marked too or on that test's written list of exceptions.
/// </para>
/// <para>
/// The attribute is declared in <c>Sadk.Formats</c>, the bottom of the engine's dependency graph, so a format type can be
/// marked; it keeps the namespace <c>Sadk.Engine</c>, and <c>Sadk.Engine</c> forwards it here, so a mod built against an
/// engine that declared it there still finds it.
/// </para>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum |
                AttributeTargets.Delegate | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property |
                AttributeTargets.Field | AttributeTargets.Event, Inherited = false)]
public sealed class ModApiAttribute : Attribute
{
    /// <summary>
    /// The version (<c>major.minor</c> of <c>Sadk.Engine.Mods.EngineInfo.Version</c>) whose release first carried the mark. A mark
    /// without it dates from 0.2, the first versioned release, so only marks added after 0.2 name it:
    /// <c>[ModApi(Since = "0.3")]</c>. The guide's list shows it.
    /// </summary>
    public string? Since { get; init; }
}
