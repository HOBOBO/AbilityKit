using AbilityKit.Modifiers;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 添加技能参数修饰动作的强类型参数。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.AddSkillParamModifier,
        AuthoringDisplayName = "添加技能参数修饰", AuthoringCategory = "Action/Skill", FactoryMethod = "CreateArgs")]
    public readonly struct AddSkillParamModifierArgs
    {
        public AddSkillParamModifierArgs(
            int parameterId,
            ModifierOp operation,
            float value,
            int sourceId,
            int priority,
            in MobaActionTargetRequest targetRequest)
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
