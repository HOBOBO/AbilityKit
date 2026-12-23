using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AbilityKit.Demo.Moba.CodeGen
{
    [Generator]
    public sealed class MobaPlanActionSchemaGenerator : ISourceGenerator
    {
        private const string SchemaAttributeName = MobaPlanActionContract.SchemaAttributeName;
        private const string ArgAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionArgAttribute";
        private const string OptionAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionOptionAttribute";
        private const string ExternalOptionsAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionExternalOptionsAttribute";
        private const string VariantAttributeName = MobaPlanActionContract.VariantAttributeName;
        private const string PresenceRuleAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionPresenceRuleAttribute";
        private const string ConstantRangeAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionConstantRangeAttribute";
        private const string NonEmptyStringAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionNonEmptyStringAttribute";
        private const string TraceCandidateAttributeName = "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionTraceCandidateAttribute";

        public void Initialize(GeneratorInitializationContext context)
        {
            context.RegisterForSyntaxNotifications(() => new Receiver());
        }

        public void Execute(GeneratorExecutionContext context)
        {
            if (!(context.SyntaxContextReceiver is Receiver receiver)) return;
            var schemaAttributeType = context.Compilation.GetTypeByMetadataName(SchemaAttributeName);
            var argAttributeType = context.Compilation.GetTypeByMetadataName(ArgAttributeName);
            if (schemaAttributeType == null || argAttributeType == null) return;

            var optionSets = ReadOptionSets(context, receiver.Enums);
            var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            var primaries = new List<SchemaModel>();
            foreach (var argsType in receiver.Types)
            {
                if (!seen.Add(argsType)) continue;
                var schemaAttribute = argsType.GetAttributes().FirstOrDefault(item =>
                    SymbolEqualityComparer.Default.Equals(item.AttributeClass, schemaAttributeType));
                if (schemaAttribute == null) continue;

                if (!TryBuildModel(context.Compilation, argsType, schemaAttribute, argAttributeType, optionSets, out var model, out var error))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        MobaDiagnosticRules.InvalidPlanActionSchemaRule,
                        argsType.Locations.FirstOrDefault(),
                        argsType.ToDisplayString(),
                        error));
                    continue;
                }

                primaries.Add(model);
            }

            var entries = primaries.SelectMany(primary => new[] { primary }.Concat(primary.Variants))
                .OrderBy(entry => entry.ActionName, StringComparer.Ordinal)
                .ThenBy(entry => entry.ArgsTypeName, StringComparer.Ordinal).ToArray();
            var rejected = FindConflictingSchemas(context, entries);
            foreach (var primary in primaries.OrderBy(model => model.ArgsTypeName, StringComparer.Ordinal))
            {
                if (!rejected.Contains(primary.ArgsType))
                    context.AddSource(primary.HintName, GenerateSource(primary));
            }

            if (!schemaAttributeType.Locations.Any(location => location.IsInSource)) return;
            var schemas = entries.Where(entry => !rejected.Contains(entry.ArgsType)).ToArray();
            if (schemaAttributeType.GetMembers("AuthoringDisplayName").Length > 0)
            {
                var authoring = schemas.Where(entry => entry.AuthoringDisplayName != null).ToArray();
                context.AddSource("MobaGeneratedPlanActionAuthoringCatalog.g.cs", GenerateAuthoringSource(authoring, optionSets));
                context.AddSource("MobaGeneratedPlanActionValidationCatalog.g.cs", GenerateValidationSource(authoring));
                context.AddSource("MobaGeneratedPlanActionParameterCatalog.g.cs", GenerateParameterSource(schemas));
            }
            if (argAttributeType.GetMembers("PayloadFieldReadKind").Length > 0)
                context.AddSource("MobaGeneratedPlanActionPayloadReferenceCatalog.g.cs", GeneratePayloadReferenceSource(schemas));
            if (context.Compilation.GetTypeByMetadataName(TraceCandidateAttributeName) != null)
                context.AddSource("MobaGeneratedPlanActionTraceCandidateCatalog.g.cs", GenerateTraceCandidateSource(schemas));
        }

        /// <summary>
        /// 运行时按精确动作名索引，作者化额外忽略大小写。与作者化动作精确同名的声明
        /// 一并归入其冲突组，避免重复诊断。主动作和变体共享解析器，必须按 Args 整组排除。
        /// </summary>
        private static HashSet<INamedTypeSymbol> FindConflictingSchemas(GeneratorExecutionContext context, SchemaModel[] entries)
        {
            var rejected = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            var authoredNames = new HashSet<string>(entries.Where(entry => entry.AuthoringDisplayName != null)
                .Select(entry => entry.ActionName), StringComparer.Ordinal);
            var authoringGroups = entries.Where(entry => authoredNames.Contains(entry.ActionName))
                .GroupBy(entry => entry.ActionName, StringComparer.OrdinalIgnoreCase);
            var runtimeGroups = entries.Where(entry => !authoredNames.Contains(entry.ActionName))
                .GroupBy(entry => entry.ActionName, StringComparer.Ordinal);
            foreach (var group in authoringGroups.Concat(runtimeGroups))
            {
                if (!group.Skip(1).Any()) continue;
                var first = group.First();
                var reason = group.Count(entry => entry.AuthoringDisplayName != null) > 1
                    ? $"duplicate authoring action '{first.ActionName}'"
                    : $"duplicate action '{first.ActionName}'";
                context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidPlanActionSchemaRule,
                    first.Declaration, group.Skip(1).Select(entry => entry.Declaration), null,
                    first.ArgsType.ToDisplayString(), reason));
                foreach (var entry in group) rejected.Add(entry.ArgsType);
            }
            return rejected;
        }

        private static bool TryBuildModel(
            Compilation compilation,
            INamedTypeSymbol argsType,
            AttributeData schemaAttribute,
            INamedTypeSymbol argAttributeType,
            IReadOnlyDictionary<INamedTypeSymbol, List<(long Value, string DisplayName)>> optionSets,
            out SchemaModel model,
            out string error)
        {
            model = null!;
            error = null!;
            if (argsType.TypeKind != TypeKind.Struct || argsType.IsGenericType || argsType.ContainingType != null)
            {
                error = "args type must be a non-generic top-level struct";
                return false;
            }

            var actionName = schemaAttribute.ConstructorArguments.Length == 1
                ? schemaAttribute.ConstructorArguments[0].Value as string
                : null;
            if (string.IsNullOrWhiteSpace(actionName))
            {
                error = "action name is required";
                return false;
            }

            var schemaName = MobaPlanActionContract.GetSchemaName(argsType.Name);
            var schemaType = argsType.ContainingNamespace.GetTypeMembers(schemaName).FirstOrDefault();
            if (schemaType == null || !schemaType.DeclaringSyntaxReferences
                    .Select(reference => reference.GetSyntax())
                    .OfType<ClassDeclarationSyntax>()
                    .Any(declaration => declaration.Modifiers.Any(item => item.Text == "partial")))
            {
                error = $"anchor type '{schemaName}' must exist and be partial";
                return false;
            }

            var factoryAttribute = schemaAttribute.NamedArguments.FirstOrDefault(item => item.Key == "FactoryMethod");
            var factoryName = factoryAttribute.Value.Value as string;
            var usesConstructorOverload = false;
            IMethodSymbol construction;
            if (factoryAttribute.Key != null)
            {
                var factories = schemaType.GetMembers(factoryName ?? string.Empty).OfType<IMethodSymbol>().Where(method =>
                    method.IsStatic && !method.IsGenericMethod && !method.IsAbstract && !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                    SymbolEqualityComparer.Default.Equals(method.ReturnType, argsType)).ToArray();
                if (factories.Length != 1)
                {
                    error = "factory method must name one static non-generic Schema method returning the args type";
                    return false;
                }
                construction = factories[0];
            }
            else
            {
                var constructors = argsType.InstanceConstructors
                    .Where(ctor => !ctor.IsImplicitlyDeclared && ctor.DeclaredAccessibility == Accessibility.Public)
                    .ToArray();
                if (constructors.Length == 1)
                {
                    construction = constructors[0];
                }
                else if (constructors.Length > 1)
                {
                    var schemaConstructors = constructors.Where(ctor => ctor.Parameters.Any(parameter => GetArgumentAttribute(parameter) != null)).ToArray();
                    if (schemaConstructors.Length != 1)
                    {
                        error = "overloaded args type must declare exactly one public constructor with MobaPlanActionArgAttribute metadata";
                        return false;
                    }
                    construction = schemaConstructors[0];
                    usesConstructorOverload = true;
                }
                else if (constructors.Length == 0 && !argsType.IsRefLikeType &&
                    argsType.InstanceConstructors.Length == 1 && argsType.InstanceConstructors[0].IsImplicitlyDeclared &&
                    !argsType.GetMembers().Any(member => !member.IsStatic &&
                        (member is IFieldSymbol || member is IPropertySymbol || member is IEventSymbol)))
                {
                    construction = argsType.InstanceConstructors[0];
                }
                else
                {
                    error = "args type must declare exactly one public constructor or have only an implicit constructor and no instance fields, properties or events";
                    return false;
                }
            }

            var factoryUsesParseContext = schemaAttribute.NamedArguments.Any(item => item.Key == "FactoryUsesParseContext" && item.Value.Value is true);
            var constructionParameters = construction.Parameters;
            if (factoryUsesParseContext)
            {
                if (factoryName == null || constructionParameters.Length < 2 ||
                    constructionParameters[constructionParameters.Length - 2].RefKind != RefKind.None ||
                    constructionParameters[constructionParameters.Length - 2].Type.ToDisplayString() != "AbilityKit.Triggering.Runtime.ExecCtx<AbilityKit.Ability.World.DI.IWorldResolver>" ||
                    constructionParameters[constructionParameters.Length - 1].RefKind != RefKind.In ||
                    constructionParameters[constructionParameters.Length - 1].Type.ToDisplayString() != "AbilityKit.Triggering.Runtime.Plan.TriggerActionParseContext" ||
                    constructionParameters.Skip(constructionParameters.Length - 2).Any(parameter => parameter.GetAttributes().Any(item =>
                        SymbolEqualityComparer.Default.Equals(item.AttributeClass, argAttributeType))))
                {
                    error = "context factory requires trailing unannotated ExecCtx<IWorldResolver> and in TriggerActionParseContext parameters";
                    return false;
                }
            }

            var parameters = new List<ArgModel>();
            var hasConstructorDefault = false;
            foreach (var parameter in constructionParameters.Take(constructionParameters.Length - (factoryUsesParseContext ? 2 : 0)))
            {
                if (parameter.RefKind != RefKind.None && parameter.RefKind != RefKind.In)
                {
                    error = "construction parameters must be value or in parameters";
                    return false;
                }
                var attribute = GetArgumentAttribute(parameter);
                if (attribute == null)
                {
                    error = $"constructor parameter '{parameter.Name}' is missing MobaPlanActionArgAttribute";
                    return false;
                }

                var values = attribute.ConstructorArguments;
                if (values.Length == 4 && values[0].Value is int kind && kind == 13)
                {
                    if (usesConstructorOverload)
                    {
                        error = "overloaded constructor cannot omit a ConstructorDefault parameter";
                        return false;
                    }
                    if (factoryUsesParseContext || !parameter.IsOptional || !parameter.HasExplicitDefaultValue || parameter.RefKind != RefKind.None ||
                        !(values[1].Value is double defaultValue) || defaultValue != 0 || !(values[2].Value is false) ||
                        values[3].Kind != TypedConstantKind.Array || values[3].IsNull || values[3].Values.Length != 0 ||
                        attribute.NamedArguments.Length != 0)
                    {
                        error = "constructor default requires a trailing optional parameter without aliases or configuration metadata";
                        return false;
                    }
                    hasConstructorDefault = true;
                    continue;
                }
                if (hasConstructorDefault)
                {
                    error = "constructor default parameters must be trailing";
                    return false;
                }

                if (!TryBuildArg(parameter, attribute, optionSets, out var arg, out error)) return false;
                if (!TryBindReader(compilation, schemaType, arg, parameters, out error)) return false;
                parameters.Add(arg);
            }

            if (!TryBuildConstantConstraints(argsType, parameters, out var constantConstraints, out error)) return false;
            var additionalValidation = schemaAttribute.NamedArguments.Any(item => item.Key == "AdditionalValidation" && item.Value.Value is true);
            var requireEmptyArguments = schemaAttribute.NamedArguments.Any(item => item.Key == "RequireEmptyArguments" && item.Value.Value is true);
            if (requireEmptyArguments && (parameters.Count != 0 || additionalValidation))
            {
                error = "RequireEmptyArguments requires no configuration parameters or additional validation";
                return false;
            }
            if (!additionalValidation && parameters.Any(parameter => parameter.ConstantPolicy == 1 && parameter.ReaderMethod == null &&
                !parameter.HasDeclaredConstantConstraint))
            {
                error = "domain validated constant policy requires a reader or additional validation";
                return false;
            }
            const string argumentType = "System.Collections.Generic.KeyValuePair<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue>";
            var perArgumentValidation = additionalValidation && HasValidationHook("TryValidateAdditionalArgument", RefKind.In, argumentType);
            if (additionalValidation && perArgumentValidation == HasValidationHook("TryValidateAdditionalArgs", RefKind.None, $"System.ReadOnlySpan<{argumentType}>"))
            {
                error = "additional validation requires exactly one hook: TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>>, out string) or TryValidateAdditionalArgument(in KeyValuePair<string, ActionArgValue>, out string)";
                return false;
            }

            if (parameters.Count(parameter => parameter.Kind == 7) > 1)
            {
                error = "only one target request combination is supported";
                return false;
            }

            if (parameters.Count(parameter => parameter.Kind == 8) > 1)
            {
                error = "only one magnitude combination is supported";
                return false;
            }
            var alternatives = new List<ArgModel>();
            var alternativeAttribute = schemaAttribute.NamedArguments.FirstOrDefault(item => item.Key == "MagnitudeAlternativeFields");
            var conflictError = schemaAttribute.NamedArguments.FirstOrDefault(item => item.Key == "MagnitudeConflictError").Value.Value as string;
            var missingError = schemaAttribute.NamedArguments.FirstOrDefault(item => item.Key == "MagnitudeMissingError").Value.Value as string;
            if (alternativeAttribute.Key != null || conflictError != null || missingError != null)
            {
                var magnitude = parameters.SingleOrDefault(parameter => parameter.Kind == 8);
                if (magnitude == null || magnitude.RequireMagnitudeOrFallback || alternativeAttribute.Key == null || alternativeAttribute.Value.IsNull ||
                    alternativeAttribute.Value.Values.Length == 0 || string.IsNullOrWhiteSpace(conflictError) || string.IsNullOrWhiteSpace(missingError))
                {
                    error = "magnitude alternatives require a magnitude parameter, fields and both diagnostics";
                    return false;
                }
                foreach (var field in alternativeAttribute.Value.Values)
                {
                    var matches = parameters.Where(parameter => parameter.Kind < 5 && parameter.Aliases[0] == field.Value as string).ToArray();
                    if (matches.Length != 1 || matches[0].Required || alternatives.Contains(matches[0]))
                    {
                        error = "magnitude alternatives must name distinct optional scalar fields";
                        return false;
                    }
                    alternatives.Add(matches[0]);
                }
            }
            for (var index = 0; index < parameters.Count; index++)
            {
                var parameter = parameters[index];
                if (parameter.Kind == 11 || parameter.Kind == 12)
                {
                    var source = parameters.Take(index).FirstOrDefault(arg => arg.Kind < 11 && arg.Kind != 7 && arg.Kind != 8 && arg.Aliases[0] == parameter.Aliases[0]);
                    if (source == null)
                    {
                        error = "presence must name an earlier single field parameter";
                        return false;
                    }
                    if (parameter.Kind == 12 && (source.Required || source.ReaderMethod != null || (source.Kind != 0 && source.Kind != 1)))
                    {
                        error = "resolved number presence must name an earlier optional number parameter";
                        return false;
                    }
                    parameter.FallbackArg = source;
                    continue;
                }
                if (parameter.Kind != 8) continue;
                if (parameter.MagnitudeFallback == null && (alternatives.Count > 0 || parameter.MagnitudeUseZeroFallback)) continue;
                var fallback = parameters.Take(index).FirstOrDefault(arg => arg.Aliases[0] == parameter.MagnitudeFallback);
                if (fallback == null || fallback.Kind != 1 || fallback.Parameter.Type.SpecialType != SpecialType.System_Single)
                {
                    error = "magnitude fallback must name an earlier float parameter";
                    return false;
                }
                parameter.FallbackArg = fallback;
                if (parameter.AuthoringRequiredGroup != null &&
                    (fallback.AuthoringHidden || fallback.AuthoringRequiredGroup != parameter.AuthoringRequiredGroup))
                {
                    error = "magnitude and its visible fallback must share the authoring required group";
                    return false;
                }
            }

            var displayName = schemaAttribute.NamedArguments.FirstOrDefault(item => item.Key == "AuthoringDisplayName");
            var category = schemaAttribute.NamedArguments.FirstOrDefault(item => item.Key == "AuthoringCategory");
            var authoringDisplayName = displayName.Value.Value as string;
            var authoringCategory = category.Value.Value as string;
            var displayAfter = schemaAttribute.NamedArguments.FirstOrDefault(item => item.Key == "AuthoringDisplayAfter");
            var displayFields = schemaAttribute.NamedArguments.FirstOrDefault(item => item.Key == "AuthoringDisplayFields");
            var authoringArgs = new List<ArgModel>();
            if (displayName.Key != null || category.Key != null)
            {
                if (string.IsNullOrWhiteSpace(authoringDisplayName) || string.IsNullOrWhiteSpace(authoringCategory))
                {
                    error = "authoring requires both a display name and a category";
                    return false;
                }
                var projectedFields = parameters.SelectMany(parameter => parameter.Kind == 15 ? parameter.CustomFields : new[] { parameter }).ToArray();
                var declaredFields = projectedFields.Where(parameter => IsAuthoringField(parameter.Kind)).ToArray();
                if (declaredFields.Select(parameter => parameter.Aliases[0]).Distinct(StringComparer.OrdinalIgnoreCase).Count() != declaredFields.Length)
                {
                    error = "authoring parameter names must be unique";
                    return false;
                }
                if (!TryBuildAuthoringArgs(projectedFields, displayAfter.Value.Value as string,
                        displayFields.Key == null || displayFields.Value.IsNull
                            ? Array.Empty<string>() : displayFields.Value.Values.Select(value => value.Value as string).ToArray(),
                        authoringArgs, out error)) return false;
            }
            else if (displayAfter.Key != null || displayFields.Key != null || parameters.Any(parameter => parameter.HasAuthoringMetadata || parameter.CustomFields.Length != 0))
            {
                error = "authoring field metadata requires a display name and a category";
                return false;
            }

            if (!TryBuildPresenceRules(argsType, parameters, out var presenceRules, out error)) return false;
            if (!TryBuildTraceCandidates(argsType, parameters, out var traceCandidates, out error)) return false;
            var presenceAfterAdditionalValidation = schemaAttribute.NamedArguments.Any(item => item.Key == "PresenceAfterAdditionalValidation" && item.Value.Value is true);
            if (presenceAfterAdditionalValidation && ((!additionalValidation && constantConstraints.Count == 0) || presenceRules.Count == 0))
            {
                error = "presence after additional validation requires additional validation and presence rules";
                return false;
            }
            model = new SchemaModel(argsType, schemaAttribute, schemaName, actionName!, parameters, authoringDisplayName, authoringCategory, authoringArgs, additionalValidation)
            { MagnitudeAlternatives = alternatives, MagnitudeConflictError = conflictError, MagnitudeMissingError = missingError, FactoryMethod = factoryName,
                FactoryUsesParseContext = factoryUsesParseContext, UsesConstructorOverload = usesConstructorOverload,
                PresenceRules = presenceRules, PresenceAfterAdditionalValidation = presenceAfterAdditionalValidation,
                TraceCandidates = traceCandidates, ConstantConstraints = constantConstraints, PerArgumentValidation = perArgumentValidation,
                RequireEmptyArguments = requireEmptyArguments };
            return TryBuildVariants(model, schemaType, out error);

            AttributeData? GetArgumentAttribute(IParameterSymbol parameter) => parameter.GetAttributes().FirstOrDefault(item =>
                SymbolEqualityComparer.Default.Equals(item.AttributeClass, argAttributeType));

            bool HasValidationHook(string name, RefKind refKind, string inputType) => schemaType.GetMembers(name).OfType<IMethodSymbol>().Any(method =>
                !method.IsAbstract && method.Arity == 0 && method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Length == 2 &&
                method.Parameters[0].RefKind == refKind && method.Parameters[0].Type.ToDisplayString() == inputType &&
                method.Parameters[1].RefKind == RefKind.Out && method.Parameters[1].Type.SpecialType == SpecialType.System_String);
        }

        private static bool TryBuildConstantConstraints(INamedTypeSymbol argsType, IReadOnlyList<ArgModel> parameters,
            out List<ConstantConstraintModel> rules, out string error)
        {
            rules = new List<ConstantConstraintModel>();
            error = null!;
            var fields = parameters.SelectMany(parameter => parameter.Kind == 15 ? parameter.CustomFields : new[] { parameter }).ToArray();
            foreach (var attribute in argsType.GetAttributes())
            {
                var attributeName = attribute.AttributeClass?.ToDisplayString();
                var isText = attributeName == NonEmptyStringAttributeName;
                if (!isText && attributeName != ConstantRangeAttributeName) continue;
                var ruleName = isText ? "non-empty string" : "constant range";
                var values = attribute.ConstructorArguments;
                var match = attribute.NamedArguments.FirstOrDefault(item => item.Key == "Match").Value.Value as int? ?? 1;
                var integral = attribute.NamedArguments.Any(item => item.Key == "Integral" && item.Value.Value is true);
                var allowNumericReferences = !isText && attribute.NamedArguments.Any(item => item.Key == "AllowNumericReferences" && item.Value.Value is true);
                var min = isText ? 0d : values.ElementAtOrDefault(1).Value as double? ?? double.NaN;
                var max = isText ? 0d : values.ElementAtOrDefault(2).Value as double? ?? double.NaN;
                if (values.Length != (isText ? 2 : 4) || !(values[0].Value is string name) ||
                    !(values[values.Length - 1].Value is string diagnostic) || string.IsNullOrWhiteSpace(diagnostic) || match < 0 || match > 2)
                {
                    error = $"{ruleName} requires a field, a supported key match policy and diagnostic";
                    return false;
                }
                if (!isText && (double.IsNaN(min) || double.IsInfinity(min) || double.IsNaN(max) || double.IsInfinity(max) ||
                    min > max || (integral && Math.Ceiling(min) > Math.Floor(max))))
                {
                    error = "constant range requires finite ordered bounds";
                    return false;
                }
                var matches = fields.Where(field => field.Aliases[0] == name &&
                    (isText ? field.Kind == 9 : field.Kind == 0 || field.Kind == 1 || field.Kind == 4)).ToArray();
                if (matches.Length != 1 || matches[0].Required || matches[0].ConstantPolicy == 2 || matches[0].HasDeclaredConstantConstraint)
                {
                    error = $"{ruleName} must name a distinct optional {(isText ? "text" : "numeric")} field without automatic constant policy";
                    return false;
                }
                if (allowNumericReferences && matches[0].ConstantPolicy != 0)
                {
                    error = "constant range allowing numeric references cannot be combined with a constant-only policy";
                    return false;
                }
                matches[0].HasDeclaredConstantConstraint = true;
                matches[0].DeclaredConstraintAllowsNumericReferences = allowNumericReferences;
                rules.Add(new ConstantConstraintModel(matches[0], min, max, integral, match, diagnostic, isText, allowNumericReferences));
            }
            return true;
        }

        private static bool TryBuildTraceCandidates(INamedTypeSymbol argsType, IReadOnlyList<ArgModel> parameters,
            out List<TraceCandidateModel> candidates, out string error)
        {
            candidates = new List<TraceCandidateModel>();
            error = null!;
            var fields = new HashSet<string>(StringComparer.Ordinal);
            bool HasField(string? name, params int[] kinds) => !string.IsNullOrWhiteSpace(name) &&
                parameters.Count(parameter => parameter.ReaderMethod == null && kinds.Contains(parameter.Kind) && parameter.Aliases[0] == name) == 1;

            foreach (var attribute in argsType.GetAttributes().Where(item => item.AttributeClass?.ToDisplayString() == TraceCandidateAttributeName))
            {
                if (attribute.ConstructorArguments.Length != 2 || !IsExecutionKind(attribute.ConstructorArguments[0]))
                {
                    error = "trace candidate requires a defined nonzero execution kind";
                    return false;
                }
                var kind = Convert.ToInt32(attribute.ConstructorArguments[0].Value, CultureInfo.InvariantCulture);
                var idField = attribute.ConstructorArguments[1].Value as string;
                if (!HasField(idField, 0, 14))
                {
                    error = "trace candidate ID must name a canonical Int or PositiveIntList field with a standard reader";
                    return false;
                }
                if (!fields.Add(idField!))
                {
                    error = "duplicate trace candidate ID field";
                    return false;
                }
                var related = attribute.NamedArguments.FirstOrDefault(item => item.Key == "RequiredIdField");
                var requiredIdField = related.Value.Value as string;
                if (related.Key != null && (!HasField(requiredIdField, 0) || requiredIdField == idField))
                {
                    error = "trace candidate required ID must name a distinct canonical Int field with a standard reader";
                    return false;
                }
                var selector = attribute.NamedArguments.FirstOrDefault(item => item.Key == "NonZeroField");
                var alternate = attribute.NamedArguments.FirstOrDefault(item => item.Key == "NonZeroKind");
                var nonZeroField = selector.Value.Value as string;
                var nonZeroKind = 0;
                if (selector.Key != null || alternate.Key != null)
                {
                    if (!HasField(nonZeroField, 3) || alternate.Key == null || !IsExecutionKind(alternate.Value))
                    {
                        error = "trace candidate selector requires a canonical BoolNonZero field and a defined nonzero alternate kind";
                        return false;
                    }
                    nonZeroKind = Convert.ToInt32(alternate.Value.Value, CultureInfo.InvariantCulture);
                    if (nonZeroKind == kind)
                    {
                        error = "trace candidate alternate kind must differ from the primary kind";
                        return false;
                    }
                }
                candidates.Add(new TraceCandidateModel(kind, idField!, requiredIdField, nonZeroField, nonZeroKind));
            }
            return true;
        }

        private static bool IsExecutionKind(TypedConstant value) => value.Value != null && value.Type is INamedTypeSymbol type &&
            type.TypeKind == TypeKind.Enum && Convert.ToInt32(value.Value, CultureInfo.InvariantCulture) != 0 &&
            type.GetMembers().OfType<IFieldSymbol>().Any(field => field.HasConstantValue && Equals(field.ConstantValue, value.Value));

        /// <summary>
        /// 关系声明仅绑定已有具名字段，包含 Custom Reader 的明确投影，不解释复合参数的内部结构。
        /// </summary>
        private static bool TryBuildPresenceRules(INamedTypeSymbol argsType, IReadOnlyList<ArgModel> parameters,
            out List<PresenceRuleModel> rules, out string error)
        {
            const int required = 3;
            const int requiredAll = 4;
            rules = new List<PresenceRuleModel>();
            error = null!;
            var fields = parameters.SelectMany(parameter => parameter.Kind == 15 ? parameter.CustomFields : new[] { parameter })
                .Where(parameter => IsAuthoringField(parameter.Kind) && parameter.Kind != 7 && parameter.Kind != 8).ToArray();
            foreach (var attribute in argsType.GetAttributes().Where(item => item.AttributeClass?.ToDisplayString() == PresenceRuleAttributeName))
            {
                var values = attribute.ConstructorArguments;
                if ((values.Length != 3 && values.Length != 4) || !(values[0].Value is int kind) || kind < 0 || kind > requiredAll ||
                    (kind >= required) != (values.Length == 3) ||
                    !(values[values.Length - 1].Value is string message) || string.IsNullOrWhiteSpace(message))
                {
                    error = "presence rule requires a supported relation kind and diagnostic";
                    return false;
                }
                var match = attribute.NamedArguments.FirstOrDefault(item => item.Key == "Match").Value.Value as int? ?? 0;
                if (match < 0 || match > 2)
                {
                    error = "presence rule requires a supported key match policy";
                    return false;
                }
                var useLiteralDiagnostic = attribute.NamedArguments.Any(item => item.Key == "UseLiteralDiagnostic" && item.Value.Value is true);
                if (useLiteralDiagnostic && kind < required)
                {
                    error = "literal diagnostic option is only supported for required presence rules";
                    return false;
                }
                var secondFields = new List<ArgModel>();
                if (!TryResolvePresenceGroup(values[1], fields, match, out var firstFields) ||
                    (kind < required && !TryResolvePresenceGroup(values[2], fields, match, out secondFields)))
                {
                    error = "presence rule groups must name distinct optional canonical fields";
                    return false;
                }
                var first = firstFields.SelectMany(field => field.Aliases).ToArray();
                var second = secondFields.SelectMany(field => field.Aliases).ToArray();
                var requiredAliases = attribute.NamedArguments.FirstOrDefault(item => item.Key == "RequiredAliases");
                if (requiredAliases.Key != null)
                {
                    var selection = requiredAliases.Value;
                    if (kind != required || firstFields.Count != 1 || selection.IsNull || selection.Values.Length == 0 ||
                        selection.Values.Any(value => !(value.Value is string alias) || !first.Contains(alias, StringComparer.Ordinal)) ||
                        selection.Values.Select(value => value.Value as string).Distinct(StringComparer.Ordinal).Count() != selection.Values.Length)
                    {
                        error = "required aliases must be a non-empty distinct subset of one required rule field's declared aliases";
                        return false;
                    }
                    first = selection.Values.Select(value => (string)value.Value!).ToArray();
                }
                if (first.Any(alias => second.Any(other => PresenceAliasesOverlap(alias, other, match))))
                {
                    error = "presence rule groups must not overlap under the selected key match policy";
                    return false;
                }
                if (kind == requiredAll)
                {
                    if (firstFields.Count < 2)
                    {
                        error = "required-all presence rule must name at least two fields";
                        return false;
                    }
                    foreach (var field in firstFields)
                        rules.Add(new PresenceRuleModel(required, field.Aliases.ToArray(), second, message, match, useLiteralDiagnostic));
                }
                else
                {
                    rules.Add(new PresenceRuleModel(kind, first, second, message, match, useLiteralDiagnostic));
                }
            }
            return true;
        }

        private static bool TryResolvePresenceGroup(TypedConstant group, IReadOnlyList<ArgModel> fields, int match, out List<ArgModel> selected)
        {
            selected = new List<ArgModel>();
            if (group.Kind != TypedConstantKind.Array || group.IsNull || group.Values.Length == 0) return false;
            var expanded = new List<string>();
            foreach (var field in group.Values)
            {
                var matches = fields.Where(parameter => parameter.Aliases[0] == field.Value as string).ToArray();
                if (matches.Length != 1 || matches[0].Required || selected.Contains(matches[0]) ||
                    matches[0].Aliases.Any(alias => expanded.Any(other => PresenceAliasesOverlap(alias, other, match)))) return false;
                selected.Add(matches[0]);
                expanded.AddRange(matches[0].Aliases);
            }
            return true;
        }

        /// <summary>
        /// 按所选匹配方式判断字段组是否可能命中同一个键。
        /// </summary>
        private static bool PresenceAliasesOverlap(string first, string second, int match)
        {
            if (string.Equals(first, second, match == 2 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) return true;
            if (match != 0) return false;
            var shorter = first.Length < second.Length ? first : second;
            var longer = first.Length < second.Length ? second : first;
            if (longer.Length <= shorter.Length || !longer.StartsWith(shorter, StringComparison.OrdinalIgnoreCase)) return false;
            var suffix = longer.Substring(shorter.Length);
            if (suffix == "_") return true;
            if (suffix[0] == '_') suffix = suffix.Substring(1);
            return suffix.Length > 0 && suffix.All(char.IsDigit);
        }

        /// <summary>
        /// 派生动作只允许共享运行时契约及目录布局，显式覆盖单字段的作者化必填状态。
        /// </summary>
        private static bool TryBuildVariants(SchemaModel model, INamedTypeSymbol schemaType, out string error)
        {
            error = null!;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { model.ActionName };
            var types = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            var variants = new List<SchemaModel>();
            foreach (var attribute in model.ArgsType.GetAttributes().Where(item => item.AttributeClass?.ToDisplayString() == VariantAttributeName))
            {
                var values = attribute.ConstructorArguments;
                if (model.AuthoringDisplayName == null || schemaType.IsSealed || values.Length != 3 ||
                    !(values[0].Value is string actionName) || string.IsNullOrWhiteSpace(actionName) || actionName.Trim() != actionName || !names.Add(actionName) ||
                    !(values[1].Value is INamedTypeSymbol variantType) || !types.Add(variantType) ||
                    !SymbolEqualityComparer.Default.Equals(variantType.BaseType, schemaType) ||
                    !SymbolEqualityComparer.Default.Equals(variantType.ContainingNamespace, schemaType.ContainingNamespace) ||
                    variantType.ContainingType != null || variantType.IsGenericType || variantType.IsAbstract || variantType.DeclaredAccessibility != Accessibility.Public ||
                    !variantType.DeclaringSyntaxReferences.Select(reference => reference.GetSyntax()).OfType<ClassDeclarationSyntax>()
                        .Any(declaration => declaration.Modifiers.Any(item => item.Text == "partial")) ||
                    variantType.GetMembers().Any(member => !member.IsImplicitlyDeclared) ||
                    !(values[2].Value is string displayName) || string.IsNullOrWhiteSpace(displayName))
                {
                    error = "variant requires an authored non-sealed primary schema, a unique action name and an empty public partial derived schema";
                    return false;
                }

                var overrides = new Dictionary<string, bool>(StringComparer.Ordinal);
                var shareTraceCandidates = false;
                foreach (var pair in attribute.NamedArguments)
                {
                    if (pair.Key == "ShareTraceCandidates")
                    {
                        shareTraceCandidates = pair.Value.Value is true;
                        if (shareTraceCandidates && model.TraceCandidates.Count == 0)
                        {
                            error = "variant trace sharing requires primary trace candidates";
                            return false;
                        }
                        continue;
                    }
                    var required = pair.Key == "AuthoringRequiredFields";
                    if ((!required && pair.Key != "AuthoringOptionalFields") || pair.Value.IsNull || pair.Value.Kind != TypedConstantKind.Array)
                    {
                        error = "variant authoring overrides must name visible single fields";
                        return false;
                    }
                    foreach (var value in pair.Value.Values)
                    {
                        var fieldName = value.Value as string;
                        var field = model.AuthoringArgs.FirstOrDefault(item => item.Aliases[0] == fieldName);
                        if (field == null || field.Kind == 7 || field.Kind == 8 || field.AuthoringRequiredGroup != null ||
                            field.AuthoringRequired == required || (!required && field.Required && !field.RequirePresenceOnly) ||
                            overrides.ContainsKey(fieldName!))
                        {
                            error = $"invalid or duplicate variant authoring override '{fieldName}'";
                            return false;
                        }
                        overrides.Add(fieldName!, required);
                    }
                }

                variants.Add(new SchemaModel(model.ArgsType, attribute, variantType.Name, actionName, model.Args, displayName, model.AuthoringCategory,
                    model.AuthoringArgs, model.AdditionalValidation) { AuthoringRequiredOverrides = overrides, PresenceRules = model.PresenceRules,
                        PresenceAfterAdditionalValidation = model.PresenceAfterAdditionalValidation,
                        ConstantConstraints = model.ConstantConstraints, PerArgumentValidation = model.PerArgumentValidation,
                        RequireEmptyArguments = model.RequireEmptyArguments,
                        TraceCandidates = shareTraceCandidates ? model.TraceCandidates : Array.Empty<TraceCandidateModel>() });
            }
            model.Variants = variants.ToArray();
            return true;
        }

        /// <summary>
        /// 校验作者化布局和语义，投影独立的可见字段列表，不修改运行时参数模型。
        /// </summary>
        private static bool TryBuildAuthoringArgs(IReadOnlyList<ArgModel> parameters, string? displayAfter,
            IReadOnlyList<string?> displayFields, List<ArgModel> visible, out string error)
        {
            error = null!;
            foreach (var parameter in parameters)
            {
                if (!IsAuthoringField(parameter.Kind)) continue;
                var name = parameter.Aliases[0];
                if (parameter.AuthoringHidden)
                {
                    if (parameter.Required || parameter.AuthoringRequired || parameter.AuthoringSemanticId != null || parameter.HasExplicitSemanticPolicy || parameter.Kind == 7 || parameter.Kind == 8 || parameter.AuthoringRequiredGroup != null || parameter.OptionEnum != null || parameter.AuthoringNumericEnum || parameter.ConstantOnly)
                    {
                        error = $"cannot hide required field or field with authoring semantic '{name}'";
                        return false;
                    }
                    continue;
                }
                if (parameter.Kind == 4 && parameter.OptionEnum == null && !parameter.AuthoringNumericEnum)
                {
                    error = "enum arguments require an explicit authoring descriptor";
                    return false;
                }
                if ((parameter.AuthoringSemanticId != null &&
                        (string.IsNullOrWhiteSpace(parameter.AuthoringSemanticId) || parameter.AuthoringSemanticId.Trim() != parameter.AuthoringSemanticId || (parameter.Kind != 0 && parameter.Kind != 14))) ||
                    (parameter.HasExplicitSemanticPolicy && parameter.AuthoringSemanticId == null))
                {
                    error = $"invalid authoring semantic for '{name}' (reference ID requires integer storage and a nonempty semantic ID)";
                    return false;
                }
                if (parameter.Required && !parameter.AuthoringRequired && !parameter.RequirePresenceOnly)
                {
                    error = $"cannot make required runtime field '{name}' optional in authoring";
                    return false;
                }
                if (parameter.AuthoringRequiredGroup != null &&
                    (string.IsNullOrWhiteSpace(parameter.AuthoringRequiredGroup) || parameter.AuthoringRequiredGroup.Trim() != parameter.AuthoringRequiredGroup ||
                     parameter.AuthoringRequired || parameter.Kind == 7 || parameter.Kind == 5 || parameter.Kind == 6))
                {
                    error = $"invalid authoring required group for '{name}'";
                    return false;
                }
                visible.Add(parameter);
            }
            if (displayAfter == null && displayFields.Count == 0) return true;
            if (string.IsNullOrWhiteSpace(displayAfter) || displayFields.Count == 0)
            {
                error = "authoring display order requires both an anchor and fields";
                return false;
            }
            var moved = new List<ArgModel>();
            foreach (var field in displayFields)
            {
                var index = visible.FindIndex(parameter => parameter.Aliases[0] == field);
                if (index < 0 || field == displayAfter)
                {
                    error = $"unknown, hidden, duplicate or anchored display field '{field}'";
                    return false;
                }
                moved.Add(visible[index]);
                visible.RemoveAt(index);
            }
            var anchor = visible.FindIndex(parameter => parameter.Aliases[0] == displayAfter);
            if (anchor < 0)
            {
                error = $"unknown or hidden display anchor '{displayAfter}'";
                return false;
            }
            visible.InsertRange(anchor + 1, moved);
            return true;
        }

        /// <summary>
        /// 同一份参数模型生成纯数据目录，不引用 Unity 或触发器编辑器程序集。
        /// </summary>
        private static string GenerateAuthoringSource(IEnumerable<SchemaModel> models,
            IReadOnlyDictionary<INamedTypeSymbol, List<(long Value, string DisplayName)>> optionSets)
        {
            var source = new StringBuilder();
            source.AppendLine("namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions");
            source.AppendLine("{");
            source.AppendLine("    internal static class MobaGeneratedPlanActionAuthoringCatalog");
            source.AppendLine("    {");
            source.AppendLine("        internal static global::System.Collections.Generic.IEnumerable<(string Name, string DisplayName, string Category, (string Name, MobaPlanActionArgKind Kind, bool Required, string SemanticId, bool ValidateConstant, string RequiredGroup, global::System.Type OptionEnum, bool ConstantOnly)[] Parameters)> Enumerate()");
            source.AppendLine("        {");
            foreach (var model in models)
            {
                source.Append("            yield return (").Append(Quote(model.ActionName)).Append(", ")
                    .Append(Quote(model.AuthoringDisplayName!)).Append(", ").Append(Quote(model.AuthoringCategory!))
                    .AppendLine(", new (string, MobaPlanActionArgKind, bool, string, bool, string, global::System.Type, bool)[]");
                source.AppendLine("            {");
                foreach (var parameter in model.AuthoringArgs)
                    source.Append("                (").Append(Quote(parameter.Aliases[0])).Append(", (MobaPlanActionArgKind)")
                        .Append(parameter.Kind).Append(", ").Append((model.AuthoringRequiredOverrides.TryGetValue(parameter.Aliases[0], out var required) ? required : parameter.AuthoringRequired) ? "true" : "false")
                        .Append(", ").Append(parameter.PayloadFieldReadKind != 0 ? Quote("trigger.payload-field-id") : parameter.AuthoringSemanticId == null ? "null" : Quote(parameter.AuthoringSemanticId))
                        .Append(", ").Append(parameter.PayloadFieldReadKind == 0 && parameter.AuthoringValidateConstant ? "true" : "false")
                        .Append(", ").Append(parameter.AuthoringRequiredGroup == null ? "null" : Quote(parameter.AuthoringRequiredGroup))
                        .Append(", ").Append(parameter.OptionEnum == null ? "null" : "typeof(" + parameter.OptionEnum.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ")")
                        .Append(", ").Append(parameter.ConstantOnly ? "true" : "false").AppendLine("),");
                source.AppendLine("            });");
            }
            source.AppendLine("            yield break;");
            source.AppendLine("        }");
            source.AppendLine("        internal static (long Value, string DisplayName)[] GetOptions(global::System.Type enumType)");
            source.AppendLine("        {");
            foreach (var optionSet in optionSets.OrderBy(entry => entry.Key.ToDisplayString(), StringComparer.Ordinal))
            {
                var enumType = optionSet.Key;
                source.Append("            if (enumType == typeof(").Append(enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).AppendLine("))");
                source.AppendLine("                return new (long, string)[]");
                source.AppendLine("                {");
                foreach (var option in optionSet.Value)
                    source.Append("                    (").Append(option.Value.ToString(CultureInfo.InvariantCulture)).Append("L, ").Append(Quote(option.DisplayName)).AppendLine("),");
                source.AppendLine("                };");
            }
            source.AppendLine("            throw new global::System.ArgumentException(\"No generated authoring options for \" + enumType, nameof(enumType));");
            source.AppendLine("        }");
            source.AppendLine("    }");
            source.AppendLine("}");
            return source.ToString();
        }

        /// <summary>
        /// 索引实际 Schema 的键及数值校验入口，不为编辑器另维护校验规则。
        /// </summary>
        private static string GenerateValidationSource(IEnumerable<SchemaModel> models)
        {
            var source = new StringBuilder();
            source.AppendLine("// <auto-generated/>\nnamespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions\n{");
            source.AppendLine("    internal static class MobaGeneratedPlanActionValidationCatalog\n    {");
            source.AppendLine("        internal static global::System.Func<global::System.Collections.Generic.IReadOnlyCollection<string>, string> GetPresenceValidator(string actionName)\n        {");
            source.AppendLine("            switch (actionName)\n            {");
            foreach (var model in models.Where(model => model.RequireEmptyArguments || model.PresenceRules.Count != 0 || model.Args.Any(arg => arg.Kind == 8)))
            {
                var prefix = model.ArgsType.ContainingNamespace.IsGlobalNamespace ? "global::" :
                    "global::" + model.ArgsType.ContainingNamespace.ToDisplayString() + ".";
                source.Append("                case ").Append(Quote(model.ActionName)).Append(": return ")
                    .Append(prefix).Append(model.SchemaName).AppendLine(".Instance.ValidatePresenceKeys;");
            }
            source.AppendLine("                default: return null;\n            }\n        }");
            AppendConstantValidationCatalog(source, models.Where(model => model.Args.Any(HasNumericConstraints) || model.HasDeclaredNumericConstants),
                "GetNumericConstantValidator", "ValidateNumericConstants");
            AppendConstantValidationCatalog(source, models.Where(model => model.HasDeclaredTextConstants),
                "GetTextLiteralValidator", "ValidateTextLiterals");
            source.AppendLine("    }\n}");
            return source.ToString();
        }

        private static void AppendConstantValidationCatalog(StringBuilder source, IEnumerable<SchemaModel> models, string accessor, string validator)
        {
            source.Append("        internal static global::System.Func<global::System.Collections.Generic.KeyValuePair<string, global::AbilityKit.Triggering.Runtime.Plan.ActionArgValue>[], string> ")
                .Append(accessor).AppendLine("(string actionName)\n        {");
            source.AppendLine("            switch (actionName)\n            {");
            foreach (var model in models)
            {
                var prefix = model.ArgsType.ContainingNamespace.IsGlobalNamespace ? "global::" :
                    "global::" + model.ArgsType.ContainingNamespace.ToDisplayString() + ".";
                source.Append("                case ").Append(Quote(model.ActionName)).Append(": return ")
                    .Append(prefix).Append(model.SchemaName).Append(".Instance.").Append(validator).AppendLine(";");
            }
            source.AppendLine("                default: return null;\n            }\n        }");
        }

        private static bool HasNumericConstraints(ArgModel arg) =>
            !double.IsNaN(arg.Min) || !double.IsNaN(arg.Max) || arg.Kind == 4 && arg.ValidateEnum;

        /// <summary>
        /// 从实际解析参数生成静态读取契约，不把组合字段或自定义 Reader 当作普通标量。
        /// </summary>
        private static string GenerateParameterSource(IEnumerable<SchemaModel> models)
        {
            var source = new StringBuilder();
            source.AppendLine("// <auto-generated/>\nnamespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions\n{");
            source.AppendLine("    internal static class MobaGeneratedPlanActionParameterCatalog\n    {");
            source.AppendLine("        internal static global::System.Collections.Generic.IEnumerable<(string ActionName, string Name, string[] Aliases, MobaPlanActionArgKind Kind, double? DefaultValue)> Enumerate()\n        {");
            foreach (var model in models)
            {
                foreach (var parameter in model.Args)
                {
                    if (parameter.ReaderMethod != null) continue;
                    var defaultValue = parameter.Kind switch
                    {
                        0 or 4 => ((int)Math.Round(parameter.DefaultValue)).ToString(CultureInfo.InvariantCulture),
                        1 => LiteralFloat(parameter.DefaultValue),
                        2 => parameter.DefaultValue >= 0.5 ? "1d" : "0d",
                        3 => Math.Abs(parameter.DefaultValue) > double.Epsilon ? "1d" : "0d",
                        14 => "null",
                        _ => null,
                    };
                    if (defaultValue == null) continue;
                    source.Append("            yield return (").Append(Quote(model.ActionName)).Append(", ")
                        .Append(Quote(parameter.Aliases[0])).Append(", new string[] { ").Append(BuildAliases(parameter.Aliases))
                        .Append(" }, (MobaPlanActionArgKind)").Append(parameter.Kind).Append(", ").Append(defaultValue).AppendLine(");");
                }
            }
            source.AppendLine("            yield break;\n        }\n    }\n}");
            return source.ToString();
        }

        private static string GenerateTraceCandidateSource(IEnumerable<SchemaModel> models)
        {
            var source = new StringBuilder();
            source.AppendLine("// <auto-generated/>\nnamespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions\n{");
            source.AppendLine("    internal static class MobaGeneratedPlanActionTraceCandidateCatalog\n    {");
            const string kindType = "global::AbilityKit.Demo.Moba.Services.MobaExecutionKind";
            source.AppendLine($"        internal static global::System.Collections.Generic.IEnumerable<(string ActionName, {kindType} Kind, string IdField, string RequiredIdField, string NonZeroField, {kindType} NonZeroKind)> Enumerate()\n        {{");
            foreach (var model in models)
            {
                foreach (var candidate in model.TraceCandidates)
                    source.Append("            yield return (").Append(Quote(model.ActionName)).Append(", (").Append(kindType).Append(')').Append(candidate.Kind)
                        .Append(", ").Append(Quote(candidate.IdField)).Append(", ").Append(candidate.RequiredIdField == null ? "null" : Quote(candidate.RequiredIdField))
                        .Append(", ").Append(candidate.NonZeroField == null ? "null" : Quote(candidate.NonZeroField)).Append(", (").Append(kindType).Append(')').Append(candidate.NonZeroKind).AppendLine(");");
            }
            source.AppendLine("            yield break;\n        }\n    }\n}");
            return source.ToString();
        }

        private static string GeneratePayloadReferenceSource(IEnumerable<SchemaModel> models)
        {
            var source = new StringBuilder();
            source.AppendLine("// <auto-generated/>\nnamespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions\n{");
            source.AppendLine("    internal static class MobaGeneratedPlanActionPayloadReferenceCatalog\n    {");
            source.AppendLine("        internal static global::System.Collections.Generic.IEnumerable<(string ActionName, string[] Aliases, MobaPayloadFieldReadKind ReadKind, bool AllowsZero, global::System.Type ReadOn)> Enumerate()\n        {");
            foreach (var model in models)
            {
                foreach (var parameter in model.Args)
                {
                    if (parameter.PayloadFieldReadKind != 0)
                        source.Append("            yield return (").Append(Quote(model.ActionName)).Append(", ")
                            .Append("new string[] { ").Append(BuildAliases(parameter.Aliases)).Append(" }, (MobaPayloadFieldReadKind)")
                            .Append(parameter.PayloadFieldReadKind).Append(", ").Append(parameter.PayloadFieldAllowsZero ? "true" : "false")
                            .Append(", ").Append(parameter.PayloadFieldReadOn == null ? "null" : "typeof(" + parameter.PayloadFieldReadOn.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ")").AppendLine(");");
                    else if (parameter.Kind == 7 && parameter.UseTargetParseContext && parameter.ReaderMethod == null)
                        source.Append("            yield return (").Append(Quote(model.ActionName)).AppendLine(", MobaActionTargetSchemaReader.PayloadFieldAliases, MobaPayloadFieldReadKind.Double, true, null);");
                }
            }
            source.AppendLine("            yield break;\n        }\n    }\n}");
            return source.ToString();
        }

        private static string Quote(string value) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(value, quote: true);

        /// <summary>
        /// 本地和依赖枚举统一形成选项目录，同时供普通参数验证及组合参数投影使用。
        /// 依赖枚举只能声明一次，数值来自引用程序集而非独立编号表。
        /// </summary>
        private static Dictionary<INamedTypeSymbol, List<(long Value, string DisplayName)>> ReadOptionSets(
            GeneratorExecutionContext context, IEnumerable<INamedTypeSymbol> enums)
        {
            var sets = new Dictionary<INamedTypeSymbol, List<(long Value, string DisplayName)>>(SymbolEqualityComparer.Default);
            foreach (var enumType in enums)
                if (TryReadOptions(enumType, out var options)) sets[enumType] = options;

            foreach (var attribute in context.Compilation.Assembly.GetAttributes().Where(item =>
                         item.AttributeClass?.ToDisplayString() == ExternalOptionsAttributeName))
            {
                var enumType = attribute.ConstructorArguments.FirstOrDefault().Value as INamedTypeSymbol;
                if (enumType != null && !sets.ContainsKey(enumType) && TryReadExternalOptions(enumType, attribute, out var options))
                {
                    sets.Add(enumType, options);
                    continue;
                }
                context.ReportDiagnostic(Diagnostic.Create(MobaDiagnosticRules.InvalidPlanActionSchemaRule,
                    attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(),
                    enumType?.ToDisplayString() ?? ExternalOptionsAttributeName,
                    "invalid or duplicate external authoring option declaration"));
            }
            return sets;
        }

        private static bool TryReadExternalOptions(INamedTypeSymbol enumType, AttributeData attribute,
            out List<(long Value, string DisplayName)> options)
        {
            options = new List<(long Value, string DisplayName)>();
            if (enumType.TypeKind != TypeKind.Enum || enumType.Locations.Any(location => location.IsInSource) ||
                attribute.ConstructorArguments.Length != 2 || attribute.ConstructorArguments[1].Kind != TypedConstantKind.Array ||
                attribute.ConstructorArguments[1].IsNull) return false;
            var pairs = attribute.ConstructorArguments[1].Values;
            if (pairs.Length == 0 || pairs.Length % 2 != 0) return false;
            var values = new HashSet<long>();
            for (var index = 0; index < pairs.Length; index += 2)
            {
                var name = pairs[index].Value as string;
                var label = pairs[index + 1].Value as string;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(label)) return false;
                var field = enumType.GetMembers(name!).OfType<IFieldSymbol>().SingleOrDefault(member => member.HasConstantValue);
                if (field == null) return false;
                long value;
                try { value = Convert.ToInt64(field.ConstantValue, CultureInfo.InvariantCulture); }
                catch (OverflowException) { return false; }
                if (!values.Add(value)) return false;
                options.Add((value, label!));
            }
            return true;
        }

        /// <summary>
        /// 从枚举成员声明读取作者化选项，数值始终取自真实枚举成员。
        /// </summary>
        private static bool TryReadOptions(INamedTypeSymbol enumType, out List<(long Value, string DisplayName)> options)
        {
            options = new List<(long Value, string DisplayName)>();
            if (enumType.TypeKind != TypeKind.Enum || !enumType.Locations.Any(location => location.IsInSource)) return false;
            var values = new HashSet<long>();
            foreach (var field in enumType.GetMembers().OfType<IFieldSymbol>().Where(field => field.HasConstantValue))
            {
                var attribute = field.GetAttributes().FirstOrDefault(item => item.AttributeClass?.ToDisplayString() == OptionAttributeName);
                if (attribute == null) continue;
                var label = attribute.ConstructorArguments.FirstOrDefault().Value as string;
                if (string.IsNullOrWhiteSpace(label)) return false;
                long value;
                try { value = Convert.ToInt64(field.ConstantValue, CultureInfo.InvariantCulture); }
                catch (OverflowException) { return false; }
                if (!values.Add(value)) return false;
                options.Add((value, label!));
            }
            return options.Count > 0;
        }

        private static bool TryBuildArg(
            IParameterSymbol parameter,
            AttributeData attribute,
            IReadOnlyDictionary<INamedTypeSymbol, List<(long Value, string DisplayName)>> optionSets,
            out ArgModel model,
            out string error)
        {
            model = null!;
            error = null!;
            if (attribute.ConstructorArguments.Length != 4 ||
                !(attribute.ConstructorArguments[0].Value is int kind) ||
                !(attribute.ConstructorArguments[1].Value is double defaultValue) ||
                !(attribute.ConstructorArguments[2].Value is bool required) ||
                attribute.ConstructorArguments[3].Kind != TypedConstantKind.Array)
            {
                error = $"attribute on '{parameter.Name}' has unresolved constructor arguments";
                return false;
            }

            var aliases = attribute.ConstructorArguments[3].Values
                .Select(item => item.Value as string)
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Cast<string>()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (aliases.Length == 0)
            {
                error = $"argument '{parameter.Name}' requires at least one alias";
                return false;
            }

            if (!IsKindCompatible(kind, parameter.Type))
            {
                error = $"argument '{parameter.Name}' kind is incompatible with '{parameter.Type.ToDisplayString()}'";
                return false;
            }

            var displayName = aliases[0];
            var min = double.NaN;
            var max = double.NaN;
            var validateEnum = true;
            var requirePresenceOnly = false;
            var useTargetParseContext = true;
            var payloadFieldReadKind = 0;
            var payloadFieldAllowsZero = false;
            INamedTypeSymbol? payloadFieldReadOn = null;
            string? magnitudeFallback = null;
            var magnitudeUseZeroFallback = false;
            var validateMagnitudeTerms = true;
            string? readerMethod = null;
            INamedTypeSymbol? readerType = null;
            string[] readerInputs = Array.Empty<string>();
            string? magnitudeSnapshotCaptureError = null;
            var requireMagnitudeOrFallback = false;
            string? authoringRequiredGroup = null;
            INamedTypeSymbol? optionEnum = null;
            var authoringHidden = false;
            string? authoringSemanticId = null;
            bool? authoringValidateConstant = null;
            bool? authoringRequired = null;
            var constantPolicy = ReadConstantPolicy(attribute);
            var authoringNumericEnum = attribute.NamedArguments.Any(item => item.Key == "AuthoringNumericEnum" && item.Value.Value is true);
            foreach (var pair in attribute.NamedArguments)
            {
                if (pair.Key == "DisplayName" && pair.Value.Value is string name && !string.IsNullOrWhiteSpace(name)) displayName = name;
                else if (pair.Key == "Min" && pair.Value.Value is double minValue) min = minValue;
                else if (pair.Key == "Max" && pair.Value.Value is double maxValue) max = maxValue;
                else if (pair.Key == "ValidateEnum" && pair.Value.Value is bool enumValue) validateEnum = enumValue;
                else if (pair.Key == "ReaderMethod") readerMethod = pair.Value.Value as string ?? string.Empty;
                else if (pair.Key == "ReaderType") readerType = pair.Value.Value as INamedTypeSymbol;
                else if (pair.Key == "ReaderInputs") readerInputs = pair.Value.IsNull ? new[] { string.Empty } : pair.Value.Values.Select(value => value.Value as string ?? string.Empty).ToArray();
                else if (pair.Key == "RequirePresenceOnly" && pair.Value.Value is bool presenceOnly) requirePresenceOnly = presenceOnly;
                else if (pair.Key == "UseTargetParseContext" && pair.Value.Value is bool useContext) useTargetParseContext = useContext;
                else if (pair.Key == "MagnitudeFallback") magnitudeFallback = pair.Value.Value as string ?? string.Empty;
                else if (pair.Key == "MagnitudeUseZeroFallback" && pair.Value.Value is bool zeroFallback) magnitudeUseZeroFallback = zeroFallback;
                else if (pair.Key == "ValidateMagnitudeTerms" && pair.Value.Value is bool validateTerms) validateMagnitudeTerms = validateTerms;
                else if (pair.Key == "MagnitudeSnapshotCaptureError") magnitudeSnapshotCaptureError = pair.Value.Value as string ?? string.Empty;
                else if (pair.Key == "RequireMagnitudeOrFallback" && pair.Value.Value is bool requireFallback) requireMagnitudeOrFallback = requireFallback;
                else if (pair.Key == "AuthoringRequiredGroup") authoringRequiredGroup = pair.Value.Value as string ?? string.Empty;
                else if (pair.Key == "AuthoringOptionEnum")
                {
                    optionEnum = pair.Value.Value as INamedTypeSymbol;
                    if (optionEnum == null || !optionSets.TryGetValue(optionEnum, out var options) || (kind != 0 && kind != 4))
                    {
                        error = $"invalid authoring option enum for '{parameter.Name}'";
                        return false;
                    }
                    if (kind == 4 && !SymbolEqualityComparer.Default.Equals(parameter.Type, optionEnum) &&
                        !HasMatchingRuntimeEnumValues(parameter.Type, options))
                    {
                        error = $"authoring option enum for '{parameter.Name}' contains values not defined by the runtime enum";
                        return false;
                    }
                }
                else if (pair.Key == "AuthoringHidden" && pair.Value.Value is bool hidden) authoringHidden = hidden;
                else if (pair.Key == "AuthoringSemanticId") authoringSemanticId = pair.Value.Value as string ?? string.Empty;
                else if (pair.Key == "AuthoringValidateConstant" && pair.Value.Value is bool policy) authoringValidateConstant = policy;
                else if (pair.Key == "AuthoringRequired" && pair.Value.Value is bool requiredInEditor) authoringRequired = requiredInEditor;
                else if (pair.Key == "PayloadFieldReadKind" && pair.Value.Value is int readKind) payloadFieldReadKind = readKind;
                else if (pair.Key == "PayloadFieldAllowsZero" && pair.Value.Value is bool allowsZero) payloadFieldAllowsZero = allowsZero;
                else if (pair.Key == "PayloadFieldReadOn") payloadFieldReadOn = pair.Value.Value as INamedTypeSymbol;
            }

            if (payloadFieldReadKind < 0 || payloadFieldReadKind > 2 ||
                (payloadFieldReadKind == 0 && (payloadFieldAllowsZero || payloadFieldReadOn != null)) ||
                (payloadFieldReadKind != 0 && (kind != 0 || readerMethod != null || authoringHidden || authoringSemanticId != null ||
                    authoringValidateConstant.HasValue || optionEnum != null || defaultValue != 0)))
            {
                error = $"invalid payload field reference declaration for '{parameter.Name}'";
                return false;
            }

            if (!double.IsNaN(min) && !double.IsNaN(max) && min > max)
            {
                error = $"argument '{parameter.Name}' has min greater than max";
                return false;
            }

            if (!IsValidConstantPolicy(constantPolicy, kind, readerMethod != null, required) ||
                (requirePresenceOnly && (!required || kind == 7 || kind == 8 || !IsAuthoringField(kind))) ||
                (kind >= 5 && (defaultValue != 0 || !double.IsNaN(min) || !double.IsNaN(max))) ||
                (kind == 7 && (required || authoringRequired == true || aliases.Length != 1 || aliases[0] != "target")) ||
                (!useTargetParseContext && kind != 7) ||
                (kind == 8 && (required || authoringRequired == true || aliases.Length != 1 || aliases[0] != "magnitude")) ||
                (kind != 8 && (magnitudeFallback != null || requireMagnitudeOrFallback || magnitudeUseZeroFallback || !validateMagnitudeTerms || magnitudeSnapshotCaptureError != null)) ||
                (magnitudeSnapshotCaptureError != null && string.IsNullOrWhiteSpace(magnitudeSnapshotCaptureError)) ||
                (magnitudeUseZeroFallback && (magnitudeFallback != null || requireMagnitudeOrFallback)) ||
                (kind == 14 && required && !requirePresenceOnly) ||
                (kind == 9 && required && !requirePresenceOnly) || (optionEnum != null && authoringSemanticId != null) ||
                (authoringNumericEnum && (kind != 4 || optionEnum != null)) ||
                (!IsAuthoringField(kind) && (required || aliases.Length != 1 || authoringHidden || authoringRequired.HasValue || authoringRequiredGroup != null || authoringSemanticId != null || authoringValidateConstant.HasValue)) ||
                ((kind == 15 || kind == 16) && readerMethod == null) ||
                (readerMethod != null && (string.IsNullOrWhiteSpace(readerMethod) || kind == 8 || kind == 11 || kind == 12 || (kind == 7 && useTargetParseContext))) ||
                (kind == 16 && required && !requirePresenceOnly) ||
                (readerMethod == null && readerInputs.Length != 0) ||
                (attribute.NamedArguments.Any(item => item.Key == "ReaderType") && (readerType == null || readerMethod == null || readerType.IsUnboundGenericType)))
            {
                error = $"invalid validation or default for argument '{parameter.Name}'";
                return false;
            }

            model = new ArgModel(parameter, kind, defaultValue, required, aliases, displayName, min, max, validateEnum, requirePresenceOnly,
                authoringHidden, authoringSemanticId, authoringValidateConstant, authoringRequired,
                useTargetParseContext, magnitudeFallback, requireMagnitudeOrFallback, authoringRequiredGroup, optionEnum, authoringNumericEnum)
            { MagnitudeUseZeroFallback = magnitudeUseZeroFallback, ValidateMagnitudeTerms = validateMagnitudeTerms, MagnitudeSnapshotCaptureError = magnitudeSnapshotCaptureError,
                ReaderMethod = readerMethod, ReaderType = readerType, ReaderInputs = readerInputs, PayloadFieldReadKind = payloadFieldReadKind, PayloadFieldAllowsZero = payloadFieldAllowsZero, PayloadFieldReadOn = payloadFieldReadOn,
                ConstantPolicy = constantPolicy };
            return true;
        }

        private static bool HasMatchingRuntimeEnumValues(ITypeSymbol runtimeType, List<(long Value, string DisplayName)> options)
        {
            if (runtimeType.TypeKind != TypeKind.Enum) return false;
            var values = new HashSet<decimal>(runtimeType.GetMembers().OfType<IFieldSymbol>()
                .Where(field => field.HasConstantValue)
                .Select(field => Convert.ToDecimal(field.ConstantValue, CultureInfo.InvariantCulture)));
            return options.All(option => values.Contains(option.Value));
        }

        private static int ReadConstantPolicy(AttributeData attribute)
            => attribute.NamedArguments.FirstOrDefault(item => item.Key == "ConstantPolicy").Value.Value is int policy ? policy : 0;

        /// <summary>
        /// 自动校验仅复用已有可选字符串和数值常量的完整别名契约。
        /// </summary>
        private static bool IsValidConstantPolicy(int policy, int kind, bool hasReader, bool required)
            => policy == 0 || policy == 1 && (kind == 0 || kind == 1 || kind == 2 || kind == 3 || kind == 4 || kind == 9 || kind == 16) ||
                policy == 2 && !hasReader && !required && (kind == 0 || kind == 1 || kind == 9);

        /// <summary>
        /// 将读取器绑定到强类型的前置参数，仅按实际签名传递执行上下文。
        /// </summary>
        private static bool TryBindReader(Compilation compilation, INamedTypeSymbol schemaType, ArgModel arg, IReadOnlyList<ArgModel> previous, out string error)
        {
            error = null!;
            if (arg.ReaderMethod == null) return true;
            var inputs = arg.ReaderInputs.Select(name => previous.FirstOrDefault(item => item.Parameter.Name == name)).ToArray();
            if (inputs.Any(item => item == null) || arg.ReaderInputs.Distinct(StringComparer.Ordinal).Count() != inputs.Length)
            {
                error = "reader inputs must name distinct earlier construction parameters";
                return false;
            }
            if (inputs.Any(item => item!.UsesStandardFixedRead))
            {
                error = "reader inputs cannot use a Float-to-Fixed64 value converted at construction; use a typed reader for that input";
                return false;
            }
            var methods = (arg.ReaderType ?? schemaType).GetMembers(arg.ReaderMethod).OfType<IMethodSymbol>().Where(method =>
            {
                var offset = method.Parameters.Length - inputs.Length;
                return method.IsStatic && !method.IsGenericMethod && !method.IsAbstract && !method.ReturnsByRef && !method.ReturnsByRefReadonly &&
                    compilation.IsSymbolAccessibleWithin(method, schemaType) &&
                    SymbolEqualityComparer.Default.Equals(method.ReturnType, arg.Parameter.Type) && (offset == 1 || offset == 2) &&
                    method.Parameters[0].Type.ToDisplayString() == "System.Collections.Generic.Dictionary<string, AbilityKit.Triggering.Runtime.Plan.ActionArgValue>" &&
                    (offset == 1 || method.Parameters[1].Type.ToDisplayString() == "AbilityKit.Triggering.Runtime.ExecCtx<AbilityKit.Ability.World.DI.IWorldResolver>") &&
                    method.Parameters.All(parameter => parameter.RefKind == RefKind.None || parameter.RefKind == RefKind.In) &&
                    inputs.Select((input, index) => SymbolEqualityComparer.Default.Equals(input!.Parameter.Type, method.Parameters[index + offset].Type)).All(match => match);
            }).ToArray();
            if (methods.Length != 1)
            {
                error = "reader method must name one static method matching the parameter type, dictionary, execution context and reader inputs";
                return false;
            }
            arg.ReaderArguments = inputs.Select(input => input!).ToArray();
            arg.ReaderUsesContext = methods[0].Parameters.Length == inputs.Length + 2;
            var fields = new List<ArgModel>();
            foreach (var field in methods[0].GetAttributes().Where(item => item.AttributeClass?.ToDisplayString() == "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaPlanActionAuthoringFieldAttribute"))
            {
                var values = field.ConstructorArguments;
                var constantPolicy = ReadConstantPolicy(field);
                if (arg.Kind != 15 || values.Length != 3 || !(values[0].Value is string name) || string.IsNullOrWhiteSpace(name) || name.Trim() != name ||
                    !(values[1].Value is int fieldKind) || (fieldKind != 0 && fieldKind != 1 && fieldKind != 2 && fieldKind != 9 && fieldKind != 14 && fieldKind != 16) || !(values[2].Value is bool fieldRequired) ||
                    !IsValidConstantPolicy(constantPolicy, fieldKind, true, fieldRequired))
                {
                    error = "custom authoring fields require a custom reader and a named scalar or list projection";
                    return false;
                }
                fields.Add(new ArgModel(arg.Parameter, fieldKind, 0, fieldRequired, new[] { name }, name, double.NaN, double.NaN, false, false,
                    false, null, null, null, true, null, false, null, null, false) { ConstantPolicy = constantPolicy });
            }
            arg.CustomFields = fields.ToArray();
            return true;
        }

        private static bool IsAuthoringField(int kind) => kind < 11 || kind == 14 || kind == 16;

        private static bool IsFixed64(ITypeSymbol type) => type.ToDisplayString() == "AbilityKit.Deterministic.Fixed64";

        private static bool IsKindCompatible(int kind, ITypeSymbol type)
        {
            switch (kind)
            {
                case 0: return type.SpecialType == SpecialType.System_Int32;
                case 1: return type.SpecialType == SpecialType.System_Single || type.SpecialType == SpecialType.System_Double || IsFixed64(type);
                case 2:
                case 3: return type.SpecialType == SpecialType.System_Boolean;
                case 4: return type.TypeKind == TypeKind.Enum;
                case 5:
                case 6: return type.ToDisplayString() == "AbilityKit.Triggering.Runtime.Plan.BlackboardWriteTarget";
                case 7: return type.ToDisplayString() == "AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaActionTargetRequest";
                case 8: return type.ToDisplayString() == "AbilityKit.Demo.Moba.Services.Combat.Magnitude.MobaEffectMagnitudeSpec";
                case 9: return type.SpecialType == SpecialType.System_String;
                case 10: return type.ToDisplayString() == "AbilityKit.Triggering.Runtime.Plan.NumericValueRef";
                case 11:
                case 12: return type.SpecialType == SpecialType.System_Boolean;
                case 14: return (type is IArrayTypeSymbol array && array.Rank == 1 && array.ElementType.SpecialType == SpecialType.System_Int32) ||
                    (type is INamedTypeSymbol list && list.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IReadOnlyList_T &&
                        list.TypeArguments[0].SpecialType == SpecialType.System_Int32);
                case 15: return true;
                case 16: return type.SpecialType == SpecialType.System_Boolean;
                default: return false;
            }
        }

        private static string GenerateSource(SchemaModel model)
        {
            var source = new StringBuilder();
            var hasMagnitude = model.Args.Any(arg => arg.Kind == 8);
            source.AppendLine("// <auto-generated/>");
            if (!model.ArgsType.ContainingNamespace.IsGlobalNamespace)
            {
                source.Append("namespace ").Append(model.ArgsType.ContainingNamespace.ToDisplayString()).AppendLine();
                source.AppendLine("{");
            }

            var indent = model.ArgsType.ContainingNamespace.IsGlobalNamespace ? string.Empty : "    ";
            source.Append(indent).Append(model.Variants.Count == 0 ? "public sealed partial class " : "public partial class ").Append(model.SchemaName)
                .Append(" : MobaPlanActionSchemaBase<").Append(model.ArgsTypeName).AppendLine(">");
            source.Append(indent).AppendLine("{");
            source.Append(indent).Append("    public static readonly ").Append(model.SchemaName).Append(" Instance = new ")
                .Append(model.SchemaName).AppendLine("();");
            source.Append(indent).Append("    protected override string ActionName => \"").Append(Escape(model.ActionName)).AppendLine("\";");
            if (hasMagnitude)
            {
                var actionAliases = model.Args.SelectMany(arg => arg.Kind == 15 ? arg.CustomFields : new[] { arg })
                    .Where(arg => arg.Kind != 7 && arg.Kind != 8 && IsAuthoringField(arg.Kind))
                    .SelectMany(arg => arg.Aliases).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                source.Append(indent).Append("    private static readonly string[] MagnitudeActionAliases = new string[] { ")
                    .Append(BuildAliases(actionAliases)).AppendLine(" };");
            }
            if (model.PresenceRules.Count != 0)
            {
                source.Append(indent).AppendLine("    private static readonly MobaPlanActionPresenceConstraint[] PresenceRules = new MobaPlanActionPresenceConstraint[]");
                source.Append(indent).AppendLine("    {");
                foreach (var rule in model.PresenceRules)
                    source.Append(indent).Append("        new MobaPlanActionPresenceConstraint((MobaPlanActionPresenceRuleKind)").Append(rule.Kind)
                        .Append(", new string[] { ").Append(BuildAliases(rule.FirstAliases)).Append(" }, new string[] { ")
                        .Append(BuildAliases(rule.SecondAliases)).Append(" }, ").Append(Quote(rule.Message))
                        .Append(", (MobaPlanActionPresenceMatch)").Append(rule.Match)
                        .Append(rule.UseLiteralDiagnostic ? ", useLiteralDiagnostic: true" : "").AppendLine("),");
                source.Append(indent).AppendLine("    };");
            }
            if (model.RequireEmptyArguments || hasMagnitude || model.PresenceRules.Count != 0)
            {
                source.Append(indent).AppendLine("    internal string ValidatePresenceKeys(global::System.Collections.Generic.IReadOnlyCollection<string> keys)");
                source.Append(indent).AppendLine("    {");
                if (hasMagnitude)
                {
                    source.Append(indent).AppendLine("        foreach (var key in keys)");
                    source.Append(indent).AppendLine("        {");
                    source.Append(indent).AppendLine("            var error = MobaEffectMagnitudeSchemaReader.ValidateArgumentKey(ActionName, key, MagnitudeActionAliases);");
                    source.Append(indent).AppendLine("            if (error != null) return error;");
                    source.Append(indent).AppendLine("        }");
                }
                if (model.PresenceRules.Count != 0)
                {
                    source.Append(indent).AppendLine("        foreach (var rule in PresenceRules)");
                    source.Append(indent).AppendLine("        {");
                    source.Append(indent).AppendLine("            var error = rule.Validate(ActionName, keys);");
                    source.Append(indent).AppendLine("            if (error != null) return error;");
                    source.Append(indent).AppendLine("        }");
                }
                source.Append(indent).AppendLine(model.RequireEmptyArguments
                    ? "        return keys.Count == 0 ? null : ActionName + \" does not accept arguments\";"
                    : "        return null;");
                source.Append(indent).AppendLine("    }");
            }
            if (model.AdditionalValidation || model.Args.Any(arg => arg.ReaderMethod != null && arg.ReaderType == null))
            {
                source.Append(indent).AppendLine("    private static class ArgumentAliases");
                source.Append(indent).AppendLine("    {");
                foreach (var arg in model.Args.Where(arg => arg.Kind != 7 && arg.Kind != 8 && IsAuthoringField(arg.Kind)))
                    source.Append(indent).Append("        internal static readonly string[] @").Append(arg.Parameter.Name)
                        .Append(" = new string[] { ").Append(BuildAliases(arg.Aliases)).AppendLine(" };");
                source.Append(indent).AppendLine("    }");
            }
            source.AppendLine();
            source.Append(indent).Append("    public override ").Append(model.ArgsTypeName)
                .AppendLine(" ParseArgs(global::System.Collections.Generic.Dictionary<string, global::AbilityKit.Triggering.Runtime.Plan.ActionArgValue> namedArgs, global::AbilityKit.Triggering.Runtime.ExecCtx<global::AbilityKit.Ability.World.DI.IWorldResolver> ctx)");
            source.Append(indent).AppendLine("    {");
            if (model.FactoryUsesParseContext || model.Args.Any(arg => arg.Kind == 7 && arg.UseTargetParseContext))
            {
                source.Append(indent).AppendLine("        return ParseArgs(namedArgs, ctx, default);");
                source.Append(indent).AppendLine("    }");
                source.AppendLine();
                source.Append(indent).Append("    public override ").Append(model.ArgsTypeName)
                    .AppendLine(" ParseArgs(global::System.Collections.Generic.Dictionary<string, global::AbilityKit.Triggering.Runtime.Plan.ActionArgValue> namedArgs, global::AbilityKit.Triggering.Runtime.ExecCtx<global::AbilityKit.Ability.World.DI.IWorldResolver> ctx, in global::AbilityKit.Triggering.Runtime.Plan.TriggerActionParseContext parseContext)");
                source.Append(indent).AppendLine("    {");
            }
            var resolvedFields = new HashSet<ArgModel>(model.Args.Where(arg => arg.Kind == 12).Select(arg => arg.FallbackArg!));
            var needsLocals = model.UsesConstructorOverload || model.Args.Any(arg => arg.Kind == 8 || arg.ReaderMethod != null || arg.UsesStandardFixedRead) || resolvedFields.Count > 0;
            if (needsLocals)
            {
                for (var index = 0; index < model.Args.Count; index++)
                {
                    var arg = model.Args[index];
                    var expression = BuildReadExpression(arg, model.Args);
                    if (resolvedFields.Contains(arg))
                    {
                        source.Append(indent).Append("        var resolved").Append(index).Append(" = TryReadNumber(namedArgs, ctx, out var number").Append(index)
                            .Append(", ").Append(BuildAliases(arg.Aliases)).AppendLine(");");
                        expression = arg.Kind == 0
                            ? $"resolved{index} ? (int)global::System.Math.Round(number{index}) : {(int)Math.Round(arg.DefaultValue)}"
                            : $"resolved{index} ? (float)number{index} : {LiteralFloat(arg.DefaultValue)}";
                        if (arg.Parameter.Type.SpecialType == SpecialType.System_Double) expression = "(double)(" + expression + ")";
                    }
                    var localType = model.UsesConstructorOverload && !arg.UsesStandardFixedRead ? arg.TypeName : "var";
                    source.Append(indent).Append("        ").Append(localType).Append(" parsedArg").Append(index).Append(" = ")
                        .Append(expression).AppendLine(";");
                    if (arg.MagnitudeSnapshotCaptureError != null)
                        source.Append(indent).Append("        MobaEffectMagnitudeSchemaReader.RequireSnapshotCapture(in parsedArg").Append(index)
                            .Append(", ").Append(Quote(arg.MagnitudeSnapshotCaptureError)).AppendLine(");");
                }
            }
            if (model.UsesConstructorOverload)
            {
                for (var index = 0; index < model.Args.Count; index++)
                {
                    if (!model.Args[index].UsesStandardFixedRead) continue;
                    source.Append(indent).Append("        var fixedArg").Append(index)
                        .Append(" = global::AbilityKit.Demo.Moba.MobaResourceFixedConvert.ToFixed(parsedArg").Append(index).AppendLine(");");
                }
            }
            source.Append(indent).Append("        return ").Append(model.FactoryMethod == null ? "new " + model.ArgsTypeName : "@" + model.FactoryMethod).AppendLine("(");
            for (var index = 0; index < model.Args.Count; index++)
            {
                var arg = model.Args[index];
                var expression = needsLocals ? "parsedArg" + index : BuildReadExpression(arg, model.Args);
                if (arg.UsesStandardFixedRead)
                    expression = model.UsesConstructorOverload ? "fixedArg" + index : "global::AbilityKit.Demo.Moba.MobaResourceFixedConvert.ToFixed(" + expression + ")";
                if (model.UsesConstructorOverload && arg.Parameter.RefKind == RefKind.In)
                    expression = "in " + expression;
                source.Append(indent).Append("            ").Append(expression);
                source.AppendLine(index + 1 == model.Args.Count && !model.FactoryUsesParseContext ? ");" : ",");
            }
            if (model.FactoryUsesParseContext) source.Append(indent).AppendLine("            ctx, in parseContext);");
            else if (model.Args.Count == 0) source.Append(indent).AppendLine("        );");
            source.Append(indent).AppendLine("    }");
            source.AppendLine();
            source.Append(indent).AppendLine("    public override bool TryValidateArgs(global::System.ReadOnlySpan<global::System.Collections.Generic.KeyValuePair<string, global::AbilityKit.Triggering.Runtime.Plan.ActionArgValue>> args, out string error)");
            source.Append(indent).AppendLine("    {");
            if (hasMagnitude)
            {
                source.Append(indent).AppendLine("        foreach (var pair in args)");
                source.Append(indent).AppendLine("        {");
                source.Append(indent).AppendLine("            error = MobaEffectMagnitudeSchemaReader.ValidateArgumentKey(ActionName, pair.Key, MagnitudeActionAliases);");
                source.Append(indent).AppendLine("            if (error != null) return false;");
                source.Append(indent).AppendLine("        }");
            }
            foreach (var magnitude in model.Args.Where(arg => arg.Kind == 8))
            {
                if (magnitude.ValidateMagnitudeTerms)
                    source.Append(indent).AppendLine("        if (!MobaEffectMagnitudeSchemaReader.TryValidateTerms(args, MagnitudeActionAliases, out error)) return false;");
                if (magnitude.RequireMagnitudeOrFallback)
                    source.Append(indent).Append("        if (!MobaEffectMagnitudeSchemaReader.HasMagnitudeArgs(args) && !RequireAny(args, ")
                        .Append(Quote(magnitude.FallbackArg!.DisplayName)).Append(", out error, ").Append(BuildAliases(magnitude.FallbackArg.Aliases)).AppendLine(")) return false;");
                if (model.MagnitudeAlternatives.Count > 0)
                {
                    source.Append(indent).Append("        var hasAlternative = HasAny(args, ")
                        .Append(BuildAliases(model.MagnitudeAlternatives.SelectMany(arg => arg.Aliases).ToArray())).AppendLine(");");
                    source.Append(indent).AppendLine("        var hasMagnitude = MobaEffectMagnitudeSchemaReader.HasMagnitudeArgs(args);");
                    source.Append(indent).Append("        if (hasMagnitude && hasAlternative) { error = ").Append(Quote(model.MagnitudeConflictError!)).AppendLine("; return false; }");
                    source.Append(indent).Append("        if (!hasMagnitude && !hasAlternative) { error = ").Append(Quote(model.MagnitudeMissingError!)).AppendLine("; return false; }");
                }
            }
            for (var index = 0; index < model.Args.Count; index++)
            {
                var arg = model.Args[index];
                var aliases = BuildAliases(arg.Aliases);
                if (arg.Required)
                {
                    var validator = arg.RequirePresenceOnly ? "RequireAny" :
                        arg.Kind == 5 || arg.Kind == 6 ? "RequireBlackboardTarget" : "RequireNumericValue";
                    source.Append(indent).Append("        if (!").Append(validator).Append("(args, \"").Append(Escape(arg.DisplayName))
                        .Append("\", out error, ").Append(aliases).AppendLine(")) return false;");
                }
                if (HasNumericConstraints(arg))
                    source.Append(indent).Append("        if (!ValidateDeclaredValue").Append(index).AppendLine("(args, out error)) return false;");
                if (arg.ConstantPolicy == 2)
                    source.Append(indent).Append("        if (!").Append(arg.Kind == 9 ? "ValidateOptionalString" : "ValidateOptionalConstantNumber")
                        .Append("(args, ").Append(Quote(arg.Aliases[0])).Append(", out error, ").Append(aliases).AppendLine(")) return false;");
            }
            if (model.PresenceAfterAdditionalValidation)
                AppendOrderedArgumentValidation(source, model, indent);
            if (model.PresenceAfterAdditionalValidation && model.AdditionalValidation && !model.PerArgumentValidation)
                source.Append(indent).AppendLine("        if (!TryValidateAdditionalArgs(args, out error)) return false;");
            if (model.PresenceRules.Count != 0)
            {
                source.Append(indent).AppendLine("        foreach (var rule in PresenceRules)");
                source.Append(indent).AppendLine("        {");
                source.Append(indent).AppendLine("            error = rule.Validate(ActionName, args);");
                source.Append(indent).AppendLine("            if (error != null) return false;");
                source.Append(indent).AppendLine("        }");
            }
            if (!model.PresenceAfterAdditionalValidation)
                AppendOrderedArgumentValidation(source, model, indent);
            if (model.AdditionalValidation && !model.PerArgumentValidation && !model.PresenceAfterAdditionalValidation)
                source.Append(indent).AppendLine("        return TryValidateAdditionalArgs(args, out error);");
            else
            {
                source.Append(indent).AppendLine("        error = null;");
                source.Append(indent).AppendLine(model.RequireEmptyArguments ? "        return args.Length == 0;" : "        return true;");
            }
            source.Append(indent).AppendLine("    }");
            AppendConstantValidation(source, model, indent);
            source.Append(indent).AppendLine("}");
            foreach (var variant in model.Variants)
            {
                source.AppendLine();
                source.Append(indent).Append("public sealed partial class ").Append(variant.SchemaName).Append(" : ").Append(model.SchemaName).AppendLine();
                source.Append(indent).AppendLine("{");
                source.Append(indent).Append("    public new static readonly ").Append(variant.SchemaName).Append(" Instance = new ").Append(variant.SchemaName).AppendLine("();");
                source.Append(indent).Append("    private ").Append(variant.SchemaName).AppendLine("() { }");
                source.Append(indent).Append("    protected override string ActionName => ").Append(Quote(variant.ActionName)).AppendLine(";");
                source.Append(indent).AppendLine("}");
            }
            if (!model.ArgsType.ContainingNamespace.IsGlobalNamespace) source.AppendLine("}");
            return source.ToString();
        }

        private static void AppendOrderedArgumentValidation(StringBuilder source, SchemaModel model, string indent)
        {
            if (!model.PerArgumentValidation)
            {
                if (model.ConstantConstraints.Count != 0)
                    source.Append(indent).AppendLine("        if (!ValidateConstantArguments(args, ConstantConstraints, MobaPlanActionConstantProjection.All, out error)) return false;");
                return;
            }

            source.Append(indent).AppendLine("        foreach (ref readonly var pair in args)");
            source.Append(indent).AppendLine("        {");
            if (model.ConstantConstraints.Count != 0)
                source.Append(indent).AppendLine("            if (!ValidateConstantArgument(in pair, ConstantConstraints, MobaPlanActionConstantProjection.All, out error)) return false;");
            source.Append(indent).AppendLine("            if (!TryValidateAdditionalArgument(in pair, out error)) return false;");
            source.Append(indent).AppendLine("        }");
        }

        /// <summary>
        /// 单字段约束生成一次，加载期仍在原参数位置检查，作者化分别使用数值和文本投影。
        /// </summary>
        private static void AppendConstantValidation(StringBuilder source, SchemaModel model, string indent)
        {
            const string pair = "global::System.Collections.Generic.KeyValuePair<string, global::AbilityKit.Triggering.Runtime.Plan.ActionArgValue>";
            var indices = Enumerable.Range(0, model.Args.Count).Where(index => HasNumericConstraints(model.Args[index])).ToArray();
            if (model.ConstantConstraints.Count != 0)
            {
                source.AppendLine();
                source.Append(indent).AppendLine("    private static readonly MobaPlanActionConstantConstraint[] ConstantConstraints = new MobaPlanActionConstantConstraint[]");
                source.Append(indent).AppendLine("    {");
                foreach (var rule in model.ConstantConstraints)
                {
                    source.Append(indent).Append("        new MobaPlanActionConstantConstraint((MobaPlanActionPresenceMatch)").Append(rule.Match)
                        .Append(", ").Append(Quote(rule.Diagnostic)).Append(", new string[] { ").Append(BuildAliases(rule.Field.Aliases)).Append(" }");
                    if (!rule.IsText)
                        source.Append(", ").Append(Literal(rule.Min)).Append(", ").Append(Literal(rule.Max)).Append(", ").Append(rule.Integral ? "true" : "false")
                            .Append(", ").Append(rule.AllowNumericReferences ? "true" : "false");
                    source.AppendLine("),");
                }
                source.Append(indent).AppendLine("    };");
            }
            if (model.HasDeclaredTextConstants)
            {
                source.AppendLine();
                source.Append(indent).Append("    internal string ValidateTextLiterals(").Append(pair).AppendLine("[] args) =>");
                source.Append(indent).AppendLine("        ValidateConstantArguments(args, ConstantConstraints, MobaPlanActionConstantProjection.Text, out var error) ? null : error;");
            }
            if (indices.Length == 0 && !model.HasDeclaredNumericConstants) return;
            source.AppendLine();
            source.Append(indent).Append("    internal string ValidateNumericConstants(").Append(pair).AppendLine("[] args)");
            source.Append(indent).AppendLine("    {");
            foreach (var index in indices)
                source.Append(indent).Append("        if (!ValidateDeclaredValue").Append(index).Append("(args, out var error").Append(index).Append(")) return error").Append(index).AppendLine(";");
            if (model.HasDeclaredNumericConstants)
                source.Append(indent).AppendLine("        if (!ValidateConstantArguments(args, ConstantConstraints, MobaPlanActionConstantProjection.Numeric, out var rangeError)) return rangeError;");
            source.Append(indent).AppendLine("        return null;");
            source.Append(indent).AppendLine("    }");
            foreach (var index in indices)
            {
                var arg = model.Args[index];
                var aliases = BuildAliases(arg.Aliases);
                source.AppendLine();
                source.Append(indent).Append("    private bool ValidateDeclaredValue").Append(index).Append("(global::System.ReadOnlySpan<").Append(pair).AppendLine("> args, out string error)");
                source.Append(indent).AppendLine("    {");
                if (!double.IsNaN(arg.Min) || !double.IsNaN(arg.Max))
                    source.Append(indent).Append("        if (!ValidateNumericRange(args, ").Append(Quote(arg.DisplayName))
                        .Append(", ").Append(Literal(arg.Min)).Append(", ").Append(Literal(arg.Max))
                        .Append(", out error, ").Append(aliases).AppendLine(")) return false;");
                if (arg.Kind == 4 && arg.ValidateEnum)
                    source.Append(indent).Append("        if (!ValidateEnumValue<").Append(arg.TypeName).Append(">(args, ")
                        .Append(Quote(arg.DisplayName)).Append(", out error, ").Append(aliases).AppendLine(")) return false;");
                source.Append(indent).AppendLine("        error = null;");
                source.Append(indent).AppendLine("        return true;");
                source.Append(indent).AppendLine("    }");
            }
        }

        private static string BuildReadExpression(ArgModel arg, IReadOnlyList<ArgModel> args)
        {
            if (arg.ReaderMethod != null)
                return (arg.ReaderType == null ? "" : arg.ReaderType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ".") +
                    "@" + arg.ReaderMethod + "(namedArgs" + (arg.ReaderUsesContext ? ", ctx" : "") + string.Concat(arg.ReaderArguments.Select(input => ", parsedArg" + Array.IndexOf(args.ToArray(), input))) + ")";
            var aliases = BuildAliases(arg.Aliases);
            switch (arg.Kind)
            {
                case 0: return $"ReadInt(namedArgs, ctx, {(int)Math.Round(arg.DefaultValue)}, {aliases})";
                case 1:
                    var read = $"ReadFloat(namedArgs, ctx, {LiteralFloat(arg.DefaultValue)}, {aliases})";
                    return arg.Parameter.Type.SpecialType == SpecialType.System_Double ? "(double)" + read : read;
                case 2: return $"ReadBool(namedArgs, ctx, {(arg.DefaultValue >= 0.5 ? "true" : "false")}, {aliases})";
                case 3: return $"ReadBoolNonZero(namedArgs, ctx, {(Math.Abs(arg.DefaultValue) > double.Epsilon ? "true" : "false")}, {aliases})";
                case 4: return $"ReadEnum(namedArgs, ctx, ({arg.TypeName}){(int)Math.Round(arg.DefaultValue)}, {aliases})";
                case 5:
                case 6: return $"ReadBlackboardTarget(namedArgs, {aliases})";
                case 7: return arg.UseTargetParseContext ? "MobaActionTargetSchemaReader.Read(namedArgs, ctx, in parseContext)" : "MobaActionTargetSchemaReader.Read(namedArgs, ctx)";
                case 8: return $"MobaEffectMagnitudeSchemaReader.Read(namedArgs, in ctx, {(arg.FallbackArg == null ? "0f" : "parsedArg" + Array.IndexOf(args.ToArray(), arg.FallbackArg))}, MagnitudeActionAliases)";
                case 9: return $"MobaEffectMagnitudeSchemaReader.ReadString(namedArgs, in ctx, {aliases})";
                case 10: return $"ReadNumericReference(namedArgs, {Quote(arg.DisplayName)}, {aliases})";
                case 11: return $"HasExactArgument(namedArgs, {BuildAliases(arg.FallbackArg!.Aliases)})";
                case 12: return $"resolved{Array.IndexOf(args.ToArray(), arg.FallbackArg)}";
                case 14: return $"ReadPositiveInts(namedArgs, ctx, {aliases})";
                default: throw new InvalidOperationException("Unsupported plan action arg kind.");
            }
        }

        private static string BuildAliases(IReadOnlyList<string> aliases)
        {
            return string.Join(", ", aliases.Select(alias => "\"" + Escape(alias) + "\""));
        }

        private static string Literal(double value)
        {
            if (double.IsNaN(value)) return "global::System.Double.NaN";
            if (double.IsPositiveInfinity(value)) return "global::System.Double.PositiveInfinity";
            if (double.IsNegativeInfinity(value)) return "global::System.Double.NegativeInfinity";
            return value.ToString("R", CultureInfo.InvariantCulture) + "d";
        }

        private static string LiteralFloat(double value) => ((float)value).ToString("R", CultureInfo.InvariantCulture) + "f";
        private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

        private sealed class TraceCandidateModel
        {
            public TraceCandidateModel(int kind, string idField, string? requiredIdField, string? nonZeroField, int nonZeroKind)
            {
                Kind = kind;
                IdField = idField;
                RequiredIdField = requiredIdField;
                NonZeroField = nonZeroField;
                NonZeroKind = nonZeroKind;
            }

            public int Kind { get; }
            public string IdField { get; }
            public string? RequiredIdField { get; }
            public string? NonZeroField { get; }
            public int NonZeroKind { get; }
        }

        private sealed class PresenceRuleModel
        {
            public PresenceRuleModel(int kind, string[] firstAliases, string[] secondAliases, string message, int match, bool useLiteralDiagnostic)
            {
                Kind = kind;
                FirstAliases = firstAliases;
                SecondAliases = secondAliases;
                Message = message;
                Match = match;
                UseLiteralDiagnostic = useLiteralDiagnostic;
            }

            public int Kind { get; }
            public string[] FirstAliases { get; }
            public string[] SecondAliases { get; }
            public string Message { get; }
            public int Match { get; }
            public bool UseLiteralDiagnostic { get; }
        }

        private sealed class ConstantConstraintModel
        {
            public ConstantConstraintModel(ArgModel field, double min, double max, bool integral, int match, string diagnostic, bool isText, bool allowNumericReferences)
            {
                Field = field;
                Min = min;
                Max = max;
                Integral = integral;
                Match = match;
                Diagnostic = diagnostic;
                IsText = isText;
                AllowNumericReferences = allowNumericReferences;
            }

            public ArgModel Field { get; }
            public double Min { get; }
            public double Max { get; }
            public bool Integral { get; }
            public int Match { get; }
            public string Diagnostic { get; }
            public bool IsText { get; }
            public bool AllowNumericReferences { get; }
        }

        private sealed class SchemaModel
        {
            public SchemaModel(INamedTypeSymbol argsType, AttributeData attribute, string schemaName, string actionName, IReadOnlyList<ArgModel> args,
                string? authoringDisplayName, string? authoringCategory, IReadOnlyList<ArgModel> authoringArgs, bool additionalValidation)
            {
                ArgsType = argsType;
                Declaration = attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? argsType.Locations.First();
                ArgsTypeName = argsType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                SchemaName = schemaName;
                ActionName = actionName;
                Args = args;
                AuthoringDisplayName = authoringDisplayName;
                AuthoringCategory = authoringCategory;
                AuthoringArgs = authoringArgs;
                AdditionalValidation = additionalValidation;
                HintName = argsType.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat).Replace('.', '_') + ".PlanActionSchema.g.cs";
            }

            public INamedTypeSymbol ArgsType { get; }
            public Location Declaration { get; }
            public string ArgsTypeName { get; }
            public string SchemaName { get; }
            public string ActionName { get; }
            public IReadOnlyList<ArgModel> Args { get; }
            public string? AuthoringDisplayName { get; }
            public string? AuthoringCategory { get; }
            public IReadOnlyList<ArgModel> AuthoringArgs { get; }
            public bool AdditionalValidation { get; }
            public bool RequireEmptyArguments { get; set; }
            public bool PerArgumentValidation { get; set; }
            public bool PresenceAfterAdditionalValidation { get; set; }
            public IReadOnlyList<PresenceRuleModel> PresenceRules { get; set; } = Array.Empty<PresenceRuleModel>();
            public IReadOnlyList<ConstantConstraintModel> ConstantConstraints { get; set; } = Array.Empty<ConstantConstraintModel>();
            public bool HasDeclaredNumericConstants => ConstantConstraints.Any(rule => !rule.IsText);
            public bool HasDeclaredTextConstants => ConstantConstraints.Any(rule => rule.IsText);
            public IReadOnlyList<TraceCandidateModel> TraceCandidates { get; set; } = Array.Empty<TraceCandidateModel>();
            public IReadOnlyList<ArgModel> MagnitudeAlternatives { get; set; } = Array.Empty<ArgModel>();
            public string? MagnitudeConflictError { get; set; }
            public string? MagnitudeMissingError { get; set; }
            public string? FactoryMethod { get; set; }
            public bool FactoryUsesParseContext { get; set; }
            public bool UsesConstructorOverload { get; set; }
            public IReadOnlyList<SchemaModel> Variants { get; set; } = Array.Empty<SchemaModel>();
            public IReadOnlyDictionary<string, bool> AuthoringRequiredOverrides { get; set; } = new Dictionary<string, bool>();
            public string HintName { get; }
        }

        private sealed class ArgModel
        {
            public ArgModel(IParameterSymbol parameter, int kind, double defaultValue, bool required, IReadOnlyList<string> aliases, string displayName, double min, double max, bool validateEnum, bool requirePresenceOnly,
                bool authoringHidden, string? authoringSemanticId, bool? authoringValidateConstant, bool? authoringRequired,
                bool useTargetParseContext, string? magnitudeFallback, bool requireMagnitudeOrFallback, string? authoringRequiredGroup, INamedTypeSymbol? optionEnum, bool authoringNumericEnum)
            {
                Parameter = parameter;
                Kind = kind;
                DefaultValue = defaultValue;
                Required = required;
                Aliases = aliases;
                DisplayName = displayName;
                Min = min;
                Max = max;
                ValidateEnum = validateEnum;
                RequirePresenceOnly = requirePresenceOnly;
                AuthoringHidden = authoringHidden;
                AuthoringSemanticId = authoringSemanticId;
                AuthoringValidateConstant = authoringSemanticId != null && (authoringValidateConstant ?? true);
                HasExplicitSemanticPolicy = authoringValidateConstant.HasValue;
                AuthoringRequired = authoringRequired ?? required;
                UseTargetParseContext = useTargetParseContext;
                MagnitudeFallback = magnitudeFallback;
                RequireMagnitudeOrFallback = requireMagnitudeOrFallback;
                AuthoringRequiredGroup = authoringRequiredGroup;
                OptionEnum = optionEnum;
                AuthoringNumericEnum = authoringNumericEnum;
                HasOtherAuthoringMetadata = authoringHidden || authoringSemanticId != null || authoringValidateConstant.HasValue || authoringRequired.HasValue || authoringRequiredGroup != null || optionEnum != null || authoringNumericEnum;
                TypeName = parameter.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            }

            public IParameterSymbol Parameter { get; }
            public int Kind { get; }
            public double DefaultValue { get; }
            public bool Required { get; }
            public IReadOnlyList<string> Aliases { get; }
            public string DisplayName { get; }
            public double Min { get; }
            public double Max { get; }
            public bool ValidateEnum { get; }
            public bool RequirePresenceOnly { get; }
            public bool AuthoringHidden { get; }
            public string? AuthoringSemanticId { get; }
            public bool AuthoringValidateConstant { get; }
            public bool HasExplicitSemanticPolicy { get; }
            public bool AuthoringRequired { get; }
            private bool HasOtherAuthoringMetadata { get; }
            public bool HasAuthoringMetadata => HasOtherAuthoringMetadata || ConstantPolicy != 0;
            public int ConstantPolicy { get; set; }
            public bool HasDeclaredConstantConstraint { get; set; }
            public bool DeclaredConstraintAllowsNumericReferences { get; set; }
            public bool ConstantOnly => Kind == 16 || ConstantPolicy != 0 || HasDeclaredConstantConstraint && !DeclaredConstraintAllowsNumericReferences;
            public bool UseTargetParseContext { get; }
            public int PayloadFieldReadKind { get; set; }
            public bool PayloadFieldAllowsZero { get; set; }
            public INamedTypeSymbol? PayloadFieldReadOn { get; set; }
            public string? MagnitudeFallback { get; }
            public bool MagnitudeUseZeroFallback { get; set; }
            public bool ValidateMagnitudeTerms { get; set; } = true;
            public string? MagnitudeSnapshotCaptureError { get; set; }
            public string? ReaderMethod { get; set; }
            public bool UsesStandardFixedRead => Kind == 1 && ReaderMethod == null && IsFixed64(Parameter.Type);
            public INamedTypeSymbol? ReaderType { get; set; }
            public bool ReaderUsesContext { get; set; }
            public string[] ReaderInputs { get; set; } = Array.Empty<string>();
            public ArgModel[] ReaderArguments { get; set; } = Array.Empty<ArgModel>();
            public ArgModel[] CustomFields { get; set; } = Array.Empty<ArgModel>();
            public bool RequireMagnitudeOrFallback { get; }
            public string? AuthoringRequiredGroup { get; }
            public INamedTypeSymbol? OptionEnum { get; }
            public bool AuthoringNumericEnum { get; }
            public ArgModel? FallbackArg { get; set; }
            public string TypeName { get; }
        }

        private sealed class Receiver : ISyntaxContextReceiver
        {
            public List<INamedTypeSymbol> Types { get; } = new List<INamedTypeSymbol>();
            public List<INamedTypeSymbol> Enums { get; } = new List<INamedTypeSymbol>();

            public void OnVisitSyntaxNode(GeneratorSyntaxContext context)
            {
                if (context.Node is StructDeclarationSyntax declaration && declaration.AttributeLists.Count > 0 &&
                    context.SemanticModel.GetDeclaredSymbol(declaration) is INamedTypeSymbol type)
                {
                    Types.Add(type);
                }
                else if (context.Node is EnumDeclarationSyntax enumDeclaration && enumDeclaration.Members.Any(member => member.AttributeLists.Count > 0) &&
                    context.SemanticModel.GetDeclaredSymbol(enumDeclaration) is INamedTypeSymbol enumType)
                {
                    Enums.Add(enumType);
                }
            }
        }
    }
}
