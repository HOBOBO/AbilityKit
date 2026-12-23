using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Demo.Moba.Services.Combat.Magnitude;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public enum SpawnSummonPositionMode
    {
        Caster = 0,
        Target = 1,
        AimPos = 2,
        Fixed = 3,
    }

    [MobaPlanActionTraceCandidate(MobaExecutionKind.SummonSpawn, "summon_id")]
    [GenerateMobaPlanActionSchema("spawn_summon", AuthoringDisplayName = "生成召唤物", AuthoringCategory = "Action/Summon", AdditionalValidation = true,
        PresenceAfterAdditionalValidation = true,
        AuthoringDisplayAfter = "summon_id", AuthoringDisplayFields = new[] { "duration_skill_level_parameter", "birth_attributes" })]
    [MobaPlanActionNonEmptyString("duration_skill_level_parameter", "duration_skill_level_parameter requires a non-empty constant name",
        Match = MobaPlanActionPresenceMatch.OrdinalKeys)]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.MutualExclusion, new[] { "duration_ms" },
        new[] { "duration_skill_level_parameter" }, "summon duration must select a fixed value or skill level parameter",
        Match = MobaPlanActionPresenceMatch.OrdinalKeys)]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.Required, new[] { "summon_id" }, "summon_id")]
    public struct SpawnSummonArgs
    {
        public int SummonId;
        public int PositionMode;
        public int RotationMode;
        public float IntervalMs;
        public float DurationMs;
        /// <summary>
        /// 从原 Cast 冻结表读取的持续毫秒参数；与固定 DurationMs 互斥。
        /// </summary>
        public string DurationSkillLevelParameter;
        /// <summary>
        /// 创建前统一求值的出生属性，应用在模板与继承之后。
        /// </summary>
        public MobaSummonBirthAttributeSpec[] BirthAttributes;
        public int TotalCount;
        public int QueryTemplateId;
        public int TargetMode;
        public BlackboardWriteTarget ResultTarget;
        public BlackboardWriteTarget ResultCountTarget;

        /// <summary>
        /// 使用默认参数创建指定模板的召唤请求。
        /// </summary>
        public SpawnSummonArgs(int summonId) : this(summonId, 0, 0, 0, 0, null, null, 0, 0, 0, default, default)
        {
        }

        /// <summary>
        /// 使用已解析的参数创建召唤请求；出生属性的读取和校验仍由 Schema 负责。
        /// </summary>
        public SpawnSummonArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "summon_id", "summonid", "id", AuthoringRequired = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SummonSemanticId)] int summonId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "position_mode", "positionmode", "position")] int positionMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "rotation_mode", "rotationmode", "rotation")] int rotationMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "interval_ms", "intervalms")] float intervalMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "duration_ms", "durationms")] float durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "duration_skill_level_parameter")] string durationParameter,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, SpawnSummonSchema.BirthAttributesName, ReaderMethod = nameof(SpawnSummonSchema.ReadBirthAttributeArgument))]
            MobaSummonBirthAttributeSpec[] birthAttributes,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "total_count", "totalcount", "count")] int totalCount,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "query_template_id", "querytemplateid", "query_id", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SearchQuerySemanticId)] int queryTemplateId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "target_mode", "targetmode", "target")] int targetMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result", "result_id", "summon_result")] BlackboardWriteTarget result,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result_count", "summon_count")] BlackboardWriteTarget resultCount)
        {
            SummonId = summonId;
            PositionMode = positionMode;
            RotationMode = rotationMode;
            IntervalMs = intervalMs;
            DurationMs = durationMs;
            DurationSkillLevelParameter = durationParameter;
            BirthAttributes = birthAttributes;
            TotalCount = totalCount;
            QueryTemplateId = queryTemplateId;
            TargetMode = targetMode;
            ResultTarget = result;
            ResultCountTarget = resultCount;
        }
    }

    /// <summary>
    /// 出生时一次求值的属性覆盖；实例只保存求值结果。
    /// </summary>
    public readonly struct MobaSummonBirthAttributeSpec
    {
        /// <summary>
        /// 要覆盖的正式战斗属性。
        /// </summary>
        public readonly BattleAttributeType Attribute;
        /// <summary>
        /// 使用原 Cast 上下文求值的出生数值公式。
        /// </summary>
        public readonly MobaEffectMagnitudeSpec Magnitude;
        /// <summary>
        /// 声明一次出生属性覆盖，不持有召唤实例或额外可变状态。
        /// </summary>
        public MobaSummonBirthAttributeSpec(BattleAttributeType attribute, in MobaEffectMagnitudeSpec magnitude)
        { Attribute = attribute; Magnitude = magnitude; }
    }
}
