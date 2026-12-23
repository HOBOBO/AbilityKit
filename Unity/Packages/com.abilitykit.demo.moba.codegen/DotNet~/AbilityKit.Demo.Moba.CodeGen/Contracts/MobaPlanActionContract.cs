using System.Linq;
using Microsoft.CodeAnalysis;

namespace AbilityKit.Demo.Moba.CodeGen
{
    internal static class MobaPlanActionContract
    {
        public const string SchemaAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.GenerateMobaPlanActionSchemaAttribute";
        public const string VariantAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionSchemaVariantAttribute";
        public const string AttributeMetadataName =
            "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.PlanActionModuleAttribute";
        public const string ModuleBaseMetadataName =
            "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionModuleBase`2";
        public const string SchemaBaseMetadataName =
            "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionSchemaBase`1";
        public const string ManifestMetadataName =
            "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaGeneratedPlanActionManifest";

        public static INamedTypeSymbol? FindConstructedBase(
            INamedTypeSymbol type,
            INamedTypeSymbol baseType)
        {
            for (var current = type.BaseType; current != null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, baseType))
                {
                    return current;
                }
            }

            return null;
        }

        /// <summary>
        /// 从同一份模块声明判断清单能否调用 Add&lt;TModule&gt;。未参与注册的普通类没有特性也没有诊断。
        /// </summary>
        public static DiagnosticDescriptor? ValidateModule(Compilation compilation, INamedTypeSymbol type,
            INamedTypeSymbol attributeType, INamedTypeSymbol moduleBaseType, out AttributeData? attribute)
        {
            attribute = type.GetAttributes().FirstOrDefault(candidate =>
                SymbolEqualityComparer.Default.Equals(candidate.AttributeClass, attributeType));
            var constructedBase = FindConstructedBase(type, moduleBaseType);
            if (constructedBase == null)
                return attribute == null ? null : MobaDiagnosticRules.InvalidPlanActionModuleRule;
            if (attribute == null) return MobaDiagnosticRules.MissingPlanActionModuleAttributeRule;
            if (!GeneratedCodeSymbolRules.IsConcreteNonGeneric(type) || !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
                return MobaDiagnosticRules.InvalidPlanActionModuleShapeRule;
            if (!SymbolEqualityComparer.Default.Equals(constructedBase.TypeArguments[1], type))
                return MobaDiagnosticRules.InvalidPlanActionSelfTypeRule;
            if (!GeneratedCodeSymbolRules.HasPublicParameterlessConstructor(type))
                return MobaDiagnosticRules.MissingPlanActionConstructorRule;
            return null;
        }

        /// <summary>
        /// 根据 Args 名称定位主 Schema 分部类，供生成和诊断回溯共用。
        /// </summary>
        public static string GetSchemaName(string argsName) => argsName.EndsWith("Args", System.StringComparison.Ordinal)
                ? argsName.Substring(0, argsName.Length - 4) + "Schema"
                : argsName + "Schema";

        public static int ResolveOrder(AttributeData attribute)
        {
            return attribute.ConstructorArguments.Length > 0 &&
                   attribute.ConstructorArguments[0].Value is int value
                ? value
                : 0;
        }
    }
}
