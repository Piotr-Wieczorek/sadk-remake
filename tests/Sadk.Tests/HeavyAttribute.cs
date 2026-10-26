using Xunit.Abstractions;
using Xunit.Sdk;

namespace Sadk.Tests;

/// <summary>
/// Marks a test that plays whole matches or converts the whole installation (seconds to minutes each), as trait
/// <c>Category=Heavy</c>. The light suite leaves them out and is what every change runs while it is worked on:
/// <code><![CDATA[
/// dotnet test tests/Sadk.Tests --no-build --filter "Category!=Heavy"
/// ]]></code>
/// The full suite (no filter) runs once, when a task is complete and before it merges (docs/development.md "Tests").
/// A new test gets this mark when it takes more than about two seconds.
/// </summary>
[TraitDiscoverer("Sadk.Tests.HeavyDiscoverer", "Sadk.Tests")]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class HeavyAttribute : Attribute, ITraitAttribute
{
}

/// <summary>
/// Gives <see cref="HeavyAttribute"/> its trait.
/// </summary>
public sealed class HeavyDiscoverer : ITraitDiscoverer
{
    /// <inheritdoc/>
    public IEnumerable<KeyValuePair<string, string>> GetTraits(IAttributeInfo traitAttribute)
    {
        yield return new("Category", "Heavy");
    }
}
