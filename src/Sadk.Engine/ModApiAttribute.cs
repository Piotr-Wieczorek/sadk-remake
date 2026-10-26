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
/// The SDK's guide (<c>sdk/README.md</c>, "The supported surface") lists the marked types; the test
/// <c>ModApiSurfaceTests</c> keeps that list and the marks equal.
/// </para>
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum |
                AttributeTargets.Delegate | AttributeTargets.Constructor | AttributeTargets.Method | AttributeTargets.Property |
                AttributeTargets.Field | AttributeTargets.Event, Inherited = false)]
public sealed class ModApiAttribute : Attribute
{
}
