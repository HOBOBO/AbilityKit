using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AbilityKit.Demo.Moba.CodeGen
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class MobaEventMappingAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(
            MobaDiagnosticRules.InvalidEventMappingRule,
            MobaDiagnosticRules.DuplicateEventMappingRule);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(startContext =>
            {
                var attributeType = startContext.Compilation.GetTypeByMetadataName(
                    MobaEventMappingContract.AttributeMetadataName);
                var memberType = startContext.Compilation.GetTypeByMetadataName(MobaEventMappingContract.PrefixMemberMetadataName);
                if (attributeType == null && memberType == null)
                {
                    return;
                }

                var mappings = new ConcurrentBag<MobaEventMapping>();
                startContext.RegisterSymbolAction(
                    symbolContext => AnalyzeNamedType(symbolContext, attributeType, memberType, mappings),
                    SymbolKind.NamedType);
                startContext.RegisterCompilationEndAction(endContext => ReportDuplicates(endContext, mappings));
            });
        }

        private static void AnalyzeNamedType(
            SymbolAnalysisContext context,
            INamedTypeSymbol? attributeType,
            INamedTypeSymbol? memberType,
            ConcurrentBag<MobaEventMapping> mappings)
        {
            if (!(context.Symbol is INamedTypeSymbol type) ||
                !type.Locations.Any(location => location.IsInSource))
            {
                return;
            }

            foreach (var mapping in MobaEventMappingContract.CollectMappings(type, attributeType, memberType,
                         (location, error) => context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidEventMappingRule, location, type.Name, error))))
                mappings.Add(mapping);
        }

        private static void ReportDuplicates(
            CompilationAnalysisContext context,
            IEnumerable<MobaEventMapping> mappings)
        {
            foreach (var group in MobaEventMappingContract.FindBindingConflicts(mappings))
            {
                var entries = group.OrderBy(binding => binding.EventName, StringComparer.Ordinal).ToArray();
                context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidEventMappingRule,
                    entries[1].Location, new[] { entries[0].Location }, null,
                    entries[1].Mapping.OwnerType.Name, $"BindingMember '{group.Key}' is declared for multiple event IDs"));
            }
            foreach (var (binding, shadow) in MobaEventMappingContract.FindShadowedBindings(mappings.ToArray()))
                context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidEventMappingRule,
                    binding.Location, new[] { shadow.DeclarationLocation }, null, binding.Mapping.OwnerType.Name,
                    $"MobaTriggerPrefixMember '{binding.EventName}' is shadowed by mapping '{shadow.EventId}'"));
            foreach (var group in MobaEventMappingContract.FindGlobalObjectConflicts(mappings))
            {
                var entries = group.OrderBy(mapping => mapping.QualifiedOwnerTypeName, StringComparer.Ordinal)
                    .ThenBy(MobaEventMappingContract.GetDuplicateKey, StringComparer.Ordinal).ToArray();
                context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidEventMappingRule,
                    GetLocation(entries[1].OwnerType), entries[1].OwnerType.Name,
                    $"global object channel for '{group.Key}' is declared more than once"));
            }
            foreach (var group in MobaEventMappingContract.EnumeratePublicationDeclarations(mappings)
                         .GroupBy(entry => entry.EventName, StringComparer.Ordinal)
                         .Where(group => group.Select(entry => entry.Publication).Distinct().Count() > 1))
            {
                var entries = group.ToArray();
                context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidEventMappingRule,
                    entries[1].Location, new[] { entries[0].Location }, null, entries[1].OwnerName,
                    $"publication capability for '{group.Key}' is declared with conflicting values"));
            }
            foreach (var group in mappings.GroupBy(
                         MobaEventMappingContract.GetDuplicateKey,
                         StringComparer.Ordinal))
            {
                var entries = group
                    .OrderBy(mapping => mapping.QualifiedOwnerTypeName, StringComparer.Ordinal)
                    .ThenBy(mapping => mapping.ArgsType.ToDisplayString(), StringComparer.Ordinal)
                    .ToArray();
                if (entries.Length <= 1) continue;

                context.ReportDiagnostic(Diagnostic.Create(
                    MobaDiagnosticRules.DuplicateEventMappingRule,
                    GetLocation(entries[1].OwnerType),
                    entries[0].EventId));
            }
        }

        private static Location GetLocation(INamedTypeSymbol type)
        {
            return type.Locations.FirstOrDefault(location => location.IsInSource) ?? Location.None;
        }
    }
}
