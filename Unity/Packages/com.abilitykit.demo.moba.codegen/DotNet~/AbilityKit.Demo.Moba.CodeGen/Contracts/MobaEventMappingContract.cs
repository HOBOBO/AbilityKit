using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace AbilityKit.Demo.Moba.CodeGen
{
    internal static class MobaEventMappingContract
    {
        public const string AttributeMetadataName = "AbilityKit.Demo.Moba.Systems.MobaTriggerEventAttribute";
        public const string PrefixMemberMetadataName = "AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMemberAttribute";
        public const string ManifestMetadataName = "AbilityKit.Demo.Moba.Systems.MobaGeneratedEventMappingManifest";

        internal static List<MobaEventMapping> CollectMappings(INamedTypeSymbol owner, INamedTypeSymbol? mappingType,
            INamedTypeSymbol? memberType, Action<Location, string> reportError)
        {
            var mappings = new List<MobaEventMapping>();
            var attributes = owner.GetAttributes();
            var validMappings = true;
            foreach (var attribute in attributes.Where(attribute => mappingType != null && SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, mappingType)))
            {
                if (TryCreateMapping(owner, attribute, out var mapping, out var error)) mappings.Add(mapping);
                else
                {
                    validMappings = false;
                    reportError(owner.Locations.FirstOrDefault(location => location.IsInSource) ?? Location.None, error);
                }
            }

            if (!validMappings) return mappings;
            foreach (var attribute in attributes.Where(attribute => memberType != null && SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, memberType)))
            {
                var location = GetLocation(owner, attribute);
                if (attribute.ConstructorArguments.Length != 2 ||
                    !(attribute.ConstructorArguments[0].Value is string eventName) || string.IsNullOrWhiteSpace(eventName) || eventName.Trim() != eventName ||
                    !(attribute.ConstructorArguments[1].Value is string member) || !IsBindingMember(owner, member))
                {
                    reportError(location, "MobaTriggerPrefixMember requires a full event name and a valid BindingMember on a top-level non-generic static partial class in the manifest source assembly");
                    continue;
                }

                var prefixes = mappings.Where(mapping => mapping.IsPrefix && eventName.StartsWith(mapping.EventId, StringComparison.Ordinal) && eventName.Length > mapping.EventId.Length)
                    .OrderByDescending(mapping => mapping.EventId.Length).ToArray();
                if (prefixes.Length == 0)
                {
                    reportError(location, $"MobaTriggerPrefixMember '{eventName}' requires a prefix mapping on the same owner");
                    continue;
                }
                if (prefixes.Length > 1 && prefixes[0].EventId.Length == prefixes[1].EventId.Length) continue;
                var prefix = prefixes[0];
                if (!prefix.KnownEvents.Add(eventName))
                {
                    reportError(location, $"MobaTriggerPrefixMember contains duplicate event '{eventName}'");
                    continue;
                }
                if (attribute.NamedArguments.Any(argument => argument.Key == "GlobalObjectChannel" && argument.Value.Value is bool enabled && enabled))
                    prefix.GlobalObjectEvents.Add(eventName);
                var publication = 0;
                foreach (var argument in attribute.NamedArguments.Where(argument => argument.Key == "Publication"))
                {
                    if (!TryGetPublication(argument.Value, out publication))
                    {
                        reportError(location, "Publication must be Unknown, TypedOnly or IncludesObject");
                        publication = 0;
                    }
                }
                prefix.Bindings.Add(new MobaEventBinding(prefix, eventName, member, publication, location));
            }
            return mappings;
        }

        private static Location GetLocation(INamedTypeSymbol owner, AttributeData attribute) =>
            attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? owner.Locations.FirstOrDefault() ?? Location.None;

        public static bool TryCreateMapping(
            INamedTypeSymbol ownerType,
            AttributeData attribute,
            out MobaEventMapping mapping,
            out string error)
        {
            mapping = null!;
            error = null!;
            if ((attribute.ConstructorArguments.Length != 2 && attribute.ConstructorArguments.Length != 3) ||
                !(attribute.ConstructorArguments[0].Value is string eventId) ||
                string.IsNullOrWhiteSpace(eventId) ||
                !(attribute.ConstructorArguments[1].Value is INamedTypeSymbol argsType) ||
                (attribute.ConstructorArguments.Length == 3 &&
                 !(attribute.ConstructorArguments[2].Value is bool)))
            {
                error = "event ID/prefix, args type, and mapping kind must be compile-time constants";
                return false;
            }

            var isPrefix = attribute.ConstructorArguments.Length == 3 &&
                           (bool)attribute.ConstructorArguments[2].Value!;

            if (!GeneratedCodeSymbolRules.CanReferenceType(argsType))
            {
                error = $"args type '{argsType.Name}' must be a closed type accessible from generated code";
                return false;
            }

            var knownEvents = new HashSet<string>(StringComparer.Ordinal);
            var globalObjectEvents = new HashSet<string>(StringComparer.Ordinal);
            var globalObjectChannel = false;
            INamedTypeSymbol? globalPayloadType = null;
            string? bindingMember = null;
            var publication = 0;
            foreach (var argument in attribute.NamedArguments)
            {
                if (argument.Key == "BindingMember")
                {
                    if (isPrefix || !(argument.Value.Value is string member) || !IsBindingMember(ownerType, member))
                    {
                        error = "BindingMember requires an exact mapping and a valid field name on a top-level non-generic static partial class in the manifest source assembly";
                        return false;
                    }
                    bindingMember = member;
                    continue;
                }
                if (argument.Key == "Publication")
                {
                    if (isPrefix || !TryGetPublication(argument.Value, out publication))
                    {
                        error = isPrefix
                            ? "Publication requires an exact mapping; use MobaTriggerPrefixMember for fixed prefix events"
                            : "Publication must be Unknown, TypedOnly or IncludesObject";
                        return false;
                    }
                    continue;
                }
                if (argument.Key == "GlobalObjectChannel")
                {
                    if (!(argument.Value.Value is bool enabled) || isPrefix)
                    {
                        error = "GlobalObjectChannel requires an exact mapping";
                        return false;
                    }
                    globalObjectChannel = enabled;
                    continue;
                }
                if (argument.Key == "GlobalPayloadType")
                {
                    if (!(argument.Value.Value is INamedTypeSymbol payloadType) ||
                        !GeneratedCodeSymbolRules.CanReferenceType(payloadType))
                    {
                        error = "GlobalPayloadType must be a closed type accessible from generated code";
                        return false;
                    }
                    globalPayloadType = payloadType;
                    continue;
                }
                var isObjectEventList = argument.Key == "KnownGlobalObjectEvents";
                if (argument.Key != "KnownEvents" && !isObjectEventList) continue;
                var names = argument.Value;
                if (!isPrefix || names.Kind != TypedConstantKind.Array || names.IsNull)
                {
                    error = $"{argument.Key} requires a non-null array on a prefix mapping";
                    return false;
                }

                foreach (var name in names.Values)
                {
                    if (!(name.Value is string eventName) ||
                        !eventName.StartsWith(eventId, StringComparison.Ordinal) ||
                        eventName.Length == eventId.Length ||
                        eventName.Trim().Length != eventName.Length)
                    {
                        error = $"{argument.Key} entries must be full event names with a suffix under '{eventId}'";
                        return false;
                    }

                    if (!knownEvents.Add(eventName))
                    {
                        error = $"{argument.Key} contains duplicate event '{eventName}'";
                        return false;
                    }
                    if (isObjectEventList) globalObjectEvents.Add(eventName);
                }
            }

            if (globalPayloadType != null && !globalObjectChannel)
            {
                error = "GlobalPayloadType requires GlobalObjectChannel on an exact mapping";
                return false;
            }
            if (globalObjectChannel) globalObjectEvents.Add(eventId);

            mapping = new MobaEventMapping(ownerType, eventId, argsType, isPrefix, knownEvents, globalObjectEvents, globalPayloadType, bindingMember, publication,
                GetLocation(ownerType, attribute));
            return true;
        }

        private static bool TryGetPublication(TypedConstant value, out int publication)
        {
            publication = value.Value is int candidate ? candidate : -1;
            return publication >= 0 && publication <= 2;
        }

        private static bool IsBindingMember(INamedTypeSymbol type, string member)
        {
            if (type.TypeKind != TypeKind.Class || !type.IsStatic || type.IsGenericType || type.ContainingType != null ||
                !SyntaxFacts.IsValidIdentifier(member) || member == "Bound" || type.DeclaringSyntaxReferences.Length == 0 ||
                member.StartsWith("@", StringComparison.Ordinal) ||
                type.ContainingAssembly.GetTypeByMetadataName(ManifestMetadataName) == null ||
                type.DeclaringSyntaxReferences.Any(reference => !(reference.GetSyntax() is ClassDeclarationSyntax declaration) ||
                    !declaration.Modifiers.Any(SyntaxKind.PartialKeyword))) return false;

            return true;
        }

        internal static IEnumerable<INamedTypeSymbol> EnumerateSourceTypes(INamespaceSymbol root)
        {
            foreach (var type in root.GetTypeMembers())
                foreach (var candidate in EnumerateTypeAndNested(type)) yield return candidate;
            foreach (var child in root.GetNamespaceMembers())
                foreach (var type in EnumerateSourceTypes(child)) yield return type;
        }

        private static IEnumerable<INamedTypeSymbol> EnumerateTypeAndNested(INamedTypeSymbol type)
        {
            yield return type;
            foreach (var nested in type.GetTypeMembers())
                foreach (var candidate in EnumerateTypeAndNested(nested)) yield return candidate;
        }

        public static string GetDuplicateKey(MobaEventMapping mapping)
        {
            return (mapping.IsPrefix ? "prefix:" : "exact:") + mapping.EventId;
        }

        /// <summary>
        /// 同一固定名称只能声明一次全局通道；重复订阅映射由原有诊断处理。
        /// </summary>
        internal static IEnumerable<IGrouping<string, MobaEventMapping>> FindGlobalObjectConflicts(IEnumerable<MobaEventMapping> mappings) =>
            mappings.SelectMany(mapping => mapping.GlobalObjectEvents.Select(name => (Name: name, Mapping: mapping)))
                .GroupBy(entry => entry.Name, entry => entry.Mapping, StringComparer.Ordinal)
                .Where(group => group.Select(GetDuplicateKey).Distinct(StringComparer.Ordinal).Count() > 1);

        internal static IEnumerable<IGrouping<string, MobaEventBinding>> FindBindingConflicts(IEnumerable<MobaEventMapping> mappings) =>
            mappings.SelectMany(mapping => mapping.Bindings)
                .GroupBy(binding => binding.QualifiedMemberName, StringComparer.Ordinal)
                .Where(group => group.Select(binding => binding.EventName).Distinct(StringComparer.Ordinal).Count() > 1);

        internal static IEnumerable<(MobaEventBinding Binding, MobaEventMapping Shadow)> FindShadowedBindings(IReadOnlyCollection<MobaEventMapping> mappings)
        {
            foreach (var binding in mappings.Where(mapping => mapping.IsPrefix).SelectMany(mapping => mapping.Bindings))
            {
                var shadow = mappings.Where(mapping => !mapping.IsPrefix ? mapping.EventId == binding.EventName :
                        mapping.EventId.Length > binding.Mapping.EventId.Length && binding.EventName.StartsWith(mapping.EventId, StringComparison.Ordinal))
                    .OrderBy(mapping => mapping.IsPrefix).ThenByDescending(mapping => mapping.EventId.Length)
                    .ThenBy(mapping => mapping.QualifiedOwnerTypeName, StringComparer.Ordinal).FirstOrDefault();
                if (shadow != null) yield return (binding, shadow);
            }
        }

        internal static IEnumerable<IGrouping<string, int>> FindPublicationConflicts(IEnumerable<MobaEventMapping> mappings)
        {
            return EnumeratePublicationDeclarations(mappings)
                .GroupBy(entry => entry.EventName, entry => entry.Publication, StringComparer.Ordinal)
                .Where(group => group.Distinct().Count() > 1);
        }

        internal static IEnumerable<MobaPublicationDeclaration> EnumeratePublicationDeclarations(
            IEnumerable<MobaEventMapping> mappings)
        {
            return mappings
                .Where(mapping => !mapping.IsPrefix && mapping.Publication != 0)
                .Select(mapping => new MobaPublicationDeclaration(mapping.EventId, mapping.Publication,
                    mapping.DeclarationLocation, mapping.OwnerType.Name))
                .Concat(mappings.SelectMany(mapping => mapping.Bindings
                    .Where(binding => binding.Publication != 0)
                    .Select(binding => new MobaPublicationDeclaration(binding.EventName, binding.Publication,
                        binding.Location, binding.Mapping.OwnerType.Name))));
        }

        internal static Dictionary<string, MobaEventMapping?> BuildFixedEventIndex(
            IEnumerable<MobaEventMapping> mappings)
        {
            var entries = mappings.ToArray();
            var result = new Dictionary<string, MobaEventMapping?>(StringComparer.Ordinal);
            foreach (var mapping in entries)
            {
                if (mapping.IsPrefix)
                {
                    foreach (var eventName in mapping.KnownEvents) result[eventName] = null;
                }
                else
                {
                    result[mapping.EventId] = null;
                }
            }

            foreach (var eventName in result.Keys.ToArray())
            {
                var exact = entries.Where(mapping => !mapping.IsPrefix && mapping.EventId == eventName).ToArray();
                if (exact.Length != 0)
                {
                    if (exact.Length == 1) result[eventName] = exact[0];
                    continue;
                }

                var prefixes = entries
                    .Where(mapping => mapping.IsPrefix && eventName.StartsWith(mapping.EventId, StringComparison.Ordinal))
                    .OrderByDescending(mapping => mapping.EventId.Length)
                    .ToArray();
                if (prefixes.Length > 0 &&
                    (prefixes.Length == 1 || prefixes[0].EventId.Length > prefixes[1].EventId.Length))
                    result[eventName] = prefixes[0];
            }

            return result;
        }
    }

    internal sealed class MobaEventMapping
    {
        public MobaEventMapping(
            INamedTypeSymbol ownerType,
            string eventId,
            INamedTypeSymbol argsType,
            bool isPrefix,
            HashSet<string> knownEvents,
            HashSet<string> globalObjectEvents,
            INamedTypeSymbol? globalPayloadType,
            string? bindingMember,
            int publication,
            Location declarationLocation)
        {
            OwnerType = ownerType;
            EventId = eventId;
            ArgsType = argsType;
            IsPrefix = isPrefix;
            KnownEvents = knownEvents;
            GlobalObjectEvents = globalObjectEvents;
            GlobalPayloadType = globalPayloadType;
            Publication = publication;
            DeclarationLocation = declarationLocation;
            QualifiedOwnerTypeName = ownerType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            if (bindingMember != null) Bindings.Add(new MobaEventBinding(this, eventId, bindingMember, publication, declarationLocation));
        }

        public INamedTypeSymbol OwnerType { get; }
        public string EventId { get; }
        public INamedTypeSymbol ArgsType { get; }
        public bool IsPrefix { get; }
        public HashSet<string> KnownEvents { get; }
        public HashSet<string> GlobalObjectEvents { get; }
        public INamedTypeSymbol? GlobalPayloadType { get; }
        public int Publication { get; }
        public List<MobaEventBinding> Bindings { get; } = new List<MobaEventBinding>();
        public Location DeclarationLocation { get; }
        public string QualifiedOwnerTypeName { get; }
    }

    internal sealed class MobaEventBinding
    {
        public MobaEventBinding(MobaEventMapping mapping, string eventName, string member, int publication, Location location)
        {
            Mapping = mapping;
            EventName = eventName;
            Member = member;
            Publication = publication;
            Location = location;
        }

        public MobaEventMapping Mapping { get; }
        public string EventName { get; }
        public string Member { get; }
        public int Publication { get; }
        public Location Location { get; }
        public string QualifiedMemberName => Mapping.QualifiedOwnerTypeName + ".Bound." + Member;
    }

    internal sealed class MobaPublicationDeclaration
    {
        public MobaPublicationDeclaration(string eventName, int publication, Location location, string ownerName)
        {
            EventName = eventName;
            Publication = publication;
            Location = location;
            OwnerName = ownerName;
        }

        public string EventName { get; }
        public int Publication { get; }
        public Location Location { get; }
        public string OwnerName { get; }
    }
}
