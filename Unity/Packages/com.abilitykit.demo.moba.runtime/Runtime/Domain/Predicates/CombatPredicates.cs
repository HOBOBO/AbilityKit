using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Triggering.Payload;

namespace AbilityKit.Demo.Moba.Predicates
{
    public enum CombatPredicateTargetMode
    {
        [MobaPlanActionOption("目标")]
        Target = 0,
        [MobaPlanActionOption("来源")]
        Source = 1
    }

    public enum HealthPercentCompareType
    {
        [MobaPlanActionOption("小于")]
        LessThan = 0,
        [MobaPlanActionOption("大于")]
        GreaterThan = 1
    }

    public static class CombatPredicateContracts
    {
        public static class Type
        {
            public const string HasQueryTarget = "has_query_target";
            public const string HasBuff = "has_buff";
            public const string HealthPercent = "health_percent";
            public const string PayloadActorType = "payload_actor_type";
            public const string SourceTargetTagRules = "source_target_tag_rules";
        }

        public static class Argument
        {
            public const string BuffId = "buff_id";
            public const string CheckStack = "check_stack";
            public const string TargetMode = "target_mode";
            public const string Threshold = "threshold";
            public const string CompareType = "compare_type";
            public const string QueryTemplateId = "query_template_id";
            public const string SourceRuleGroupId = "source_rule_group_id";
            public const string TargetRuleGroupId = "target_rule_group_id";
            public const string Participant = "participant";
            public const string MainType = "main_type";
            public const string UnitSubType = "unit_sub_type";
            public const string FirstPosition = "0";
            public const string SecondPosition = "1";
        }

        /// <summary>
        /// 计划谓词使用的完整稳定函数键；由编辑器导出和运行时目录共同消费。
        /// 需要整数 ID 时直接使用 StableStringId.Get，不添加 function: 前缀。
        /// </summary>
        public static class Function
        {
            internal const string Prefix = "predicate:";
            public const string HasQueryTarget = Prefix + Type.HasQueryTarget;
            public const string HasBuff = Prefix + Type.HasBuff;
            public const string HasBuffOwner = "predicate:has_buff_owner";
            public const string OwnerMatchesPayloadSource = "predicate:owner_matches_payload_source";
            public const string OwnerMatchesPayloadTarget = "predicate:owner_matches_payload_target";
            public const string OwnerSameTeamAsPayloadSource = "predicate:owner_same_team_as_payload_source";
            public const string OwnerEnemyToPayloadTarget = "predicate:owner_enemy_to_payload_target";
            public const string PayloadActorType = "predicate:payload_target_actor_type";
            public const string PayloadSourceActorType = "predicate:payload_source_actor_type";
            public const string TargetIsFlyingProjectile = "predicate:target_is_flying_projectile";
            public const string SourceTargetTagRules = Prefix + Type.SourceTargetTagRules;
        }
    }

    internal static class CombatPredicateRuntime
    {
        private static readonly int BattleTargetActorIdId = MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.TargetActorId);
        private static readonly int BattleAttackerActorIdId = MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.AttackerActorId);
        private static readonly int SkillTargetActorIdId = SkillRulePayloadFields.FieldId(SkillRulePayloadFields.TargetActorId);

        public static bool TryResolve<T>(IWorldResolver services, out T service) where T : class
        {
            service = null;
            return services != null && services.TryResolve(out service) && service != null;
        }

        public static bool TryResolveSourceActorId(object args, IWorldResolver services, out int actorId)
        {
            actorId = 0;
            if (args == null) return false;

            if (args is IEffectContext effectContext && effectContext.SourceActorId > 0)
            {
                actorId = effectContext.SourceActorId;
                return true;
            }

            if (args is MobaCombatExecutionContext executionContext)
            {
                actorId = executionContext.SourceActorId;
                return actorId > 0 || TryResolveSourceActorId(executionContext.Payload, services, out actorId);
            }

            if (args is MobaTriggerConditionContext conditionContext)
            {
                actorId = conditionContext.SourceActorId;
                if (actorId > 0) return true;
            }

            if (args is IMobaActorContextProvider actorContext && actorContext.TryGetSourceActorId(out actorId) && actorId > 0)
            {
                return true;
            }

            if (args is SkillPipelineContext skillContext)
            {
                actorId = skillContext.CasterActorId;
                if (actorId > 0) return true;
            }

            if (TryResolve(services, out IPayloadAccessorRegistry payloads))
            {
                object payload = args;
                if (payloads.TryGetInt(in payload, BattleAttackerActorIdId, out actorId) && actorId > 0) return true;
            }

            return false;
        }

        public static bool TryGetActor(IWorldResolver services, ref MobaActorLookupService actors, int actorId, out global::ActorEntity actor)
        {
            actor = null;
            if (actorId <= 0) return false;
            if (actors == null) TryResolve(services, out actors);
            return actors != null && actors.TryGetActorEntity(actorId, out actor) && actor != null;
        }

        public static bool TryResolveTargetActorId(object args, IWorldResolver services, out int actorId)
        {
            actorId = 0;
            if (args == null) return false;

            if (args is IEffectContext effectContext && effectContext.TargetActorId > 0)
            {
                actorId = effectContext.TargetActorId;
                return true;
            }

            if (args is MobaCombatExecutionContext executionContext)
            {
                actorId = executionContext.TargetActorId;
                return actorId > 0 || TryResolveTargetActorId(executionContext.Payload, services, out actorId);
            }

            if (args is MobaTriggerConditionContext conditionContext)
            {
                actorId = conditionContext.TargetActorId;
                if (actorId > 0) return true;
            }

            if (args is IMobaActorContextProvider actorContext && actorContext.TryGetTargetActorId(out actorId) && actorId > 0)
            {
                return true;
            }

            if (args is SkillPipelineContext skillContext)
            {
                actorId = skillContext.TargetActorId;
                if (actorId > 0) return true;
            }

            if (TryResolve(services, out IPayloadAccessorRegistry payloads))
            {
                object payload = args;
                if (payloads.TryGetInt(in payload, BattleTargetActorIdId, out actorId) && actorId > 0) return true;
                if (payloads.TryGetInt(in payload, SkillTargetActorIdId, out actorId) && actorId > 0) return true;
            }

            return false;
        }

    }
}
