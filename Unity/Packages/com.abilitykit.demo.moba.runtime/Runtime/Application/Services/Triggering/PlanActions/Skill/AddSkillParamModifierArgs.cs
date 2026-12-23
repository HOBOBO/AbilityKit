using AbilityKit.Modifiers;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 添加技能参数修饰动作的强类型参数。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.AddSkillParamModifier,
        AuthoringDisplayName = "添加技能参数修饰", AuthoringCategory = "Action/Skill")]
    public readonly struct AddSkillParamModifierArgs
    {
        public AddSkillParamModifierArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "parameter_id", "parameter", "param_id", RequirePresenceOnly = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.ModifierParameterSemanticId)] int parameterId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ModifierOp.Add, false, "operation", "op", ValidateEnum = false, AuthoringOptionEnum = typeof(SkillParamModifierAuthoringOp))] ModifierOp operation,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, true, "value", "amount", RequirePresenceOnly = true)] float value,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "source_id", "source", RequirePresenceOnly = true)] int sourceId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 10, false, "priority")] int priority,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest)
        {
            ParameterId = parameterId;
            Operation = operation;
            Value = value;
            SourceId = sourceId;
            Priority = priority;
            TargetRequest = targetRequest;
        }

        public int ParameterId { get; }
        public ModifierOp Operation { get; }
        public float Value { get; }
        public int SourceId { get; }
        public int Priority { get; }
        public MobaActionTargetRequest TargetRequest { get; }
    }
}
