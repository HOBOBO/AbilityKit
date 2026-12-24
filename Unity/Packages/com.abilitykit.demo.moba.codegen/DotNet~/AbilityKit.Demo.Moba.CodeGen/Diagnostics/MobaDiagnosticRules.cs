using Microsoft.CodeAnalysis;

namespace AbilityKit.Demo.Moba.CodeGen
{
    public static class MobaDiagnosticRules
    {
        public static readonly DiagnosticDescriptor InvalidRegistrationManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidRegistrationManifestRuleId,
            title: "Invalid MOBA registration",
            messageFormat: "MOBA registration '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateRegistrationManifestKeyRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateRegistrationManifestKeyRuleId,
            title: "Duplicate MOBA registration key",
            messageFormat: "MOBA registration key '{0}' is declared by both '{1}' and '{2}'",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidPlanActionSchemaRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidPlanActionSchemaRuleId,
            title: "Invalid generated plan action schema",
            messageFormat: "Plan action args '{0}' cannot generate a schema: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidPlanActionArgRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidPlanActionArgRuleId,
            title: "Invalid generated plan action argument",
            messageFormat: "Plan action argument '{0}.{1}' is invalid: {2}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EmptyPlanActionManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EmptyPlanActionManifestRuleId,
            title: "Empty generated plan action manifest",
            messageFormat: "The MOBA plan action manifest is empty although its runtime contract is present; reflection fallback is not permitted for a production build",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidWorldServiceRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidWorldServiceRuleId,
            title: "Invalid World service declaration",
            messageFormat: "World service '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor ConflictingWorldServiceLifetimeRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.ConflictingWorldServiceLifetimeRuleId,
            title: "Conflicting World service lifetime",
            messageFormat: "World service implementation '{0}' declares more than one lifetime for overlapping profiles",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateWorldServiceBindingRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateWorldServiceBindingRuleId,
            title: "Duplicate default World service binding",
            messageFormat: "World service contract '{0}' has multiple default implementations for overlapping profiles: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidWorldSystemRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidWorldSystemRuleId,
            title: "Invalid World system declaration",
            messageFormat: "World system '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateWorldSystemOrderRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateWorldSystemOrderRuleId,
            title: "Duplicate World system order",
            messageFormat: "World systems share phase/order '{0}/{1}': {2}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidConfigTableRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidConfigTableRuleId,
            title: "Invalid MOBA config table declaration",
            messageFormat: "MOBA config table declaration is invalid: {0}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateConfigTableRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateConfigTableRuleId,
            title: "Duplicate MOBA config table declaration",
            messageFormat: "MOBA config table {0} '{1}' is declared more than once",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidPlanActionModuleRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidPlanActionModuleRuleId,
            title: "Invalid plan action module",
            messageFormat: "Type '{0}' marked with PlanActionModuleAttribute must derive from MobaPlanActionModuleBase<TArgs, TModule>",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidPlanActionModuleShapeRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidPlanActionModuleShapeRuleId,
            title: "Plan action module must be concrete",
            messageFormat: "Plan action module '{0}' must be concrete, non-generic and accessible to the manifest",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidPlanActionSelfTypeRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidPlanActionSelfTypeRuleId,
            title: "Invalid plan action self type",
            messageFormat: "Plan action module '{0}' must use itself as the second MobaPlanActionModuleBase type argument",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor MissingPlanActionConstructorRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.MissingPlanActionConstructorRuleId,
            title: "Plan action module needs a parameterless constructor",
            messageFormat: "Plan action module '{0}' must have a public parameterless constructor for the manifest's new() constraint",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor MissingPlanActionModuleAttributeRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.MissingPlanActionModuleAttributeRuleId,
            title: "Plan action module is not discoverable",
            messageFormat: "Plan action module '{0}' is missing PlanActionModuleAttribute and will not be included in the generated manifest",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidPlanActionNameRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidPlanActionNameRuleId,
            title: "Invalid plan action name",
            messageFormat: "Plan action name '{0}' declared by '{1}' is empty or duplicated; use a non-empty, unique action name",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidPayloadFieldIdsDeclarationRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidPayloadFieldIdsDeclarationRuleId,
            title: "Invalid payload field ID declaration",
            messageFormat: "Payload field declaration on '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidInputCommandHandlerRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidInputCommandHandlerRuleId,
            title: "Invalid MOBA input command handler",
            messageFormat: "MOBA input command handler '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateBattleRouteRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateBattleRouteRuleId,
            title: "Duplicate MOBA battle route",
            messageFormat: "MOBA battle route '{0}:{1}' is declared by both '{2}' and '{3}'",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor UnsupportedBattleRouteAttributeRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.UnsupportedBattleRouteAttributeRuleId,
            title: "Unsupported derived MOBA battle route attribute",
            messageFormat: "MOBA battle route attribute '{0}' on '{1}' has custom behavior that cannot be represented by the generated manifest",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidBattleRouteIdentityRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidBattleRouteIdentityRuleId,
            title: "Invalid MOBA battle route identity",
            messageFormat: "MOBA battle route on '{0}' must use a non-zero opCode and a route kind other than Unknown",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor MissingInputHandlerFallbackConstructorRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.MissingInputHandlerFallbackConstructorRuleId,
            title: "MOBA input handler has no Activator fallback",
            messageFormat: "MOBA input command handler '{0}' has no public parameterless constructor; Activator fallback is unavailable and the handler must be registered in world DI",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidBattleRouteTypeRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidBattleRouteTypeRuleId,
            title: "Invalid MOBA battle route type",
            messageFormat: "MOBA battle route on '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidEventMappingRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidEventMappingRuleId,
            title: "Invalid MOBA event mapping",
            messageFormat: "MOBA event mapping on '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor PreferBoundTriggerEventRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.PreferBoundTriggerEventRuleId,
            title: "Use a typed MOBA trigger event binding",
            messageFormat: "Reuse the domain's static typed binding (Bound / Key) for fixed MOBA trigger event '{0}' instead of resolving or creating it at the call site",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidBoundTriggerEventPayloadRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidBoundTriggerEventPayloadRuleId,
            title: "Match the MOBA trigger event catalog payload",
            messageFormat: "Fixed MOBA trigger event '{0}' binds payload '{1}' but the event catalog specifies '{2}'",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateBoundTriggerEventRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateBoundTriggerEventRuleId,
            title: "Reuse the existing fixed MOBA trigger event binding",
            messageFormat: "Fixed MOBA trigger event '{0}' already has a typed binding '{1}'; reuse one binding instead of declaring '{2}'",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor RequireGeneratedTriggerEventBindingRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.RequireGeneratedTriggerEventBindingRuleId,
            title: "Generate the fixed MOBA trigger event binding",
            messageFormat: "Fixed MOBA trigger event '{0}' must use a generated binding; {1} and reuse the generated Bound field",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor PreferBoundTriggerEventPublishRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.PreferBoundTriggerEventPublishRuleId,
            title: "Publish through the MOBA trigger event binding",
            messageFormat: "Publish through the bound event's typed or explicit dual-channel entry instead of publishing its key directly",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateEventMappingRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateEventMappingRuleId,
            title: "Duplicate MOBA event mapping",
            messageFormat: "MOBA event mapping '{0}' is declared more than once",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EmptyEventMappingManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EmptyEventMappingManifestRuleId,
            title: "Empty MOBA event mapping manifest",
            messageFormat: "The MOBA event mapping manifest is empty although its runtime contract is present; owner-bound trigger event mappings cannot use reflection fallback in a production build",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidTargetQueryFactoryRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidTargetQueryFactoryRuleId,
            title: "Invalid target query factory",
            messageFormat: "Target query factory '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateTargetQueryFactoryCodeRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateTargetQueryFactoryCodeRuleId,
            title: "Duplicate target query factory code",
            messageFormat: "Target query {0} code '{1}' is declared by both '{2}' and '{3}'",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// 仅在拥有生成清单的程序集检查内置查询类别是否齐备。
        /// </summary>
        public static readonly DiagnosticDescriptor IncompleteTargetQueryFactoryManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.IncompleteTargetQueryFactoryManifestRuleId,
            title: "Incomplete MOBA target query factory manifest",
            messageFormat: "The generated MOBA target query factory manifest is missing factory kinds: {0}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidProjectileEmitterRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidProjectileEmitterRuleId,
            title: "Invalid MOBA projectile emitter",
            messageFormat: "MOBA projectile emitter '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor AmbiguousProjectileEmitterRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.AmbiguousProjectileEmitterRuleId,
            title: "Ambiguous MOBA projectile emitter",
            messageFormat: "MOBA projectile emitter type '{0}' at priority '{1}' is declared by both '{2}' and '{3}'",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor AmbiguousDefaultProjectileEmitterRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.AmbiguousDefaultProjectileEmitterRuleId,
            title: "Ambiguous default MOBA projectile emitter",
            messageFormat: "MOBA projectile emitter types '{0}' and '{1}' are both declared as default",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidBootstrapStageRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidBootstrapStageRuleId,
            title: "Invalid MOBA bootstrap stage",
            messageFormat: "MOBA bootstrap stage '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor DuplicateBootstrapStageNameRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.DuplicateBootstrapStageNameRuleId,
            title: "Duplicate MOBA bootstrap stage name",
            messageFormat: "MOBA bootstrap stage name '{0}' is declared by both '{1}' and '{2}'",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EmptyBootstrapStageManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EmptyBootstrapStageManifestRuleId,
            title: "Empty generated bootstrap stage manifest",
            messageFormat: "The MOBA bootstrap stage manifest is empty although its runtime contract is present; reflection fallback is not permitted for a production build",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidSnapshotEmitterRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.InvalidSnapshotEmitterRuleId,
            title: "Invalid MOBA snapshot emitter",
            messageFormat: "MOBA snapshot emitter '{0}' is invalid: {1}",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EmptySnapshotEmitterManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EmptySnapshotEmitterManifestRuleId,
            title: "Empty generated snapshot emitter manifest",
            messageFormat: "The MOBA snapshot emitter manifest is empty although its runtime contract is present; reflection fallback is not permitted for a production build",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EmptyConfigTableManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EmptyConfigTableManifestRuleId,
            title: "Empty generated config table manifest",
            messageFormat: "The MOBA config table manifest is empty although its runtime contract is present; reflection fallback is not permitted for a production build",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EmptyBattleRouteManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EmptyBattleRouteManifestRuleId,
            title: "Empty generated battle route manifest",
            messageFormat: "The MOBA battle route manifest is empty although its runtime contract is present; reflection fallback is not permitted for a production build",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EmptyInputHandlerManifestRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EmptyInputHandlerManifestRuleId,
            title: "Empty generated input handler manifest",
            messageFormat: "The MOBA input handler manifest is empty although its runtime contract is present; reflection fallback is not permitted for a production build",
            category: "AbilityKit.Moba",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EntitasComponentBlobFieldRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EntitasComponentBlobFieldRuleId,
            title: "Entitas component field is a non-whitelisted reference type",
            messageFormat: "Entitas component '{0}' field '{1}' of type '{2}' is not a plain-value type; restructure to plain fields or declare [EntitasBlob] on the component/field/type and verify rollback coverage separately",
            category: "AbilityKit.Moba.Architecture",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        /// <summary>
        /// 提示无法由生成的组件写入代码赋值的字段。
        /// </summary>
        public static readonly DiagnosticDescriptor EntitasComponentStorageRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EntitasComponentStorageRuleId,
            title: "Generated Entitas component field must be writable",
            messageFormat: "Entitas component '{0}' field '{1}' must be a writable instance field for generated assignments; remove static, const or readonly, or move shared data outside the component",
            category: "AbilityKit.Moba.Architecture",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor EntitasComponentNonPublicFieldRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.EntitasComponentNonPublicFieldRuleId,
            title: "Entitas component field is not public",
            messageFormat: "Entitas component '{0}' field '{1}' is not public; component code generation requires public fields",
            category: "AbilityKit.Moba.Architecture",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor PortableSourceEngineDependencyRule = new DiagnosticDescriptor(
            id: MobaDiagnosticIds.PortableSourceEngineDependencyRuleId,
            title: "Engine dependency in portable MOBA source",
            messageFormat: "Portable MOBA source cannot reference engine namespace '{0}'",
            category: "AbilityKit.Moba.Architecture",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);
    }
}
