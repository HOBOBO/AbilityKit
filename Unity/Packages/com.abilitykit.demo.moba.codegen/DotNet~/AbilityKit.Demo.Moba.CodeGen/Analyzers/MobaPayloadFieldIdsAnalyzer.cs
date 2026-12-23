using System.Collections.Immutable;
using System.Collections.Concurrent;
using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AbilityKit.Demo.Moba.CodeGen
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class MobaPayloadFieldIdsAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
            MobaDiagnosticRules.InvalidPayloadFieldIdsDeclarationRule);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(startContext =>
            {
                var accessorAttribute = startContext.Compilation.GetTypeByMetadataName(MobaPayloadFieldIdsContract.AccessorAttributeMetadataName);
                if (accessorAttribute == null || !SymbolEqualityComparer.Default.Equals(
                        accessorAttribute.ContainingAssembly, startContext.Compilation.Assembly))
                {
                    return;
                }

                var owners = new ConcurrentBag<(INamedTypeSymbol Payload, INamedTypeSymbol Accessor)>();
                startContext.RegisterCompilationEndAction(endContext =>
                {
                    foreach (var group in owners.GroupBy(owner => owner.Payload, SymbolEqualityComparer.Default))
                    {
                        var ordered = group.OrderBy(owner => owner.Accessor.ToDisplayString(), System.StringComparer.Ordinal).ToArray();
                        foreach (var owner in ordered.Skip(1))
                        {
                            endContext.ReportDiagnostic(Diagnostic.Create(
                                MobaDiagnosticRules.InvalidPayloadFieldIdsDeclarationRule,
                                GetLocation(owner.Accessor), new[] { GetLocation(ordered[0].Accessor) }, null,
                                owner.Accessor.Name, $"payload '{owner.Payload.Name}' already has a complete accessor '{ordered[0].Accessor.Name}'"));
                        }
                    }
                });
                startContext.RegisterSymbolAction(
                    symbolContext => AnalyzeNamedType(
                        symbolContext,
                        startContext.Compilation,
                        accessorAttribute, owners),
                    SymbolKind.NamedType);
            });
        }

        private static void AnalyzeNamedType(
            SymbolAnalysisContext context,
            Compilation compilation,
            INamedTypeSymbol accessorAttribute,
            ConcurrentBag<(INamedTypeSymbol Payload, INamedTypeSymbol Accessor)> owners)
        {
            if (!(context.Symbol is INamedTypeSymbol type) ||
                !type.Locations.Any(location => location.IsInSource))
            {
                return;
            }

            var accessorAttributes = type.GetAttributes().Where(candidate =>
                SymbolEqualityComparer.Default.Equals(candidate.AttributeClass, accessorAttribute)).ToArray();
            if (accessorAttributes.Length > 0)
            {
                if (MobaPayloadFieldIdsContract.TryBuildAccessorMappings(compilation, type, accessorAttributes, out var mappings, out var error))
                    owners.Add((mappings[0].PayloadType, type));
                else
                    context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidPayloadFieldIdsDeclarationRule,
                        GetLocation(type), type.Name, error));
            }
        }

        private static Location GetLocation(INamedTypeSymbol type)
        {
            return type.Locations.FirstOrDefault(location => location.IsInSource) ?? Location.None;
        }
    }
}
