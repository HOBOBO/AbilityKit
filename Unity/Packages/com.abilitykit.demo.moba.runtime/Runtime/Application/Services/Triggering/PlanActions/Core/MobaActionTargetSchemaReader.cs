using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    internal sealed class MobaActionTargetSchemaReader : MobaPlanActionSchemaBase<MobaActionTargetRequest>
    {
        internal static readonly MobaPlanActionCompositeField QueryTemplate = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Int, MobaTriggerAuthoringSemanticIds.SearchQuerySemanticId,
            new[] { "query_template_id", "querytemplateid", "target_query_id", "targetqueryid", "target_query_template_id", "targetquerytemplateid" });
        internal static readonly MobaPlanActionCompositeField Actor = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Int, "target_actor_id", "targetactorid");
        internal static readonly MobaPlanActionCompositeField PayloadField = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Int, "target_payload_field_id", "targetpayloadfieldid", "target_actor_payload_field_id", "targetactorpayloadfieldid");
        internal static readonly MobaPlanActionCompositeField Source = new MobaPlanActionCompositeField(
            typeof(MobaActionTargetSourceCode), "target_source", "targetsource", "source_code", "sourcecode", "target_provider", "targetprovider", "target");
        internal static readonly MobaPlanActionCompositeField SourceParam = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Int, "target_source_param", "targetsourceparam", "source_param", "sourceparam", "target_provider_param", "targetproviderparam");
        internal static readonly MobaPlanActionCompositeField Filter = new MobaPlanActionCompositeField(
            typeof(MobaActionTargetFilterCode), "target_filter", "targetfilter", "filter_code", "filtercode", "target_rule", "targetrule");
        internal static readonly MobaPlanActionCompositeField FilterParam = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Int, "target_filter_param", "targetfilterparam", "filter_param", "filterparam", "target_rule_param", "targetruleparam");
        internal static readonly MobaPlanActionCompositeField Radius = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Float, "target_radius", "targetradius", "radius");
        internal static readonly MobaPlanActionCompositeField HalfAngle = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Float, "target_half_angle_deg", "targethalfangledeg", "half_angle_deg", "halfangledeg");
        internal static readonly MobaPlanActionCompositeField Order = new MobaPlanActionCompositeField(
            typeof(MobaActionTargetOrderCode), "target_order", "targetorder", "order_code", "ordercode", "target_scorer", "targetscorer");
        internal static readonly MobaPlanActionCompositeField OrderParam = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Int, "target_order_param", "targetorderparam", "order_param", "orderparam", "random_seed", "randomseed");
        internal static readonly MobaPlanActionCompositeField Select = new MobaPlanActionCompositeField(
            typeof(MobaActionTargetSelectCode), "target_select", "targetselect", "select_code", "selectcode", "target_selector", "targetselector");
        internal static readonly MobaPlanActionCompositeField MaxCount = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Int, "target_max_count", "targetmaxcount", "max_count", "maxcount", "count");
        internal static readonly MobaPlanActionCompositeField Self = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.BoolNonZero, "target_self", "targetself", "self");
        private static readonly MobaPlanActionCompositeField LegacyMode = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.Int, "target_mode", "targetmode");

        internal const string GroupName = "target";
        internal static readonly IReadOnlyList<MobaPlanActionCompositeField> AuthoringFields = System.Array.AsReadOnly(new[]
        {
            QueryTemplate, Actor, PayloadField, Source, SourceParam, Filter, FilterParam, Radius,
            HalfAngle, Order, OrderParam, Select, MaxCount, Self
        });

        internal static string MemberName(MobaPlanActionCompositeField field) =>
            field.Name.StartsWith(GroupName + "_", System.StringComparison.Ordinal) ? field.Name.Substring(GroupName.Length + 1) : field.Name;

        /* 生成的间接载荷引用目录与目标读取器共享同一字段别名。 */
        internal static string[] PayloadFieldAliases => PayloadField.Aliases;

        /// <summary>
        /// 按原区域动作的精确字典键契约检测可选目标组，不把缺省组当成 ContextTarget。
        /// </summary>
        internal static bool HasExplicitRequest(Dictionary<string, ActionArgValue> namedArgs)
        {
            if (namedArgs == null || namedArgs.Count == 0) return false;
            return HasAnyNamedKey(namedArgs,
                "target_query_id", "targetqueryid",
                "query_template_id", "querytemplateid",
                "target_query_template_id", "targetquerytemplateid",
                "target_actor_id", "targetactorid",
                "target_payload_actor_id", "targetpayloadactorid",
                "target_self", "targetself",
                "target_mode", "targetmode",
                "target_source", "targetsource",
                "target_source_code", "targetsourcecode",
                "target_source_param", "targetsourceparam",
                "target_filter", "targetfilter",
                "target_filter_code", "targetfiltercode",
                "target_filter_param", "targetfilterparam",
                "target_radius", "targetradius",
                "target_half_angle_deg", "targethalfangledeg",
                "target_order", "targetorder",
                "target_order_code", "targetordercode",
                "target_order_param", "targetorderparam",
                "target_select", "targetselect",
                "target_select_code", "targetselectcode",
                "target_max_count", "targetmaxcount",
                "max_count", "maxcount");
        }

        internal static MobaActionTargetRequest ReadOptional(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, bool present)
            => present ? Read(namedArgs, ctx) : default;
        public static MobaActionTargetRequest Read(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            return Instance.ParseArgs(namedArgs, ctx);
        }

        public static MobaActionTargetRequest Read(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext)
        {
            return Instance.ParseArgs(namedArgs, ctx, in parseContext);
        }

        private static readonly MobaActionTargetSchemaReader Instance = new MobaActionTargetSchemaReader();

        protected override string ActionName => "target_query";

        public override MobaActionTargetRequest ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
        {
            return ParseArgs(namedArgs, ctx, default);
        }

        public override MobaActionTargetRequest ParseArgs(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx, in TriggerActionParseContext parseContext)
        {
            var queryTemplateId = ReadInt(namedArgs, ctx, 0, QueryTemplate.Aliases);
            var targetActorId = ReadInt(namedArgs, ctx, 0, Actor.Aliases);
            var targetPayloadFieldId = ReadInt(namedArgs, ctx, 0, PayloadFieldAliases);
            var targetPayloadActorId = targetPayloadFieldId > 0
                ? ReadCurrentPayloadInt(ctx, in parseContext, targetPayloadFieldId, 0)
                : 0;
            var sourceCode = ReadEnum(namedArgs, ctx, MobaActionTargetSourceCode.ContextTarget,
                Source.Aliases);
            var sourceParam = ReadInt(namedArgs, ctx, 0,
                SourceParam.Aliases);
            var filterCode = ReadEnum(namedArgs, ctx, MobaActionTargetFilterCode.None,
                Filter.Aliases);
            var filterParam = ReadInt(namedArgs, ctx, 0,
                FilterParam.Aliases);
            var radius = ReadFloat(namedArgs, ctx, 0f, Radius.Aliases);
            var halfAngleDeg = ReadFloat(namedArgs, ctx, 0f,
                HalfAngle.Aliases);
            var orderCode = ReadEnum(namedArgs, ctx, MobaActionTargetOrderCode.DistanceToCaster,
                Order.Aliases);
            var orderParam = ReadInt(namedArgs, ctx, 0,
                OrderParam.Aliases);
            var selectCode = ReadEnum(namedArgs, ctx, MobaActionTargetSelectCode.TopK,
                Select.Aliases);
            var maxCount = ReadInt(namedArgs, ctx, 1, MaxCount.Aliases);

            var legacyMode = ReadInt(namedArgs, ctx, int.MinValue, LegacyMode.Aliases);
            if (legacyMode != int.MinValue)
            {
                sourceCode = ConvertLegacyMode(legacyMode, queryTemplateId, targetActorId);
            }

            var targetSelf = ReadBoolNonZero(namedArgs, ctx, false, Self.Aliases);
            if (targetSelf) sourceCode = MobaActionTargetSourceCode.Self;
            if ((targetActorId > 0 || targetPayloadActorId > 0) && sourceCode == MobaActionTargetSourceCode.ContextTarget)
            {
                sourceCode = MobaActionTargetSourceCode.ExplicitActor;
            }
            if (queryTemplateId > 0 && sourceCode == MobaActionTargetSourceCode.ContextTarget)
            {
                sourceCode = MobaActionTargetSourceCode.SearchQueryTemplate;
            }

            return new MobaActionTargetRequest(
                sourceCode,
                sourceParam,
                filterCode,
                filterParam,
                radius,
                halfAngleDeg,
                orderCode,
                orderParam,
                selectCode,
                maxCount,
                queryTemplateId,
                targetActorId,
                targetPayloadActorId);
        }

        public override bool TryValidateArgs(System.ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            error = null;
            return true;
        }

        private static MobaActionTargetSourceCode ConvertLegacyMode(int legacyMode, int queryTemplateId, int targetActorId)
        {
            switch (legacyMode)
            {
                case 1:
                    return MobaActionTargetSourceCode.Self;
                case 2:
                    return MobaActionTargetSourceCode.ExplicitActor;
                case 3:
                    return MobaActionTargetSourceCode.SearchQueryTemplate;
                default:
                    if (queryTemplateId > 0) return MobaActionTargetSourceCode.SearchQueryTemplate;
                    if (targetActorId > 0) return MobaActionTargetSourceCode.ExplicitActor;
                    return MobaActionTargetSourceCode.ContextTarget;
            }
        }
    }
}
