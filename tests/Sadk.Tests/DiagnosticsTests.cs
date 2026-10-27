using Sadk.Engine;

namespace Sadk.Tests;

public class DiagnosticsTests
{
    [Fact]
    public void ADiagnosticReadsAsOwnerSourceMessage()
    {
        Assert.Equal("[vikings] defs/x.xml:12: unknown tribe 'x'", new Diagnostic("vikings", DiagnosticSeverity.Error, "defs/x.xml:12", "unknown tribe 'x'").ToString());
        Assert.Equal("[vikings] unknown tribe 'x'", new Diagnostic("vikings", DiagnosticSeverity.Warning, null, "unknown tribe 'x'").ToString());
        Assert.Equal("the dependencies form a cycle", new Diagnostic("", DiagnosticSeverity.Error, null, "the dependencies form a cycle").ToString());
    }

    [Fact]
    public void TheSinkSeparatesErrorsWarningsAndOwners()
    {
        var d = new Diagnostics();
        d.Warning("a", "odd");
        Assert.False(d.HasErrors);
        d.Error("b", "broken", "src/B.cs(1,1)");
        d.Error("a", "broken too");
        Assert.True(d.HasErrors);
        Assert.Equal(3, d.Count);
        Assert.Equal(new[] { "broken", "broken too" }, d.Errors.Select(x => x.Message));
        Assert.Equal(new[] { "odd" }, d.Warnings.Select(x => x.Message));
        Assert.Equal(new[] { "odd", "broken too" }, d.Of("a").Select(x => x.Message));
        Assert.Equal("src/B.cs(1,1)", d.Of("b").Single().Source);
    }
}
