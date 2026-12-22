using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: Xunit.TestFramework("Sadk.Tests.ParallelHeavyTests", "Sadk.Tests")]

namespace Sadk.Tests;

/// <summary>
/// xunit's framework with every <see cref="HeavyAttribute"/> test case in a collection of its own, so the long tests of one
/// class, and the cases of one long theory, run in parallel; xunit itself runs a class's tests one after another. The light
/// tests keep their class as the unit, and a class stays whole when it names a <c>[Collection]</c> or has a fixture
/// (<c>IClassFixture</c>, which would be made once for each part). A heavy test must so not share changing static state with the
/// others of its class; one that must names a collection. <see cref="HeavyFirstOrderer"/> starts the longest first.
/// </summary>
public sealed class ParallelHeavyTests(IMessageSink diagnostics) : XunitTestFramework(diagnostics)
{
    /// <inheritdoc/>
    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName) =>
        new Executor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);

    sealed class Executor(AssemblyName assembly, ISourceInformationProvider sources, IMessageSink diagnostics)
        : XunitTestFrameworkExecutor(assembly, sources, diagnostics)
    {
        // the case's method is set only by its own classes and by its deserialization
        static readonly PropertyInfo TestMethodOf = typeof(TestMethodTestCase).GetProperty(nameof(TestMethodTestCase.TestMethod))!;

        static bool HasFixture(ITypeInfo type) =>
            type.Interfaces.Any(i => i.IsGenericType && i.ToRuntimeType()?.GetGenericTypeDefinition() == typeof(Xunit.IClassFixture<>));

        protected override void RunTestCases(IEnumerable<IXunitTestCase> testCases, IMessageSink sink, ITestFrameworkExecutionOptions options)
        {
            var cases = testCases.ToList();
            foreach (var test in cases)
            {
                var (method, type) = (test.TestMethod, test.TestMethod.TestClass);
                if (!HeavyFirstOrderer.IsHeavy(test) || HasFixture(type.Class)
                    || !type.TestCollection.DisplayName.StartsWith(HeavyFirstOrderer.ClassCollection, StringComparison.Ordinal)) continue;
                var own = new TestCollection(type.TestCollection.TestAssembly, null, test.DisplayName);
                TestMethodOf.SetValue(test, new TestMethod(new TestClass(own, type.Class), method.Method));
            }
            HeavyFirstOrderer.Take(cases);
            base.RunTestCases(cases, sink, options);
        }
    }
}
