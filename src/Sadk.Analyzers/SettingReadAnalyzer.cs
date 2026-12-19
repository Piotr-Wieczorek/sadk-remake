using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Sadk.Analyzers;

/// <summary>
/// Simulation code reads no setting by its name (docs/remake/mods.md §6.2, mod-api M10): a game rule, a named piece or a system
/// takes a startup or match setting as a property (<c>[StartupSetting]</c>, <c>[MatchSetting]</c>), which the engine sets and
/// records; a name read through <c>ModSettings</c> or <c>MatchSettings</c> is the error <see cref="Id"/>. Simulation code is a
/// compilation that references the engine (<c>Sadk.Engine</c>) and not Godot (<c>GodotSharp</c>): core.game's simulation and a
/// mod's simulation assemblies; the engine itself and client code are not.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SettingReadAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// A setting read by its name in simulation code.
    /// </summary>
    public const string Id = "SADK1003";

    static readonly DiagnosticDescriptor ReadByName = new(Id,
        "A setting read by its name in simulation code",
        "{0}.{1} reads a setting by its name in simulation code: take it as a [StartupSetting] or [MatchSetting] property of the rule, piece or system",
        "Sadk.Settings", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Simulation code takes a setting as a property the engine sets and records (docs/remake/mods.md §6.2).");

    // the readers by name: the type's metadata name and its members
    static readonly (string Type, string[] Members)[] Readers =
    {
        ("Sadk.Engine.Mods.ModSettings", new[] { "Get", "Value", "GetMatchDefault", "MatchDefault", "NextValue" }),
        ("Sadk.Engine.Simulation.MatchSettings", new[] { "Get", "Value" }),
    };

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(ReadByName);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            var names = start.Compilation.ReferencedAssemblyNames.Select(a => a.Name).ToList();
            if (!names.Contains("Sadk.Engine") || names.Contains("GodotSharp")) return;
            var readers = Readers.Select(r => (Type: start.Compilation.GetTypeByMetadataName(r.Type), r.Members))
                .Where(r => r.Type is not null).ToList();
            if (readers.Count == 0) return;
            start.RegisterOperationAction(op =>
            {
                var method = ((IInvocationOperation)op.Operation).TargetMethod;
                foreach (var (type, members) in readers)
                    if (SymbolEqualityComparer.Default.Equals(method.ContainingType.OriginalDefinition, type) && members.Contains(method.Name))
                    {
                        op.ReportDiagnostic(Diagnostic.Create(ReadByName, op.Operation.Syntax.GetLocation(), type!.Name, method.Name));
                        return;
                    }
            }, OperationKind.Invocation);
        });
    }
}
