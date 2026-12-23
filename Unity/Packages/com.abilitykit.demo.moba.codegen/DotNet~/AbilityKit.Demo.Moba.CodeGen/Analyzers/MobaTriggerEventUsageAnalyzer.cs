using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace AbilityKit.Demo.Moba.CodeGen
{
    /// <summary>
    /// 约束 MOBA 逻辑运行时中可静态识别的固定事件调用和绑定声明，不推断动态配置或总线通道。
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class MobaTriggerEventUsageAnalyzer : DiagnosticAnalyzer
    {
        /// <summary>
        /// 固定事件的调用、载荷一致性和重复绑定诊断。
        /// </summary>
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(MobaDiagnosticRules.PreferBoundTriggerEventRule,
                MobaDiagnosticRules.InvalidBoundTriggerEventPayloadRule, MobaDiagnosticRules.DuplicateBoundTriggerEventRule,
                MobaDiagnosticRules.PreferBoundTriggerEventPublishRule);

        /// <summary>
        /// 仅在 MOBA 逻辑运行时和 .NET 镜像中注册语义调用点检查。
        /// </summary>
        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(start =>
            {
                var compilation = start.Compilation;
                if (compilation.AssemblyName != "AbilityKit.Demo.Moba.Runtime" &&
                    compilation.AssemblyName != "AbilityKit.Demo.Moba.Core") return;

                var catalog = compilation.GetTypeByMetadataName("AbilityKit.Demo.Moba.Systems.MobaTriggerEventCatalog");
                if (catalog == null || !SymbolEqualityComparer.Default.Equals(catalog.ContainingAssembly, compilation.Assembly)) return;

                var eventIdUtil = compilation.GetTypeByMetadataName("AbilityKit.Demo.Moba.Services.TriggeringIdUtil");
                var stableId = compilation.GetTypeByMetadataName("AbilityKit.Triggering.Eventing.StableStringId");
                var boundEvent = compilation.GetTypeByMetadataName("AbilityKit.Demo.Moba.Services.MobaBoundTriggerEvent`1");
                var eventBus = compilation.GetTypeByMetadataName("AbilityKit.Triggering.Eventing.IEventBus");
                var concreteBus = compilation.GetTypeByMetadataName("AbilityKit.Triggering.Eventing.EventBus");
                var gameplayService = compilation.GetTypeByMetadataName("AbilityKit.Demo.Moba.Gameplay.MobaGameplayService");
                var fixedEvents = CollectFixedEvents(compilation);
                var bindings = new ConcurrentBag<(string EventName, IFieldSymbol Field, Location Site)>();

                start.RegisterOperationAction(operation =>
                {
                    var invocation = (IInvocationOperation)operation.Operation;
                    var method = invocation.TargetMethod;
                    if (boundEvent != null && boundEvent.GetMembers("PublishTyped").Length != 0 &&
                        method.Name == "Publish" && method.Parameters.Length == 2 &&
                        (SymbolEqualityComparer.Default.Equals(method.ContainingType, eventBus) ||
                         SymbolEqualityComparer.Default.Equals(method.ContainingType, concreteBus)) &&
                        !SymbolEqualityComparer.Default.Equals(operation.ContainingSymbol.ContainingType?.OriginalDefinition, boundEvent))
                    {
                        var key = invocation.Arguments.FirstOrDefault(argument => argument.Parameter?.Ordinal == 0);
                        if (key != null && IsBoundKey(ResolveKey(operation, invocation, key.Value), boundEvent))
                            operation.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.PreferBoundTriggerEventPublishRule, invocation.Syntax.GetLocation()));
                        return;
                    }
                    if (method.Parameters.Length == 0 || method.Parameters[0].Type.SpecialType != SpecialType.System_String) return;

                    var owner = method.ContainingType.OriginalDefinition;
                    var isEventId = method.Name == "GetEventEid" && SymbolEqualityComparer.Default.Equals(owner, eventIdUtil);
                    var isStableId = method.Name == "Get" && SymbolEqualityComparer.Default.Equals(owner, stableId);
                    var isConfiguredPublish = method.Name == "PublishGameplayEvent" && SymbolEqualityComparer.Default.Equals(owner, gameplayService);
                    if (!isEventId && !isStableId && !isConfiguredPublish) return;

                    ReportFixedEventArgument(operation, invocation.Arguments, fixedEvents, isStableId);
                }, OperationKind.Invocation);

                start.RegisterOperationAction(operation =>
                {
                    var creation = (IObjectCreationOperation)operation.Operation;
                    if (boundEvent == null || creation.Constructor == null ||
                        !SymbolEqualityComparer.Default.Equals(creation.Constructor.ContainingType.OriginalDefinition, boundEvent)) return;

                    if (!IsStaticBindingDeclaration(operation, creation))
                    {
                        ReportFixedEventArgument(operation, creation.Arguments, fixedEvents, false);
                        return;
                    }

                    if (!TryGetFixedEventArgument(creation.Arguments, fixedEvents, false, out var eventName, out var site) ||
                        fixedEvents[eventName] == null || !(operation.ContainingSymbol is IFieldSymbol field)) return;

                    var expected = fixedEvents[eventName]!.ArgsType;
                    var actual = creation.Constructor.ContainingType.TypeArguments[0];
                    if (!SymbolEqualityComparer.Default.Equals(actual, expected))
                    {
                        operation.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidBoundTriggerEventPayloadRule,
                            site, eventName, actual.ToDisplayString(), expected.ToDisplayString()));
                        return;
                    }

                    var mapping = fixedEvents[eventName]!;
                    var generatedBinding = mapping.Bindings.FirstOrDefault(binding => binding.EventName == eventName);
                    if (generatedBinding != null)
                    {
                        operation.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.DuplicateBoundTriggerEventRule,
                            site, new[] { generatedBinding.Location }, null,
                            eventName, generatedBinding.QualifiedMemberName, field.ToDisplayString()));
                        return;
                    }
                    bindings.Add((eventName, field, site));
                }, OperationKind.ObjectCreation);

                start.RegisterCompilationEndAction(end => ReportDuplicateBindings(end, bindings));
            });
        }

        private static bool IsStaticBindingDeclaration(OperationAnalysisContext operation, IObjectCreationOperation creation)
        {
            if (!(creation.Syntax.Parent is EqualsValueClauseSyntax initializer) ||
                !(initializer.Parent is VariableDeclaratorSyntax declarator)) return false;

            return declarator.Parent?.Parent is FieldDeclarationSyntax &&
                operation.ContainingSymbol is IFieldSymbol field &&
                field.IsStatic && field.IsReadOnly &&
                SymbolEqualityComparer.Default.Equals(field.Type, creation.Type);
        }

        private static void ReportFixedEventArgument(OperationAnalysisContext operation,
            ImmutableArray<IArgumentOperation> arguments, Dictionary<string, MobaEventMapping?> fixedEvents, bool isStableId)
        {
            if (TryGetFixedEventArgument(arguments, fixedEvents, isStableId, out var eventName, out var site))
                operation.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.PreferBoundTriggerEventRule, site, eventName));
        }

        private static bool TryGetFixedEventArgument(ImmutableArray<IArgumentOperation> arguments,
            Dictionary<string, MobaEventMapping?> fixedEvents, bool isStableId, out string eventName, out Location site)
        {
            eventName = string.Empty;
            site = Location.None;
            foreach (var argument in arguments)
            {
                if (argument.Parameter?.Ordinal != 0) continue;
                var constant = argument.Value.ConstantValue;
                if (!constant.HasValue || !(constant.Value is string text) || string.IsNullOrWhiteSpace(text)) return false;

                const string eventPrefix = "event:";
                if (isStableId && !text.StartsWith(eventPrefix, StringComparison.Ordinal)) return false;
                eventName = isStableId ? text.Substring(eventPrefix.Length) : text;
                site = argument.Value.Syntax.GetLocation();
                return fixedEvents.ContainsKey(eventName);
            }
            return false;
        }

        private static bool IsBoundKey(IOperation? value, INamedTypeSymbol boundEvent) =>
            value is IPropertyReferenceOperation property &&
            (property.Property.Name == "Key" || property.Property.Name == "ObjectKey") &&
            SymbolEqualityComparer.Default.Equals(property.Property.ContainingType.OriginalDefinition, boundEvent);

        private static IOperation? ResolveKey(OperationAnalysisContext context, IInvocationOperation invocation, IOperation value)
        {
            if (!(value is ILocalReferenceOperation local) || local.Local.RefKind != RefKind.None) return value;
            IOperation? root = invocation;
            while (root.Parent != null) root = root.Parent;
            IVariableDeclaratorOperation? declaration = null;
            var references = 0;
            foreach (var operation in root.Descendants())
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (operation is IVariableDeclaratorOperation variable && SymbolEqualityComparer.Default.Equals(variable.Symbol, local.Local))
                    declaration = variable;
                if (operation is ILocalReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Local, local.Local) && ++references > 1)
                    return null;
            }
            return references == 1 ? declaration?.Initializer?.Value : null;
        }

        private static void ReportDuplicateBindings(CompilationAnalysisContext context,
            IEnumerable<(string EventName, IFieldSymbol Field, Location Site)> bindings)
        {
            foreach (var group in bindings.GroupBy(binding => binding.EventName, StringComparer.Ordinal))
            {
                var ordered = group.OrderBy(binding => binding.Site.SourceTree?.FilePath, StringComparer.Ordinal)
                    .ThenBy(binding => binding.Site.SourceSpan.Start)
                    .ThenBy(binding => binding.Field.ToDisplayString(), StringComparer.Ordinal).ToArray();
                var first = ordered[0];
                foreach (var other in ordered.Skip(1))
                    context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.DuplicateBoundTriggerEventRule,
                        other.Site, new[] { first.Site }, null, other.EventName,
                        first.Field.ToDisplayString(), other.Field.ToDisplayString()));
            }
        }

        private static Dictionary<string, MobaEventMapping?> CollectFixedEvents(Compilation compilation)
        {
            var result = new Dictionary<string, MobaEventMapping?>(StringComparer.Ordinal);
            var attributeType = compilation.GetTypeByMetadataName(MobaEventMappingContract.AttributeMetadataName);
            var memberType = compilation.GetTypeByMetadataName(MobaEventMappingContract.PrefixMemberMetadataName);
            if (attributeType == null) return result;

            var mappings = new List<MobaEventMapping>();
            foreach (var owner in MobaEventMappingContract.EnumerateSourceTypes(compilation.Assembly.GlobalNamespace))
            foreach (var mapping in MobaEventMappingContract.CollectMappings(owner, attributeType, memberType, (_, _) => { }))
            {
                mappings.Add(mapping);
                if (mapping.IsPrefix)
                {
                    foreach (var eventName in mapping.KnownEvents) result[eventName] = null;
                }
                else result[mapping.EventId] = null;
            }

            foreach (var eventName in result.Keys.ToArray())
            {
                var exact = mappings.Where(mapping => !mapping.IsPrefix && mapping.EventId == eventName).ToArray();
                if (exact.Length != 0)
                {
                    if (exact.Length == 1) result[eventName] = exact[0];
                    continue;
                }

                var prefixes = mappings.Where(mapping => mapping.IsPrefix && eventName.StartsWith(mapping.EventId, StringComparison.Ordinal))
                    .OrderByDescending(mapping => mapping.EventId.Length).ToArray();
                if (prefixes.Length > 0 && (prefixes.Length == 1 || prefixes[0].EventId.Length > prefixes[1].EventId.Length))
                    result[eventName] = prefixes[0];
            }

            return result;
        }
    }
}
