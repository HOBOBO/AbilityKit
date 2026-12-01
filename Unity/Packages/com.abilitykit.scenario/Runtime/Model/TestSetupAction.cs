#nullable enable

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 描述交给载体处理的准备动作。
    /// </summary>
    public sealed class TestSetupAction
    {
        /// <summary>
        /// 动作标识。
        /// </summary>
        public string Action { get; init; } = string.Empty;

        /// <summary>
        /// 可选的角色别名。
        /// </summary>
        public string? ActorAlias { get; init; }

        /// <summary>
        /// 可选的属性名。
        /// </summary>
        public string? Property { get; init; }

        /// <summary>
        /// 可选的技能槽号，由载体解释。
        /// </summary>
        public int Slot { get; init; }

        /// <summary>
        /// 可选的初始等级，由载体解释。
        /// </summary>
        public int Level { get; init; }

        /// <summary>
        /// 交给载体解释的数值。
        /// </summary>
        public double Value { get; init; }
    }
}
