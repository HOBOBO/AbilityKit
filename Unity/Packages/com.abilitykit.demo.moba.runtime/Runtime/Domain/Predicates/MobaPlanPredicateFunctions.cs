using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using static AbilityKit.Demo.Moba.Services.Triggering.PlanActions.MobaTriggerAuthoringSemanticIds;

namespace AbilityKit.Demo.Moba.Predicates
{
    public static class MobaPlanPredicateFunctions
    {
        public static readonly FunctionId HasQueryTargetFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.HasQueryTarget));
        public static readonly FunctionId HasBuffFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.HasBuff));
        public static readonly FunctionId HasBuffOwnerFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.HasBuffOwner));
        public static readonly FunctionId OwnerMatchesPayloadSourceFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.OwnerMatchesPayloadSource));
        public static readonly FunctionId OwnerMatchesPayloadTargetFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.OwnerMatchesPayloadTarget));
        public static readonly FunctionId OwnerSameTeamAsPayloadSourceFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.OwnerSameTeamAsPayloadSource));
        public static readonly FunctionId OwnerEnemyToPayloadTargetFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.OwnerEnemyToPayloadTarget));
        public static readonly FunctionId PayloadActorTypeFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.PayloadActorType));
        public static readonly FunctionId PayloadSourceActorTypeFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.PayloadSourceActorType));
        public static readonly FunctionId TargetIsFlyingProjectileFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.TargetIsFlyingProjectile));
        public static readonly FunctionId SourceTargetTagRulesFunctionId = new FunctionId(StableStringId.Get(CombatPredicateContracts.Function.SourceTargetTagRules));

        private static readonly (string Code, string Message) InvalidRuleGroupId =
            ("TRG2025", "标签规则组 ID 必须是已配置的正整数常量。");

        /// <summary>
        /// 全部计划谓词的函数键及执行委托声明；可直接作者化的函数同时声明显示名和固定槽位。
        /// 需要参数转换或特殊计划节点时，编辑器显式选择函数，不推断业务语义。
        /// </summary>
        internal static IReadOnlyList<PredicateFunction> Predicates { get; } = Array.AsReadOnly(new PredicateFunction[]
        {
            new(CombatPredicateContracts.Function.HasQueryTarget, HasQueryTarget, "查询存在目标", "Condition/Combat",
                new ConstantIdSlot(CombatPredicateContracts.Argument.QueryTemplateId, SearchQuerySemanticId,
                    ("TRG2026", "目标存在查询需要有效的正整数查询模板常量。"))),
            new(CombatPredicateContracts.Function.HasBuff, HasBuff),
            new(CombatPredicateContracts.Function.HasBuffOwner, HasBuffOwner),
            new(CombatPredicateContracts.Function.OwnerMatchesPayloadSource, OwnerMatchesPayloadSource, "所有者匹配事件来源"),
            new(CombatPredicateContracts.Function.OwnerMatchesPayloadTarget, OwnerMatchesPayloadTarget, "所有者匹配事件目标"),
            new(CombatPredicateContracts.Function.OwnerSameTeamAsPayloadSource, OwnerSameTeamAsPayloadSource, "所有者与事件来源同队"),
            new(CombatPredicateContracts.Function.OwnerEnemyToPayloadTarget, OwnerEnemyToPayloadTarget, "所有者与事件目标敌对"),
            new(CombatPredicateContracts.Function.TargetIsFlyingProjectile, TargetIsFlyingProjectile, "目标是飞行投射物"),
            new(CombatPredicateContracts.Function.PayloadActorType, (payload, args, ctx) => PayloadActorType(payload, args, ctx, false)),
            new(CombatPredicateContracts.Function.PayloadSourceActorType, (payload, args, ctx) => PayloadActorType(payload, args, ctx, true)),
            new(CombatPredicateContracts.Function.SourceTargetTagRules, SourceTargetTagRules, "来源与目标标签规则", "Condition/Combat",
                new ConstantIdSlot(CombatPredicateContracts.Argument.SourceRuleGroupId, TagRuleGroupSemanticId, InvalidRuleGroupId, required: false),
                new ConstantIdSlot(CombatPredicateContracts.Argument.TargetRuleGroupId, TagRuleGroupSemanticId, InvalidRuleGroupId, required: false),
                requireAny: ("TRG2024", "来源与目标至少需要一个标签规则组。")),
        });

        /// <summary>
        /// 从同一函数目录投影可直接作者化的固定函数条件，不单独维护第二份清单。
        /// </summary>
        internal static IEnumerable<PredicateFunction> DirectAuthoringPredicates
        {
            get
            {
                foreach (var predicate in Predicates)
                    if (predicate.NodeType != null)
                        yield return predicate;
            }
        }

        /// <summary>
        /// 正整数配置引用占用一个固定槽位；元数据供编辑器投影，不参与运行时校验或执行。
        /// </summary>
        internal sealed class ConstantIdSlot
        {
            internal readonly string Name;
            internal readonly string SemanticId;
            internal readonly bool Required;
            internal readonly (string Code, string Message) Diagnostic;

            internal ConstantIdSlot(string name, string semanticId, (string Code, string Message) diagnostic, bool required = true)
            {
                Name = name;
                SemanticId = semanticId;
                Diagnostic = diagnostic;
                Required = required;
            }
        }

        /// <summary>
        /// 函数键决定稳定 ID；显式声明显示名的函数使用键后缀作为直接作者化节点类型。
        /// 槽位与组约束只用于直接作者化，不改变已有计划参数契约。
        /// </summary>
        internal readonly struct PredicateFunction
        {
            internal readonly string FunctionKey;
            internal readonly string NodeType;
            internal readonly string DisplayName;
            internal readonly string Category;
            internal readonly ConstantIdSlot Left;
            internal readonly ConstantIdSlot Right;
            internal readonly (string Code, string Message)? RequireAny;
            internal readonly FunctionId Id;
            internal readonly Predicate2<object, IWorldResolver> Evaluate;

            internal PredicateFunction(string functionKey, Predicate2<object, IWorldResolver> evaluate, string displayName = null,
                string category = "Condition/Context", ConstantIdSlot left = null, ConstantIdSlot right = null,
                (string Code, string Message)? requireAny = null)
            {
                var prefix = CombatPredicateContracts.Function.Prefix;
                if (string.IsNullOrEmpty(functionKey) || !functionKey.StartsWith(prefix, StringComparison.Ordinal) || functionKey.Length == prefix.Length)
                    throw new ArgumentException("A predicate requires a non-empty 'predicate:' function key.", nameof(functionKey));
                if (left == null && (right != null || requireAny.HasValue))
                    throw new ArgumentException("A direct condition needs a left slot before a right slot or group constraint.", nameof(left));
                if (left != null && string.IsNullOrEmpty(displayName))
                    throw new ArgumentException("A direct condition with slots requires an authoring display name.", nameof(displayName));

                FunctionKey = functionKey;
                NodeType = displayName == null ? null : functionKey.Substring(prefix.Length);
                DisplayName = displayName;
                Category = displayName == null ? null : category;
                Left = left;
                Right = right;
                RequireAny = requireAny;
                Id = new FunctionId(StableStringId.Get(functionKey));
                Evaluate = evaluate ?? throw new ArgumentNullException(nameof(evaluate));
            }
        }

        public static void Register(FunctionRegistry functions)
        {
            if (functions == null) return;

            foreach (var predicate in Predicates)
                functions.Register(predicate.Id, predicate.Evaluate, isDeterministic: true);
        }

        private static bool HasQueryTarget(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            var queryId = ReadInt(args, CombatPredicateContracts.Argument.FirstPosition);
            if (queryId <= 0 || ctx.Context == null ||
                !MobaPlanActionExecutionContextResolver.TryResolveExecutionScope(ctx, out _) ||
                !MobaPlanActionInputResolver.TryResolve(triggerArgs, ctx, out var input))
                return false;

            if (!ctx.Context.TryResolve<MobaConfigDatabase>(out var config) ||
                !config.TryGetSearchQueryTemplate(queryId, out _))
                throw new InvalidOperationException($"Missing target query template for has_query_target. queryId={queryId}");

            var request = new MobaActionTargetRequest(MobaActionTargetSourceCode.SearchQueryTemplate,
                queryTemplateId: queryId);
            var effectInput = new MobaEffectActionInput(in input);
            var targets = PooledMobaPlanActionLists.GetIntList();
            try
            {
                return MobaActionTargetResolver.TryResolveTargetCollection(in request, in input,
                    in effectInput, ctx, CombatPredicateContracts.Type.HasQueryTarget, targets)
                    && targets.Count > 0;
            }
            finally
            {
                PooledMobaPlanActionLists.Release(targets);
            }
        }

        private static bool SourceTargetTagRules(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            var sourceRuleGroupId = ReadInt(args, CombatPredicateContracts.Argument.FirstPosition);
            var targetRuleGroupId = ReadInt(args, CombatPredicateContracts.Argument.SecondPosition);
            if (sourceRuleGroupId <= 0 && targetRuleGroupId <= 0 || ctx.Context == null ||
                !ctx.Context.TryResolve<IMobaTagRuleQueryService>(out var rules) || rules == null)
                return false;

            if (sourceRuleGroupId > 0 &&
                (!CombatPredicateRuntime.TryResolveSourceActorId(triggerArgs, ctx.Context, out var sourceActorId) ||
                 !rules.TryMatchesRule(sourceActorId, sourceRuleGroupId, out var sourceMatches) || !sourceMatches))
                return false;
            if (targetRuleGroupId > 0 &&
                (!CombatPredicateRuntime.TryResolveTargetActorId(triggerArgs, ctx.Context, out var targetActorId) ||
                 !rules.TryMatchesRule(targetActorId, targetRuleGroupId, out var targetMatches) || !targetMatches))
                return false;
            return true;
        }

        private static bool TargetIsFlyingProjectile(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            if (ctx.Context == null
                || !CombatPredicateRuntime.TryResolveTargetActorId(triggerArgs, ctx.Context, out var actorId))
            {
                return false;
            }

            var actors = default(MobaActorLookupService);
            return CombatPredicateRuntime.TryGetActor(ctx.Context, ref actors, actorId, out var actor)
                && actor != null
                && actor.isFlyingProjectileTag;
        }

        private static bool HasBuff(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            return HasBuffCore(triggerArgs, args, ctx, checkOwner: false);
        }

        private static bool HasBuffOwner(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            return HasBuffCore(triggerArgs, args, ctx, checkOwner: true);
        }

        private static bool HasBuffCore(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx, bool checkOwner)
        {
            var buffId = ReadInt(args, CombatPredicateContracts.Argument.FirstPosition);
            if (buffId <= 0 || ctx.Context == null)
            {
                return false;
            }

            var checkStack = ReadInt(args, CombatPredicateContracts.Argument.SecondPosition) != 0;
            var actors = default(MobaActorLookupService);

            int actorId;
            if (checkOwner)
            {
                if (!CombatPredicateRuntime.TryResolveSourceActorId(triggerArgs, ctx.Context, out actorId))
                {
                    return false;
                }
            }
            else
            {
                if (!CombatPredicateRuntime.TryResolveTargetActorId(triggerArgs, ctx.Context, out actorId))
                {
                    return false;
                }
            }

            if (!CombatPredicateRuntime.TryGetActor(ctx.Context, ref actors, actorId, out var actor)
                || actor == null
                || !actor.hasBuffs
                || actor.buffs.Active == null)
            {
                return false;
            }

            var active = actor.buffs.Active;
            for (int i = 0; i < active.Count; i++)
            {
                var runtime = active[i];
                if (runtime == null || runtime.BuffId != buffId) continue;
                return !checkStack || runtime.StackCount > 0;
            }
            return false;
        }

        private static bool OwnerMatchesPayloadSource(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            return OwnerMatchesPayloadParticipant(triggerArgs, ctx, sourceParticipant: true);
        }

        private static bool OwnerMatchesPayloadTarget(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            return OwnerMatchesPayloadParticipant(triggerArgs, ctx, sourceParticipant: false);
        }

        private static bool OwnerMatchesPayloadParticipant(object triggerArgs, ExecCtx<IWorldResolver> ctx, bool sourceParticipant)
        {
            if (ctx.Context == null
                || !ctx.Context.TryResolve<MobaOwnerBoundTriggerGateService>(out var gates)
                || gates == null
                || !gates.TryGetCurrentEvaluationSource(out var source))
            {
                return false;
            }

            var ownerActorId = source.SourceActorId;
            if (ownerActorId <= 0) return false;

            var payload = triggerArgs is MobaTriggerConditionContext conditionContext
                ? conditionContext.Payload
                : triggerArgs;
            if (payload is IMobaActorContextProvider actors)
            {
                var resolved = sourceParticipant
                    ? actors.TryGetSourceActorId(out var participantActorId)
                    : actors.TryGetTargetActorId(out participantActorId);
                return resolved && participantActorId == ownerActorId;
            }

            return false;
        }

        private static bool OwnerSameTeamAsPayloadSource(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            return OwnerHasPayloadTeamRelation(triggerArgs, ctx, sourceParticipant: true, sameTeam: true);
        }

        private static bool OwnerEnemyToPayloadTarget(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx)
        {
            return OwnerHasPayloadTeamRelation(triggerArgs, ctx, sourceParticipant: false, sameTeam: false);
        }

        private static bool OwnerHasPayloadTeamRelation(
            object triggerArgs,
            ExecCtx<IWorldResolver> ctx,
            bool sourceParticipant,
            bool sameTeam)
        {
            if (ctx.Context == null
                || !ctx.Context.TryResolve<MobaOwnerBoundTriggerGateService>(out var gates)
                || gates == null
                || !gates.TryGetCurrentEvaluationSource(out var ownerSource)
                || ownerSource.SourceActorId <= 0
                || !ctx.Context.TryResolve<MobaCombatRulesService>(out var combatRules)
                || combatRules == null)
            {
                return false;
            }

            var payload = triggerArgs is MobaTriggerConditionContext conditionContext
                ? conditionContext.Payload
                : triggerArgs;
            if (!(payload is IMobaActorContextProvider actors)) return false;

            int participantActorId;
            var resolved = sourceParticipant
                ? actors.TryGetSourceActorId(out participantActorId)
                : actors.TryGetTargetActorId(out participantActorId);
            if (!resolved || participantActorId <= 0) return false;

            return sameTeam
                ? combatRules.AreSameTeam(ownerSource.SourceActorId, participantActorId)
                : combatRules.AreEnemies(ownerSource.SourceActorId, participantActorId);
        }

        private static int ReadInt(NamedArgsDict args, string key)
        {
            if (args == null || !args.TryGetValue(key, out var value)) return 0;
            return (int)Math.Round(value.Ref.ConstValue);
        }

        private static bool PayloadActorType(object triggerArgs, NamedArgsDict args, ExecCtx<IWorldResolver> ctx, bool source)
        {
            if (triggerArgs is MobaTriggerConditionContext conditionContext) triggerArgs = conditionContext.Payload;
            if (triggerArgs is MobaCombatExecutionContext executionContext) triggerArgs = executionContext.Payload;
            var mainType = ReadInt(args, CombatPredicateContracts.Argument.FirstPosition);
            var subType = ReadInt(args, CombatPredicateContracts.Argument.SecondPosition);
            if (!Enum.IsDefined(typeof(EntityMainType), mainType) || mainType <= 0 ||
                !Enum.IsDefined(typeof(UnitSubType), subType)) return false;
            var resolved = source
                ? CombatPredicateRuntime.TryResolveSourceActorId(triggerArgs, ctx.Context, out var actorId)
                : CombatPredicateRuntime.TryResolveTargetActorId(triggerArgs, ctx.Context, out actorId);
            MobaActorLookupService actors = null;
            return resolved && CombatPredicateRuntime.TryGetActor(ctx.Context, ref actors, actorId, out var actor) &&
                actor.hasEntityMainType && (int)actor.entityMainType.Value == mainType &&
                (subType == 0 || actor.hasUnitSubType && (int)actor.unitSubType.Value == subType);
        }
    }
}
