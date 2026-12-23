using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace AbilityKit.Demo.Moba.CodeGen
{
    /// <summary>
    /// 检查直接或间接实现 Entitas.IComponent 的源码类型。
    /// AKSG9201 提示未声明的非平值公共实例字段，AKSG9202 提示非公共字段，
    /// AKSG9203 仅检查 MOBA 组件源目录内组件声明的字段是否可写。
    /// EntitasBlob 仅声明托管状态，不决定生成序列化覆盖范围或回滚提供者。
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class EntitasComponentGuardAnalyzer : DiagnosticAnalyzer
    {
        private const string BlobAttributeName = "EntitasBlob";

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(
                MobaDiagnosticRules.EntitasComponentBlobFieldRule,
                MobaDiagnosticRules.EntitasComponentNonPublicFieldRule,
                MobaDiagnosticRules.EntitasComponentStorageRule);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(start =>
            {
                var component = start.Compilation.GetTypeByMetadataName("Entitas.IComponent");
                if (component?.TypeKind != TypeKind.Interface) return;

                start.RegisterSyntaxNodeAction(node => AnalyzeFieldDeclaration(node, component), SyntaxKind.FieldDeclaration);
            });
        }

        private static void AnalyzeFieldDeclaration(SyntaxNodeAnalysisContext context, INamedTypeSymbol component)
        {
            var fieldDecl = (FieldDeclarationSyntax)context.Node;
            if (fieldDecl.Parent is not BaseTypeDeclarationSyntax typeDecl) return;

            var typeSymbol = context.SemanticModel.GetDeclaredSymbol(typeDecl, context.CancellationToken) as INamedTypeSymbol;
            if (typeSymbol is null || !ImplementsComponent(typeSymbol, component)) return;

            foreach (var variable in fieldDecl.Declaration.Variables)
            {
                var fieldSymbol = context.SemanticModel.GetDeclaredSymbol(variable, context.CancellationToken) as IFieldSymbol;
                if (fieldSymbol is null) continue;

                if (fieldSymbol.DeclaredAccessibility != Accessibility.Public)
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        MobaDiagnosticRules.EntitasComponentNonPublicFieldRule,
                        variable.GetLocation(), typeSymbol.Name, fieldSymbol.Name));
                    continue;
                }

                if ((fieldSymbol.IsStatic || fieldSymbol.IsConst || fieldSymbol.IsReadOnly) &&
                    IsMobaComponentSource(typeDecl, typeSymbol, component, context))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        MobaDiagnosticRules.EntitasComponentStorageRule,
                        variable.Identifier.GetLocation(), typeSymbol.Name, fieldSymbol.Name));
                    continue;
                }

                if (fieldSymbol.IsStatic || fieldSymbol.IsConst) continue;

                if (IsWhitelisted(fieldSymbol.Type, depth: 0, context.CancellationToken)) continue;
                if (HasBlobMarker(typeSymbol) || HasBlobMarker(fieldSymbol) || HasBlobMarker(fieldSymbol.Type)) continue;

                context.ReportDiagnostic(Diagnostic.Create(
                    MobaDiagnosticRules.EntitasComponentBlobFieldRule,
                    variable.GetLocation(),
                    typeSymbol.Name, fieldSymbol.Name, fieldSymbol.Type.ToDisplayString()));
            }
        }

        private static bool IsMobaComponentSource(BaseTypeDeclarationSyntax declaration, INamedTypeSymbol type,
            INamedTypeSymbol component, SyntaxNodeAnalysisContext context)
        {
            if (declaration is not ClassDeclarationSyntax current || type.ContainingType != null || current.TypeParameterList != null ||
                !type.Name.EndsWith("Component", System.StringComparison.Ordinal)) return false;

            const string sourceRoot = "/com.abilitykit.demo.moba.runtime/Runtime/Domain/Components/";
            var path = "/" + declaration.SyntaxTree.FilePath.Replace('\\', '/');
            if (path.IndexOf(sourceRoot, System.StringComparison.OrdinalIgnoreCase) < 0) return false;

            if (current.BaseList == null) return false;
            foreach (var entry in current.BaseList.Types)
            {
                var symbol = context.SemanticModel.GetTypeInfo(entry.Type, context.CancellationToken).Type;
                if (SymbolEqualityComparer.Default.Equals(symbol, component)) return true;
            }
            return false;
        }

        private static bool ImplementsComponent(INamedTypeSymbol type, INamedTypeSymbol component)
        {
            foreach (var iface in type.AllInterfaces)
                if (SymbolEqualityComparer.Default.Equals(iface, component)) return true;
            return false;
        }

        private static bool HasBlobMarker(ISymbol symbol)
        {
            foreach (var attr in symbol.GetAttributes())
            {
                var name = attr.AttributeClass?.Name;
                if (name == BlobAttributeName || name == BlobAttributeName + "Attribute") return true;
            }
            return false;
        }

        /// <summary>
        /// 按字段形状检查平值，不推断序列化覆盖。引用程序集只接受有可验证公共实例字段的结构体，
        /// 不把空元数据、隐藏状态或外部引用类型当成平值证明。
        /// </summary>
        private static bool IsWhitelisted(ITypeSymbol type, int depth, System.Threading.CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (depth > 4) return false;

            if (type.SpecialType != SpecialType.None)
                return type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or
                    SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 or
                    SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or
                    SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Single or
                    SpecialType.System_Double or SpecialType.System_Decimal or SpecialType.System_String;
            if (type.TypeKind == TypeKind.Enum) return true;
            if (type.TypeKind == TypeKind.Array)
            {
                return IsWhitelisted(((IArrayTypeSymbol)type).ElementType, depth + 1, ct);
            }
            if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct)) return false; // 接口/委托等不放行
            if (type is not INamedTypeSymbol named) return false;
            if (HasBlobMarker(named)) return true;
            if (named.Locations.Length == 0) return false;
            var fromMetadata = named.Locations[0].IsInMetadata;
            if (fromMetadata && (named.TypeKind != TypeKind.Struct || named.IsRefLikeType)) return false;

            var hasPublicField = false;
            foreach (var member in named.GetMembers())
            {
                if (member is not IFieldSymbol field || field.IsStatic || field.IsConst) continue;
                if (field.DeclaredAccessibility != Accessibility.Public)
                {
                    if (fromMetadata) return false;
                    continue;
                }
                hasPublicField = true;
                if (!IsWhitelisted(field.Type, depth + 1, ct)) return false;
            }
            return !fromMetadata || hasPublicField;
        }
    }
}
