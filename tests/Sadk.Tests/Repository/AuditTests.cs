using Sadk.Audit;

namespace Sadk.Tests.Repository;

/// <summary>
/// The accessibility audit (<c>Sadk.Headless audit</c>, <c>docs/remake/mods.md</c> §14.4) over the
/// repository: it reads every project without unbound places in the audited code and finds the cases the eleven mod ideas
/// found by reading. It does not fail on findings: they are the accessibility pass's work list.
/// </summary>
[Heavy]
public class AuditTests : IClassFixture<AuditTests.Run>
{
    /// <summary>
    /// One audit of the repository for all tests (about 25 s).
    /// </summary>
    public sealed class Run
    {
        public AuditResult Result { get; }

        public Run()
        {
            var dir = AppContext.BaseDirectory;
            while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
            Result = Sadk.Audit.Audit.Run(AuditWorkspace.Load(dir ?? throw new DirectoryNotFoundException("the repository root")));
        }
    }

    readonly AuditResult result;

    public AuditTests(Run run) => result = run.Result;

    IEnumerable<Finding> Of(Category category, string rule) => result.Findings.Where(f => f.Category == category && f.Rule == rule);

    [Fact]
    public void TheBaseGameBindsCompletely()
    {
        foreach (var name in new[] { "Sadk.Simulation", "Sadk.Client", "Sadk.MainMenu", "Sadk.MapEditor" })
        {
            var p = result.Projects.Single(p => p.Name == name);
            Assert.True(p.Files > 0, name);
            Assert.Equal(0, p.Errors);
        }
    }

    [Fact]
    public void FindsTheRadialMenusFixedSlots() =>
        Assert.Contains(Of(Category.FixedLimit, "fixed-array"), f => f.File == "src/Sadk.Client/Selection/MenuSelection.cs" && f.Subject == "string?[4]");

    [Fact]
    public void FindsTheStaticMilitaryFlagRule()
    {
        Assert.Contains(Of(Category.ExtensionPoint, "static-rule"), f => f.Subject == "BuildingRules" && f.Reason.Contains("HasMilitaryFlag"));
        Assert.Contains(Of(Category.ExtensionPoint, "fixed-decision"), f => f.Subject == "BuildingRules.HasMilitaryFlag" && f.Reason.Contains("S 0055fd00"));
    }

    [Fact]
    public void FindsTheOneShipPerRouteDecision() =>
        Assert.Contains(result.Findings, f => f.Subject == "SeaRoutes.CanPlayerAssignShip" && f.Rule is "fixed-decision" or "private-decision" or "call");

    [Fact]
    public void ADecisionCalledOnlyFromANamedPieceIsOpen() =>
        // the street carrier (carrier.street) is replaced by name, so the decisions only it asks are a mod's to change
        Assert.DoesNotContain(Of(Category.ExtensionPoint, "fixed-decision"), f => f.Subject == "StreetCarrier.IsAtDestinationFlag");

    [Fact]
    public void FindsAFixedDecisionWithItsCallers() =>
        Assert.Contains(Of(Category.ExtensionPoint, "fixed-decision"), f => f.Subject == "BuildingRules.HasMilitaryFlag" && f.Reason.Contains("called from BuildingFlags.HasFlag"));

    [Fact]
    public void TheSupplierDecisionIsAStepOfTheGoodsOrders() =>
        // the need dispatcher asks the supplier search through transport.goodsOrders (GoodsOrderService.FindSupplier, since 0.4)
        Assert.DoesNotContain(Of(Category.ExtensionPoint, "fixed-decision"), f => f.Subject == "TransportSystem.NearestConnectedSupplier");

    [Fact]
    public void FindsTheClosedSacrificeCategorySwitch() =>
        // the modifier types' switch went with the modifier kind (docs/remake/mods.md §14.6); the AI's switch over the
        // sacrifice categories remains in the original of the piece ai.sacrificePolicy, which a mod replaces
        Assert.Contains(Of(Category.ClosedDispatch, "enum-switch"), f => f.File.EndsWith("AI/Sacrifices/SacrificePolicyPiece.cs") && f.Subject == "SacrificeCategory");

    [Fact]
    public void FindsCrossSystemCallsThroughPartialClasses() =>
        // a non-public member called from another area, found through the class's parts in other folders too; the village's
        // private ones (VillageSystem's parts in Military and MapScript) are opened, the client's internal ones remain
        Assert.Contains(Of(Category.CrossSystemCall, "call"), f => f.Area != f.SubjectArea && (f.Reason.StartsWith("private ") || f.Reason.StartsWith("internal ")));

    [Fact]
    public void ListsTheEventsWithTheirEmittersAndHandlers()
    {
        var events = Of(Category.Events, "event").Concat(Of(Category.Events, "never-created")).ToList();
        Assert.Contains(events, f => f.Subject == "BuildingAdded");
        Assert.Contains(Of(Category.Events, "emit").Concat(Of(Category.Events, "create")), f => f.Subject == "BuildingAdded" && f.File.StartsWith("src/Sadk.Simulation/"));
        // the Salzfeld subscribes through core.game's GameSystem.OnBuildingPlaced, whose On<BuildingAdded> is the handler found
        Assert.Contains(Of(Category.Events, "handler"), f => f.Subject == "BuildingAdded");
    }

    [Fact]
    public void ListsTheUnmarkedMembersTheModsUse() =>
        Assert.Contains(Of(Category.UnmarkedSurface, "member").Concat(Of(Category.UnmarkedSurface, "type")),
            f => f.Area is "NavalCombatFix" or "BuilderProfession" or "Salzfeld");

    [Fact]
    public void FindsEntityStateAModCannotSet() =>
        Assert.Contains(Of(Category.EntityState, "restricted-setter"), f => f.Container == "Building");

    [Fact]
    public void TheReportsCarryEveryFinding()
    {
        var json = AuditReport.Json(result);
        Assert.Contains("\"findings\"", json);
        var md = AuditReport.Markdown(result);
        Assert.Contains("## Simulation/Navy", md);
        Assert.Contains("SeaRoutes.CanPlayerAssignShip", md);
    }
}
