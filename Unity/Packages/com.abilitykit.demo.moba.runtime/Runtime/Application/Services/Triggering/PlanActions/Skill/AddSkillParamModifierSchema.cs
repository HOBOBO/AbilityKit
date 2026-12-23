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
    }
}
