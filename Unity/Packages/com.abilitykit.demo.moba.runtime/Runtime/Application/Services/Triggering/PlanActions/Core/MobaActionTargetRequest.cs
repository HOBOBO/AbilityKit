using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Search;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public enum MobaActionTargetSourceCode
    {
        [MobaPlanActionOption("上下文目标")]
        ContextTarget = SearchTargetProviderKind.ContextTarget,
        [MobaPlanActionOption("自身")]
        Self = SearchTargetProviderKind.Caster,
        [MobaPlanActionOption("指定实体")]
        ExplicitActor = SearchTargetProviderKind.ExplicitTarget,
        [MobaPlanActionOption("全部实体")]
        AllActors = SearchTargetProviderKind.AllActors,
        [MobaPlanActionOption("同队实体")]
        SameTeam = SearchTargetProviderKind.SameTeam,
        [MobaPlanActionOption("敌方实体")]
        EnemyTeam = SearchTargetProviderKind.EnemyTeam,
        [MobaPlanActionOption("主类型")]
        MainType = SearchTargetProviderKind.MainType,
        [MobaPlanActionOption("单位子类型")]
        UnitSubType = SearchTargetProviderKind.UnitSubType,
        [MobaPlanActionOption("自己的活体召唤物（参数：召唤模板 ID）")]
        OwnedLivingSummons = SearchTargetProviderKind.OwnedLivingSummons,
        [MobaPlanActionOption("查询模板")]
        SearchQueryTemplate = 1000,
    }

    public enum MobaActionTargetFilterCode
    {
        [MobaPlanActionOption("无")]
        None = 0,
        [MobaPlanActionOption("要求有效 ID")]
        RequireValidId = SearchTargetRuleKind.RequireValidId,
        [MobaPlanActionOption("要求位置信息")]
        RequireHasPosition = SearchTargetRuleKind.RequireHasPosition,
        [MobaPlanActionOption("圆形范围")]
        CircleShape = SearchTargetRuleKind.CircleShape,
        [MobaPlanActionOption("扇形范围")]
        SectorShape = SearchTargetRuleKind.SectorShape,
        [MobaPlanActionOption("排除施法者")]
        ExcludeCaster = SearchTargetRuleKind.ExcludeCaster,
        [MobaPlanActionOption("排除上下文目标")]
        ExcludeContextTarget = SearchTargetRuleKind.ExcludeExplicitTarget,
        [MobaPlanActionOption("白名单")]
        Whitelist = SearchTargetRuleKind.Whitelist,
        [MobaPlanActionOption("黑名单")]
        Blacklist = SearchTargetRuleKind.Blacklist,
    }

    public enum MobaActionTargetOrderCode
    {
        [MobaPlanActionOption("无")]
        None = 0,
        [MobaPlanActionOption("固定为零")]
        Zero = SearchTargetScorerKind.Zero,
        [MobaPlanActionOption("随机")]
        Random = SearchTargetScorerKind.SeededHashRandom,
        [MobaPlanActionOption("距施法者距离")]
        DistanceToCaster = SearchTargetScorerKind.DistanceToCaster,
        [MobaPlanActionOption("距上下文目标距离")]
        DistanceToContextTarget = SearchTargetScorerKind.DistanceToExplicitTarget,
    }

    public enum MobaActionTargetSelectCode
    {
        [MobaPlanActionOption("前 K 个")]
        TopK = SearchTargetSelectorKind.TopKByScore,
        [MobaPlanActionOption("流式选择前 K 个")]
        StreamingTopK = SearchTargetSelectorKind.StreamingTopKByScore,
    }

    public readonly struct MobaActionTargetRequest
    {
        public MobaActionTargetRequest(
            MobaActionTargetSourceCode sourceCode,
            int sourceParam = 0,
            MobaActionTargetFilterCode filterCode = MobaActionTargetFilterCode.None,
            int filterParam = 0,
            float radius = 0f,
            float halfAngleDeg = 0f,
            MobaActionTargetOrderCode orderCode = MobaActionTargetOrderCode.DistanceToCaster,
            int orderParam = 0,
            MobaActionTargetSelectCode selectCode = MobaActionTargetSelectCode.TopK,
            int maxCount = 1,
            int queryTemplateId = 0,
            int targetActorId = 0,
            int targetPayloadActorId = 0)
        {
            SourceCode = sourceCode;
            SourceParam = sourceParam;
            FilterCode = filterCode;
            FilterParam = filterParam;
            Radius = radius;
            HalfAngleDeg = halfAngleDeg;
            OrderCode = orderCode;
            OrderParam = orderParam;
            SelectCode = selectCode;
            MaxCount = maxCount;
            QueryTemplateId = queryTemplateId;
            TargetActorId = targetActorId;
            TargetPayloadActorId = targetPayloadActorId;
        }

        public MobaActionTargetSourceCode SourceCode { get; }
        public int SourceParam { get; }
        public MobaActionTargetFilterCode FilterCode { get; }
        public int FilterParam { get; }
        public float Radius { get; }
        public float HalfAngleDeg { get; }
        public MobaActionTargetOrderCode OrderCode { get; }
        public int OrderParam { get; }
        public MobaActionTargetSelectCode SelectCode { get; }
        public int MaxCount { get; }
        public int QueryTemplateId { get; }
        public int TargetActorId { get; }
        public int TargetPayloadActorId { get; }
        public bool UsesTemplate => QueryTemplateId > 0 || SourceCode == MobaActionTargetSourceCode.SearchQueryTemplate;

        public static MobaActionTargetRequest ContextTarget(int queryTemplateId = 0)
        {
            return queryTemplateId > 0
                ? new MobaActionTargetRequest(MobaActionTargetSourceCode.SearchQueryTemplate, queryTemplateId: queryTemplateId)
                : new MobaActionTargetRequest(MobaActionTargetSourceCode.ContextTarget);
        }

        public static MobaActionTargetRequest Self(int queryTemplateId = 0)
        {
            return queryTemplateId > 0
                ? new MobaActionTargetRequest(MobaActionTargetSourceCode.SearchQueryTemplate, queryTemplateId: queryTemplateId)
                : new MobaActionTargetRequest(MobaActionTargetSourceCode.Self);
        }

        public static MobaActionTargetRequest ExplicitActor(int targetActorId, int queryTemplateId = 0)
        {
            return queryTemplateId > 0
                ? new MobaActionTargetRequest(MobaActionTargetSourceCode.SearchQueryTemplate, queryTemplateId: queryTemplateId, targetActorId: targetActorId)
                : new MobaActionTargetRequest(MobaActionTargetSourceCode.ExplicitActor, targetActorId: targetActorId);
        }
    }

    internal static class MobaActionTargetResolver
    {
        public static bool TryResolveDirectPayloadTarget(object payload, out int actorId)
        {
            actorId = 0;
            if (payload is MobaTriggerConditionContext condition
                && condition.TargetActorId > 0)
            {
                actorId = condition.TargetActorId;
                return true;
            }

            if (payload is MobaTriggerConditionContext conditionContext)
            {
                payload = conditionContext.Payload;
            }

            if (payload is IMobaActorContextProvider actorContext
                && actorContext.TryGetTargetActorId(out actorId)
                && actorId > 0)
            {
                return true;
            }

            return payload is MobaCombatExecutionContext executionContext
                && executionContext.Payload is IMobaActorContextProvider originalPayload
                && originalPayload.TryGetTargetActorId(out actorId)
                && actorId > 0;
        }

        public static bool TryResolveTargets(
            in MobaActionTargetRequest request,
            in MobaPlanActionInput coreInput,
            in MobaEffectActionInput effectInput,
            ExecCtx<IWorldResolver> ctx,
            string actionName,
            List<int> results)
        {
            return TryResolveTargetsCore(
                in request,
                in coreInput,
                in effectInput,
                ctx,
                actionName,
                results,
                requireMatch: true);
        }

        public static bool TryResolveTargetCollection(
            in MobaActionTargetRequest request,
            in MobaPlanActionInput coreInput,
            in MobaEffectActionInput effectInput,
            ExecCtx<IWorldResolver> ctx,
            string actionName,
            List<int> results)
        {
            return TryResolveTargetsCore(
                in request,
                in coreInput,
                in effectInput,
                ctx,
                actionName,
                results,
                requireMatch: false);
        }

        private static bool TryResolveTargetsCore(
            in MobaActionTargetRequest request,
            in MobaPlanActionInput coreInput,
            in MobaEffectActionInput effectInput,
            ExecCtx<IWorldResolver> ctx,
            string actionName,
            List<int> results,
            bool requireMatch)
        {
            if (results == null) return false;
            results.Clear();

            if (!ctx.Context.TryResolve<SearchTargetService>(out var search) || search == null)
            {
                MobaPlanActionDiagnostics.Rejected(ctx.Context, actionName, $"cannot resolve SearchTargetService. targetSource={request.SourceCode}");
                return false;
            }

            if (!effectInput.HasCasterActor && RequiresCaster(request.SourceCode))
            {
                MobaPlanActionDiagnostics.Rejected(ctx.Context, actionName, $"target query missing caster. targetSource={request.SourceCode}");
                return false;
            }

            var explicitTargetActorId = ResolveContextTargetActorId(in request, in effectInput);

            // Self is an exact identity for lifecycle effects too (including a
            // dead owner's death-entry Buff), not a combat search candidate.
            // Template/filtered requests keep their explicit search contract.
            if (!request.UsesTemplate && request.SourceCode == MobaActionTargetSourceCode.Self &&
                request.FilterCode == MobaActionTargetFilterCode.None && effectInput.CasterActorId > 0)
            {
                results.Add(effectInput.CasterActorId);
                return true;
            }

            if (RequiresExplicitTarget(request.SourceCode) && explicitTargetActorId <= 0)
            {
                MobaPlanActionDiagnostics.Rejected(
                    ctx.Context,
                    actionName,
                    $"target query missing explicit target. targetSource={request.SourceCode}");
                return false;
            }

            // A plain ContextTarget means the event already selected the exact actor
            // (for example a projectile hit or an area enter). Preserve that identity
            // instead of asking the generic search provider to rediscover it.
            // Template-backed requests still go through the configured query so their
            // filters, ordering, and max-count rules remain authoritative.
            if (!request.UsesTemplate
                && request.SourceCode == MobaActionTargetSourceCode.ContextTarget
                && explicitTargetActorId > 0)
            {
                results.Add(explicitTargetActorId);
                return true;
            }

            var aimPosition = coreInput.AimPosition;
            var aimDirection = coreInput.HasAimDirection ? coreInput.AimDirection : Vec3.Zero;
            if (request.UsesTemplate)
            {
                if (request.QueryTemplateId <= 0)
                {
                    MobaPlanActionDiagnostics.Rejected(ctx.Context, actionName, $"target template query requires queryTemplateId. targetSource={request.SourceCode}");
                    return false;
                }

                var found = search.TrySearchActorIds(request.QueryTemplateId, effectInput.CasterActorId, in aimPosition, in aimDirection, explicitTargetActorId, results);
                Log.Warning($"[MobaActionTargetResolver] template query action={actionName} queryId={request.QueryTemplateId} caster={effectInput.CasterActorId} explicitTarget={explicitTargetActorId} found={found} count={results.Count} targets={FormatTargets(results)} aim=({aimPosition.X:0.###},{aimPosition.Y:0.###},{aimPosition.Z:0.###})");
                return found || !requireMatch;
            }

            var template = BuildInlineTemplate(in request, explicitTargetActorId);
            var inlineFound = search.TrySearchActorIds(template, effectInput.CasterActorId, in aimPosition, in aimDirection, explicitTargetActorId, results);
            Log.Warning($"[MobaActionTargetResolver] inline query action={actionName} source={request.SourceCode} caster={effectInput.CasterActorId} explicitTarget={explicitTargetActorId} found={inlineFound} count={results.Count} targets={FormatTargets(results)} aim=({aimPosition.X:0.###},{aimPosition.Y:0.###},{aimPosition.Z:0.###})");
            return inlineFound || !requireMatch;
        }

        private static string FormatTargets(List<int> targets)
        {
            if (targets == null) return "<null>";
            if (targets.Count == 0) return "<empty>";
            return string.Join(",", targets);
        }

        private static bool RequiresExplicitTarget(MobaActionTargetSourceCode sourceCode)
        {
            return sourceCode == MobaActionTargetSourceCode.ContextTarget
                || sourceCode == MobaActionTargetSourceCode.ExplicitActor;
        }

        private static bool RequiresCaster(MobaActionTargetSourceCode sourceCode)
        {
            switch (sourceCode)
            {
                case MobaActionTargetSourceCode.Self:
                case MobaActionTargetSourceCode.SameTeam:
                case MobaActionTargetSourceCode.EnemyTeam:
                case MobaActionTargetSourceCode.OwnedLivingSummons:
                    return true;
                default:
                    return false;
            }
        }

        private static int ResolveContextTargetActorId(in MobaActionTargetRequest request, in MobaEffectActionInput input)
        {
            if (request.TargetPayloadActorId > 0) return request.TargetPayloadActorId;
            if (request.TargetActorId > 0) return request.TargetActorId;
            if (request.SourceCode == MobaActionTargetSourceCode.Self) return input.CasterActorId;
            return input.TargetActorId;
        }

        private static SearchQueryTemplateMO BuildInlineTemplate(in MobaActionTargetRequest request, int explicitTargetActorId)
        {
            var provider = new SearchTargetProviderConfig(0, (int)request.SourceCode, request.SourceParam);
            var rules = BuildRules(in request);
            var scorers = new[] { BuildScorer(in request) };
            var selector = new SearchTargetSelectorConfig(0, (int)request.SelectCode);
            var explicitTargetPolicy = explicitTargetActorId > 0
                || request.TargetPayloadActorId > 0
                || request.TargetActorId > 0
                || request.SourceCode == MobaActionTargetSourceCode.ExplicitActor
                ? SearchQueryExplicitTargetPolicy.PreferExplicitTarget
                : SearchQueryExplicitTargetPolicy.IgnoreExplicitTarget;

            return new SearchQueryTemplateMO(
                id: 0,
                name: "inline_action_target_query",
                maxCount: request.MaxCount > 0 ? request.MaxCount : 1,
                explicitTargetPolicy: (int)explicitTargetPolicy,
                provider: provider,
                rules: rules,
                scorers: scorers,
                selector: selector);
        }

        private static SearchTargetRuleConfig[] BuildRules(in MobaActionTargetRequest request)
        {
            if (request.FilterCode == MobaActionTargetFilterCode.None) return Array.Empty<SearchTargetRuleConfig>();

            var actorIds = request.FilterParam > 0 ? new[] { request.FilterParam } : null;
            return new[]
            {
                new SearchTargetRuleConfig(
                    id: 0,
                    kind: (int)request.FilterCode,
                    center: (int)SearchTargetPointKind.Caster,
                    forward: (int)SearchTargetPointKind.AimPosition,
                    radius: request.Radius,
                    halfAngleDeg: request.HalfAngleDeg,
                    actorIds: actorIds)
            };
        }

        private static SearchTargetScorerConfig BuildScorer(in MobaActionTargetRequest request)
        {
            var orderCode = request.OrderCode == MobaActionTargetOrderCode.None
                ? MobaActionTargetOrderCode.Zero
                : request.OrderCode;
            return new SearchTargetScorerConfig(0, (int)orderCode, (int)SearchTargetPointKind.Caster, request.OrderParam);
        }
    }
}
