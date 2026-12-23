using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AbilityKit.Demo.Moba.CodeGen
{
    internal static class MobaPayloadFieldIdsContract
    {
        public const string AccessorAttributeMetadataName = "AbilityKit.Demo.Moba.GeneratePayloadAccessorAttribute";

        public static bool TryBuildAccessorMappings(
            Compilation compilation,
            INamedTypeSymbol accessorType,
            IReadOnlyList<AttributeData> attributes,
            out IReadOnlyList<PayloadAccessorMapping> mappings,
            out string error)
        {
            if (accessorType.TypeKind != TypeKind.Class || accessorType.IsRecord || accessorType.ContainingType != null ||
                accessorType.IsGenericType || accessorType.IsStatic || !IsPartial(accessorType))
            {
                mappings = Array.Empty<PayloadAccessorMapping>();
                error = "the complete accessor must be a non-generic top-level partial instance class";
                return false;
            }
            var instanceDynamic = HasAccessorOption(accessorType, "InstanceDynamicNumericFields");
            if (instanceDynamic && (HasAccessorOption(accessorType, "ObjectOnly") || HasAccessorOption(accessorType, "DynamicDoubleFields")))
            {
                mappings = Array.Empty<PayloadAccessorMapping>();
                error = "instance dynamic numeric fields cannot combine with ObjectOnly or DynamicDoubleFields";
                return false;
            }
            var (prefix, provider) = GetDynamicFieldOptions(accessorType);
            if (HasAccessorOption(accessorType, "DynamicDoubleFields") && !HasAccessorOption(accessorType, "ObjectOnly") && (prefix == null || provider == null))
            {
                mappings = Array.Empty<PayloadAccessorMapping>();
                error = "registered dynamic double fields require a configured field catalog";
                return false;
            }
            if (prefix != null || provider != null)
            {
                var config = compilation.GetTypeByMetadataName("AbilityKit.Demo.Moba.Config.Core.MobaConfigDatabase");
                var enumerable = compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1")?.Construct(compilation.GetSpecialType(SpecialType.System_String));
                if (string.IsNullOrWhiteSpace(prefix) || provider == null || config == null || enumerable == null ||
                    !(instanceDynamic || HasAccessorOption(accessorType, "DynamicDoubleFields")) ||
                    !compilation.IsSymbolAccessibleWithin(provider, compilation.Assembly) ||
                    !provider.GetMembers("EnumerateNames").OfType<IMethodSymbol>().Any(method => method.IsStatic && method.Arity == 0 &&
                        method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                        SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, config) &&
                        SymbolEqualityComparer.Default.Equals(method.ReturnType, enumerable) &&
                        compilation.IsSymbolAccessibleWithin(method, compilation.Assembly)))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = "configured dynamic fields require a non-empty prefix, a dynamic reader, and an accessible static IEnumerable<string> EnumerateNames(MobaConfigDatabase) provider";
                    return false;
                }
            }
            if (accessorType.IsAbstract || (!instanceDynamic && !accessorType.InstanceConstructors.Any(ctor => ctor.Parameters.Length == 0 &&
                compilation.IsSymbolAccessibleWithin(ctor, compilation.Assembly))))
            {
                mappings = Array.Empty<PayloadAccessorMapping>();
                error = "the complete accessor must have an accessible parameterless constructor for generated registration";
                return false;
            }
            if (!SymbolEqualityComparer.Default.Equals(attributes[0].AttributeClass?.ContainingAssembly, compilation.Assembly))
            {
                mappings = Array.Empty<PayloadAccessorMapping>();
                error = "complete payload accessors must be declared in the manifest owning assembly";
                return false;
            }
            var result = new List<PayloadAccessorMapping>(attributes.Count);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var attribute in attributes)
            {
                if (attribute.ConstructorArguments.Length != 6 ||
                    !(attribute.ConstructorArguments[0].Value is INamedTypeSymbol payloadType) ||
                    !(attribute.ConstructorArguments[1].Value is INamedTypeSymbol catalogType) ||
                    !(attribute.ConstructorArguments[2].Value is string fieldName) ||
                    !(attribute.ConstructorArguments[3].Value is string sourceMember) ||
                    !(attribute.ConstructorArguments[4].Value is int valueKind) ||
                    !(attribute.ConstructorArguments[5].Value is bool includeLegacyId))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = "payload accessor constructor arguments could not be resolved";
                    return false;
                }

                if (string.IsNullOrWhiteSpace(fieldName) || string.IsNullOrWhiteSpace(sourceMember))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = "payload field name and source member are required";
                    return false;
                }

                var catalogField = catalogType.GetMembers(fieldName).OfType<IFieldSymbol>().FirstOrDefault();
                if (catalogField == null || !catalogField.IsConst || catalogField.Type.SpecialType != SpecialType.System_String ||
                    !(catalogField.ConstantValue is string path) || string.IsNullOrWhiteSpace(path) ||
                    !compilation.IsSymbolAccessibleWithin(catalogField, accessorType) ||
                    !HasFieldIdMethod(compilation, accessorType, catalogType, "FieldId") ||
                    (includeLegacyId && !HasFieldIdMethod(compilation, accessorType, catalogType, "LegacyFieldId")))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = $"'{catalogType.Name}.{fieldName}' must be a const string field";
                    return false;
                }

                var sourceIsReader = attribute.NamedArguments.FirstOrDefault(argument => argument.Key == "SourceIsReader").Value.Value is true;
                IReadOnlyList<(string Name, bool IsReferenceType)> sourcePath = Array.Empty<(string, bool)>();
                if (sourceIsReader ? !HasSourceReader(accessorType, payloadType, sourceMember, valueKind) :
                    !TryResolveSourcePath(compilation, accessorType, payloadType, sourceMember, out sourcePath, out var sourceType) ||
                    !IsValueKindCompatible(valueKind, sourceType))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = $"source member '{payloadType.Name}.{sourceMember}' is missing or incompatible with value kind {valueKind}";
                    return false;
                }

                if (result.Count > 0 && !SymbolEqualityComparer.Default.Equals(result[0].PayloadType, payloadType))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = "a complete accessor must declare exactly one payload type";
                    return false;
                }
                var label = attribute.NamedArguments.FirstOrDefault(argument => argument.Key == "FieldIdLabel").Value.Value as string;
                var availability = attribute.NamedArguments.FirstOrDefault(argument => argument.Key == "AvailableWhen").Value.Value as string;
                IReadOnlyList<(string Name, bool IsReferenceType)> availabilityPath = Array.Empty<(string, bool)>();
                if (availability != null && (!TryResolveSourcePath(compilation, accessorType, payloadType, availability,
                        out availabilityPath, out var availabilityType) || availabilityType.SpecialType != SpecialType.System_Boolean))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = $"availability member '{payloadType.Name}.{availability}' must be a readable instance boolean member path";
                    return false;
                }
                if (valueKind == 6 && !string.IsNullOrEmpty(label))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = "double-only fields cannot be selected as integer field IDs";
                    return false;
                }
                var key = path;
                if (!keys.Add(key) || result.Any(mapping => mapping.FieldName == fieldName))
                {
                    mappings = Array.Empty<PayloadAccessorMapping>();
                    error = $"payload field '{fieldName}' is mapped more than once for '{payloadType.Name}'";
                    return false;
                }

                var authoringDirectOnly = attribute.NamedArguments.FirstOrDefault(argument => argument.Key == "AuthoringDirectOnly").Value.Value is true;
                result.Add(new PayloadAccessorMapping(payloadType, catalogType, fieldName, sourcePath, valueKind, includeLegacyId, label, availabilityPath, authoringDirectOnly, sourceIsReader ? sourceMember : null));
            }

            if (provider != null && result.Any(mapping => !SymbolEqualityComparer.Default.Equals(mapping.CatalogType, result[0].CatalogType)))
            {
                mappings = Array.Empty<PayloadAccessorMapping>();
                error = "configured dynamic fields require a single field ID catalog";
                return false;
            }

            var names = result.SelectMany(mapping => mapping.IncludeLegacyId
                    ? new[] { mapping.FieldName + "Id", mapping.FieldName + "LegacyId" }
                    : new[] { mapping.FieldName + "Id" })
                .Concat(new[] { "SupportsField", "SupportsIntField", "DeclaredPayloadFields", "TryGet" })
                .Concat(instanceDynamic ? new[] { "SupportsRuntimeField", "SupportsRuntimeIntField", "Register" } : Array.Empty<string>()).ToArray();
            if (names.Distinct(StringComparer.Ordinal).Count() != names.Length || names.Any(name => accessorType.GetMembers(name).Any(member =>
                    member.DeclaringSyntaxReferences.Length == 0 || member.DeclaringSyntaxReferences.Any(reference =>
                        !reference.SyntaxTree.FilePath.EndsWith(".PayloadAccessors.g.cs", StringComparison.Ordinal)))))
            {
                mappings = Array.Empty<PayloadAccessorMapping>();
                error = "a generated accessor member conflicts with another declaration";
                return false;
            }
            mappings = result;
            error = null!;
            return true;
        }

        internal static bool HasAccessorOption(INamedTypeSymbol type, string name) =>
            type.GetAttributes().Any(attribute =>
                attribute.AttributeClass?.ToDisplayString() == "AbilityKit.Demo.Moba.GeneratePayloadAccessorOptionsAttribute" &&
                attribute.NamedArguments.Any(argument => argument.Key == name && argument.Value.Value is true));

        internal static (string? Prefix, INamedTypeSymbol? Provider) GetDynamicFieldOptions(INamedTypeSymbol type)
        {
            var options = type.GetAttributes().FirstOrDefault(attribute =>
                attribute.AttributeClass?.ToDisplayString() == "AbilityKit.Demo.Moba.GeneratePayloadAccessorOptionsAttribute");
            return (options?.NamedArguments.FirstOrDefault(argument => argument.Key == "DynamicFieldPrefix").Value.Value as string,
                options?.NamedArguments.FirstOrDefault(argument => argument.Key == "DynamicFieldNamesProvider").Value.Value as INamedTypeSymbol);
        }

        private static bool HasSourceReader(INamedTypeSymbol accessorType, INamedTypeSymbol payloadType, string name, int kind)
        {
            var outputType = kind == 0 || kind == 5 ? SpecialType.System_Int32 :
                kind == 1 || kind == 6 ? SpecialType.System_Double : SpecialType.None;
            return outputType != SpecialType.None && accessorType.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                !method.IsStatic && method.Arity == 0 && method.ReturnType.SpecialType == SpecialType.System_Boolean &&
                method.Parameters.Length == 2 && method.Parameters[0].RefKind == RefKind.In &&
                SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, payloadType) &&
                method.Parameters[1].RefKind == RefKind.Out && method.Parameters[1].Type.SpecialType == outputType);
        }

        private static bool TryResolveSourcePath(Compilation compilation, INamedTypeSymbol accessorType,
            INamedTypeSymbol payloadType, string path, out IReadOnlyList<(string Name, bool IsReferenceType)> sourcePath,
            out ITypeSymbol sourceType)
        {
            var segments = path.Split('.');
            var resolved = new List<(string Name, bool IsReferenceType)>(segments.Length);
            ITypeSymbol current = payloadType;
            sourcePath = Array.Empty<(string, bool)>();
            sourceType = payloadType;
            foreach (var segment in segments)
            {
                if (!(current is INamedTypeSymbol named) || named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                    return false;
                ISymbol? source = null;
                for (var declaring = named; declaring != null; declaring = declaring.BaseType)
                {
                    var members = declaring.GetMembers(segment);
                    if (members.Length == 0) continue;
                    if (members.Length != 1) return false;
                    source = members[0];
                    break;
                }
                if (source == null || source.IsStatic || !compilation.IsSymbolAccessibleWithin(source, accessorType))
                    return false;
                if (source is IFieldSymbol field)
                    current = field.Type;
                else if (source is IPropertySymbol property && !property.IsIndexer && property.GetMethod != null &&
                         compilation.IsSymbolAccessibleWithin(property.GetMethod, accessorType))
                    current = property.Type;
                else
                    return false;
                resolved.Add((source.Name, current.IsReferenceType));
            }
            sourcePath = resolved;
            sourceType = current;
            return true;
        }

        private static bool IsValueKindCompatible(int kind, ITypeSymbol type)
        {
            switch (kind)
            {
                case 0:
                case 5: return type.SpecialType == SpecialType.System_Int32;
                case 1: return type.SpecialType == SpecialType.System_Double || type.SpecialType == SpecialType.System_Single;
                case 6: return type.SpecialType == SpecialType.System_Double || type.SpecialType == SpecialType.System_Single || type.SpecialType == SpecialType.System_Int32;
                case 2: return type.TypeKind == TypeKind.Enum;
                case 3: return type.SpecialType == SpecialType.System_Boolean;
                case 4: return type.Name == "Fixed64";
                case 7: return type.SpecialType == SpecialType.System_Int64;
                default: return false;
            }
        }

        private static bool HasFieldIdMethod(Compilation compilation, INamedTypeSymbol accessorType,
            INamedTypeSymbol catalogType, string name) => catalogType.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                method.IsStatic && method.Arity == 0 && method.ReturnType.SpecialType == SpecialType.System_Int32 &&
                method.Parameters.Length == 1 && method.Parameters[0].RefKind == RefKind.None &&
                method.Parameters[0].Type.SpecialType == SpecialType.System_String &&
                compilation.IsSymbolAccessibleWithin(method, accessorType));

        private static bool IsPartial(INamedTypeSymbol type)
        {
            return type.DeclaringSyntaxReferences
                .Select(reference => reference.GetSyntax())
                .OfType<ClassDeclarationSyntax>()
                .Any(declaration => declaration.Modifiers.Any(SyntaxKind.PartialKeyword));
        }

    }

    internal sealed class PayloadAccessorMapping
    {
        public PayloadAccessorMapping(
            INamedTypeSymbol payloadType,
            INamedTypeSymbol catalogType,
            string fieldName,
            IReadOnlyList<(string Name, bool IsReferenceType)> sourcePath,
            int valueKind,
            bool includeLegacyId,
            string? fieldIdLabel,
            IReadOnlyList<(string Name, bool IsReferenceType)> availabilityPath,
            bool authoringDirectOnly,
            string? readerMethod)
        {
            PayloadType = payloadType;
            CatalogType = catalogType;
            FieldName = fieldName;
            SourcePath = sourcePath;
            ValueKind = valueKind;
            IncludeLegacyId = includeLegacyId;
            FieldIdLabel = fieldIdLabel;
            AvailabilityPath = availabilityPath;
            AuthoringDirectOnly = authoringDirectOnly;
            ReaderMethod = readerMethod;
        }

        public INamedTypeSymbol PayloadType { get; }
        public INamedTypeSymbol CatalogType { get; }
        public string FieldName { get; }
        public IReadOnlyList<(string Name, bool IsReferenceType)> SourcePath { get; }
        public int ValueKind { get; }
        public bool IncludeLegacyId { get; }
        public string? FieldIdLabel { get; }
        public IReadOnlyList<(string Name, bool IsReferenceType)> AvailabilityPath { get; }
        public bool AuthoringDirectOnly { get; }
        public string? ReaderMethod { get; }
        public bool SupportsInt => ValueKind != 6;
    }

}
