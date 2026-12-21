using AbilityKit.Modifiers;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 技能参数修饰动作提供给作者的操作选项，数值沿用框架操作枚举。
    /// </summary>
    internal enum SkillParamModifierAuthoringOp : byte
    {
        [MobaPlanActionOption("加法")]
        Add = (byte)ModifierOp.Add,
        [MobaPlanActionOption("乘法")]
        Mul = (byte)ModifierOp.Mul,
        [MobaPlanActionOption("覆盖")]
        Override = (byte)ModifierOp.Override,
        [MobaPlanActionOption("百分比加成")]
        PercentAdd = (byte)ModifierOp.PercentAdd,
    }

    /// <summary>
    /// 技能参数修饰动作的生成 Schema 锚点，保留框架参数类型与原解析契约。
    /// </summary>
    public sealed partial class AddSkillParamModifierSchema
    {
        private static AddSkillParamModifierArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "parameter_id", "parameter", "param_id", RequirePresenceOnly = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.ModifierParameterSemanticId)] int parameterId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)ModifierOp.Add, false, "operation", "op", ValidateEnum = false, AuthoringOptionEnum = typeof(SkillParamModifierAuthoringOp))] SkillParamModifierAuthoringOp operation,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, true, "value", "amount", RequirePresenceOnly = true)] float value,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "source_id", "source", RequirePresenceOnly = true)] int sourceId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 10, false, "priority")] int priority,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest)
            => new AddSkillParamModifierArgs(parameterId, (ModifierOp)operation, value, sourceId, priority, in targetRequest);
    }
}
