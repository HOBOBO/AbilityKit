namespace AbilityKit.Demo.Moba.CodeGen
{
    public static class MobaDiagnosticIds
    {
        public const string InvalidPlanActionModuleRuleId = "AK2001";
        public const string InvalidPlanActionModuleShapeRuleId = "AK2002";
        public const string InvalidPlanActionSelfTypeRuleId = "AK2003";
        public const string MissingPlanActionConstructorRuleId = "AK2004";
        public const string MissingPlanActionModuleAttributeRuleId = "AK2005";
        public const string InvalidPlanActionNameRuleId = "AK2006";
        public const string InvalidPayloadFieldIdsDeclarationRuleId = "AKSG2001";
        public const string InvalidInputCommandHandlerRuleId = "AKSG9001";
        public const string DuplicateBattleRouteRuleId = "AKSG9002";
        public const string UnsupportedBattleRouteAttributeRuleId = "AKSG9003";
        public const string InvalidBattleRouteIdentityRuleId = "AKSG9004";
        public const string MissingInputHandlerFallbackConstructorRuleId = "AKSG9005";
        public const string InvalidBattleRouteTypeRuleId = "AKSG9006";
        public const string InvalidEventMappingRuleId = "AKSG3001";
        public const string DuplicateEventMappingRuleId = "AKSG3002";
        public const string EmptyEventMappingManifestRuleId = "AKSG3003";
        public const string PreferBoundTriggerEventRuleId = "AKSG3004";
        public const string InvalidBoundTriggerEventPayloadRuleId = "AKSG3005";
        public const string DuplicateBoundTriggerEventRuleId = "AKSG3006";
        public const string PreferBoundTriggerEventPublishRuleId = "AKSG3007";
        public const string RequireGeneratedTriggerEventBindingRuleId = "AKSG3008";
        public const string InvalidTargetQueryFactoryRuleId = "AKSG4001";
        public const string DuplicateTargetQueryFactoryCodeRuleId = "AKSG4002";
        public const string IncompleteTargetQueryFactoryManifestRuleId = "AKSG4003";
        public const string InvalidProjectileEmitterRuleId = "AKSG5001";
        public const string AmbiguousProjectileEmitterRuleId = "AKSG5002";
        public const string AmbiguousDefaultProjectileEmitterRuleId = "AKSG5003";
        public const string InvalidBootstrapStageRuleId = "AKSG6001";
        public const string DuplicateBootstrapStageNameRuleId = "AKSG6002";
        public const string EmptyBootstrapStageManifestRuleId = "AKSG6003";
        public const string InvalidSnapshotEmitterRuleId = "AKSG8001";
        public const string EmptySnapshotEmitterManifestRuleId = "AKSG8002";
        public const string InvalidConfigTableRuleId = "AKSG1001";
        public const string EmptyConfigTableManifestRuleId = "AKSG1003";
        public const string EmptyBattleRouteManifestRuleId = "AKSG9007";
        public const string EmptyInputHandlerManifestRuleId = "AKSG9008";
        public const string DuplicateConfigTableRuleId = "AKSG1002";
        public const string InvalidWorldServiceRuleId = "AKSG7001";
        public const string ConflictingWorldServiceLifetimeRuleId = "AKSG7002";
        public const string DuplicateWorldServiceBindingRuleId = "AKSG7003";
        public const string InvalidWorldSystemRuleId = "AKSG7004";
        public const string DuplicateWorldSystemOrderRuleId = "AKSG7005";
        public const string InvalidPlanActionSchemaRuleId = "AKSG2101";
        public const string InvalidPlanActionArgRuleId = "AKSG2102";
        public const string EmptyPlanActionManifestRuleId = "AKSG2103";
        public const string InvalidRegistrationManifestRuleId = "AKSG7101";
        public const string DuplicateRegistrationManifestKeyRuleId = "AKSG7102";
        public const string PortableSourceEngineDependencyRuleId = "AKSG9101";
        public const string EntitasComponentBlobFieldRuleId = "AKSG9201";
        public const string EntitasComponentNonPublicFieldRuleId = "AKSG9202";
        /// <summary>
        /// MOBA 生成组件需要可写实例字段。
        /// </summary>
        public const string EntitasComponentStorageRuleId = "AKSG9203";
    }
}
