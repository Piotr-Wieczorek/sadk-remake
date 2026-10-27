using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: Xunit.TestCollectionOrderer("Sadk.Tests.HeavyFirstOrderer", "Sadk.Tests")]

namespace Sadk.Tests;

/// <summary>
/// Starts the test collections with the most <see cref="HeavyAttribute"/> tests first. xunit runs the collections (one per
/// class, or one per named <c>[Collection]</c>) in parallel and the tests inside one after another, in the order this gives;
/// with long matches started first the short tests fill the cores at the end instead of one long class running alone.
/// </summary>
public sealed class HeavyFirstOrderer : ITestCollectionOrderer
{
    /// <inheritdoc/>
    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections)
    {
        var types = typeof(HeavyFirstOrderer).Assembly.GetTypes();
        return testCollections
            .Select((c, i) => (Collection: c, Index: i, Weight: HeavyTests(c, types)))
            .OrderByDescending(e => e.Weight).ThenBy(e => e.Index)
            .Select(e => e.Collection)
            .ToList();
    }

    /// <summary>
    /// The heavy tests of a collection: of its class (the default collection is named after it), or of every class that names
    /// the collection.
    /// </summary>
    static int HeavyTests(ITestCollection collection, Type[] types)
    {
        const string ClassCollection = "Test collection for ";
        var name = collection.DisplayName;
        var members = name.StartsWith(ClassCollection, StringComparison.Ordinal)
            ? types.Where(t => t.FullName == name[ClassCollection.Length..])
            : types.Where(t => t.GetCustomAttributesData().Any(a =>
                a.AttributeType == typeof(Xunit.CollectionAttribute) && a.ConstructorArguments[0].Value as string == name));
        return members.Sum(HeavyTests);
    }

    static int HeavyTests(Type type)
    {
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
        return type.IsDefined(typeof(HeavyAttribute))
            ? methods.Count(m => m.IsDefined(typeof(Xunit.FactAttribute)))
            : methods.Count(m => m.IsDefined(typeof(HeavyAttribute)));
    }
}
