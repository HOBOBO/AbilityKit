using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AbilityKit.Demo.Moba.CodeGen
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class MobaPlanActionModuleAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(
                MobaDiagnosticRules.InvalidPlanActionModuleRule,
                MobaDiagnosticRules.InvalidPlanActionModuleShapeRule,
                MobaDiagnosticRules.InvalidPlanActionSelfTypeRule,
                MobaDiagnosticRules.MissingPlanActionConstructorRule,
                MobaDiagnosticRules.MissingPlanActionModuleAttributeRule,
                MobaDiagnosticRules.InvalidPlanActionNameRule);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(StartAnalysis);
        }

        private static void StartAnalysis(CompilationStartAnalysisContext context)
        {
            var attributeType = context.Compilation.GetTypeByMetadataName(
                MobaPlanActionContract.AttributeMetadataName);
            var moduleBaseType = context.Compilation.GetTypeByMetadataName(
                MobaPlanActionContract.ModuleBaseMetadataName);
            var schemaBaseType = context.Compilation.GetTypeByMetadataName(
                MobaPlanActionContract.SchemaBaseMetadataName);
            if (attributeType != null && moduleBaseType != null)
            {
                context.RegisterSymbolAction(symbolContext => AnalyzeModule(symbolContext, attributeType, moduleBaseType),
                    SymbolKind.NamedType);
            }
            if (schemaBaseType == null) return;

            var actionNames = new ConcurrentBag<ActionNameInfo>();
            context.RegisterSyntaxNodeAction(nodeContext => AnalyzeActionName(nodeContext, schemaBaseType, actionNames),
                SyntaxKind.PropertyDeclaration);
            context.RegisterCompilationEndAction(endContext => ReportDuplicateActionNames(endContext, actionNames));
        }

        private static void AnalyzeModule(SymbolAnalysisContext context, INamedTypeSymbol attributeType, INamedTypeSymbol moduleBaseType)
        {
            var type = (INamedTypeSymbol)context.Symbol;
            if (type.TypeKind != TypeKind.Class) return;
            var problem = MobaPlanActionContract.ValidateModule(context.Compilation, type, attributeType, moduleBaseType, out _);
            if (problem != null) context.ReportDiagnostic(Diagnostic.Create(problem, GetLocation(type), type.Name));
        }

        /// <summary>
        /// 读取实际参与编译的重写，不把未成功生成的 Args 声明当作已注册动作。
        /// </summary>
        private static void AnalyzeActionName(SyntaxNodeAnalysisContext context, INamedTypeSymbol schemaBaseType,
            ConcurrentBag<ActionNameInfo> actionNames)
        {
            var declaration = (PropertyDeclarationSyntax)context.Node;
            if (declaration.Identifier.ValueText != "ActionName" ||
                !(context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken) is IPropertySymbol property) ||
                !property.IsOverride || !TryGetPropertyExpression(declaration, out var expression)) return;
            var type = property.ContainingType;
            var schema = MobaPlanActionContract.FindConstructedBase(type, schemaBaseType);
            if (schema == null) return;
            var constant = context.SemanticModel.GetConstantValue(expression, context.CancellationToken);
            if (!constant.HasValue || !(constant.Value is string actionName)) return;

            var location = declaration.Identifier.GetLocation();
            if (string.IsNullOrWhiteSpace(actionName))
            {
                context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidPlanActionNameRule,
                    location, "<empty>", type.Name));
                return;
            }

            var origin = FindActionDeclaration(schema.TypeArguments[0], type, actionName);
            actionNames.Add(new ActionNameInfo(actionName, type.ToDisplayString(), origin ?? location, origin != null));
        }

        private static Location? FindActionDeclaration(ITypeSymbol args, INamedTypeSymbol type, string actionName)
        {
            foreach (var attribute in args.GetAttributes())
            {
                var values = attribute.ConstructorArguments;
                if (values.Length == 0 || !string.Equals(values[0].Value as string, actionName, StringComparison.Ordinal)) continue;
                var name = attribute.AttributeClass?.ToDisplayString();
                if ((name == MobaPlanActionContract.SchemaAttributeName && type.Name == MobaPlanActionContract.GetSchemaName(args.Name) &&
                     SymbolEqualityComparer.Default.Equals(type.ContainingNamespace, args.ContainingNamespace)) ||
                    (name == MobaPlanActionContract.VariantAttributeName && values.Length > 1 &&
                     SymbolEqualityComparer.Default.Equals(values[1].Value as INamedTypeSymbol, type)))
                    return attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation();
            }
            return null;
        }

        private static bool TryGetPropertyExpression(PropertyDeclarationSyntax declaration, out ExpressionSyntax expression)
        {
            var getter = declaration.AccessorList?.Accessors.FirstOrDefault(accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration));
            var singleReturn = getter?.Body?.Statements.Count == 1 ? getter.Body.Statements[0] as ReturnStatementSyntax : null;
            expression = (declaration.ExpressionBody?.Expression ?? getter?.ExpressionBody?.Expression ?? singleReturn?.Expression)!;
            return expression != null;
        }

        private static void ReportDuplicateActionNames(
            CompilationAnalysisContext context,
            IEnumerable<ActionNameInfo> actionNames)
        {
            foreach (var group in actionNames.GroupBy(item => item.ActionName, StringComparer.Ordinal))
            {
                if (!group.Skip(1).Any() || group.All(item => item.FromSchema)) continue;
                var ordered = group.OrderBy(item => item.FromSchema).ThenBy(item => item.TypeName, StringComparer.Ordinal).ToArray();
                var first = ordered[0];
                context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidPlanActionNameRule,
                    first.Location, ordered.Skip(1).Select(item => item.Location), null, first.ActionName, first.TypeName));
            }
        }

        private static Location GetLocation(INamedTypeSymbol type)
        {
            return type.Locations.FirstOrDefault(candidate => candidate.IsInSource) ?? Location.None;
        }

        private sealed class ActionNameInfo
        {
            public ActionNameInfo(string actionName, string typeName, Location location, bool fromSchema)
            {
                ActionName = actionName;
                TypeName = typeName;
                Location = location;
                FromSchema = fromSchema;
            }

            public string ActionName { get; }
            public string TypeName { get; }
            public Location Location { get; }
            public bool FromSchema { get; }
        }
    }
}
