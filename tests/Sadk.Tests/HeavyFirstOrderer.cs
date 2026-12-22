using System.Globalization;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: Xunit.TestCollectionOrderer("Sadk.Tests.HeavyFirstOrderer", "Sadk.Tests")]

namespace Sadk.Tests;

/// <summary>
/// Starts the test collections that take longest first. xunit runs the collections in parallel (a class's light tests are one,
/// each heavy test case is one: <see cref="ParallelHeavyTests"/>) and the tests inside one after another; with the long ones
/// started first the short ones fill the cores at the end instead of one long test running alone. How long a test takes is read
/// from <c>timings.txt</c> (the seconds of a measured full run, written by <c>tools/test-times.py --write</c>); a heavy test it
/// does not name counts as <see cref="SecondsOfAHeavyTest"/>. A wrong or old number costs time, never a result.
/// </summary>
public sealed class HeavyFirstOrderer : ITestCollectionOrderer
{
    const double SecondsOfAHeavyTest = 8;

    /// <summary>
    /// How xunit names the collection a class has without a <c>[Collection]</c>.
    /// </summary>
    internal const string ClassCollection = "Test collection for ";

    static readonly Dictionary<Guid, double> Seconds = new();

    /// <summary>
    /// Whether a test carries <see cref="HeavyAttribute"/>, itself or by its class.
    /// </summary>
    internal static bool IsHeavy(ITestCase test) => test.Traits.TryGetValue("Category", out var categories) && categories.Contains("Heavy");

    /// <summary>
    /// The tests of the run about to start: how long each collection of them takes.
    /// </summary>
    internal static void Take(IEnumerable<ITestCase> tests)
    {
        var measured = Measured();
        Seconds.Clear();
        foreach (var test in tests)
        {
            var collection = test.TestMethod.TestClass.TestCollection.UniqueID;
            Seconds[collection] = Seconds.GetValueOrDefault(collection)
                + (measured.TryGetValue(test.DisplayName, out var took) ? took : IsHeavy(test) ? SecondsOfAHeavyTest : 0);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        testCollections.OrderByDescending(c => Seconds.GetValueOrDefault(c.UniqueID)).ToList();

    // lines "<seconds> <test>"; empty without the file
    static Dictionary<string, double> Measured()
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        var file = Path.Combine(AppContext.BaseDirectory, "timings.txt");
        if (!File.Exists(file)) return result;
        foreach (var line in File.ReadLines(file))
            if (line.Split(' ', 2) is [var seconds, var test] && double.TryParse(seconds, CultureInfo.InvariantCulture, out var s))
                result[test] = s;
        return result;
    }
}
