using AbilityKit.BattleScenario;
using AbilityKit.Scenario;

namespace AbilityKit.Demo.Moba.EnvironmentModel
{
    /// <summary>
    /// 在无头 MOBA 场景开跑前设置角色属性，不替代时间线中的真实伤害。
    /// </summary>
    public sealed class SetMobaActorAttributeBlock : BattleAtomicBlock
    {
        /// <summary>
        /// 要设置属性的角色别名。
        /// </summary>
        public string ActorAlias { get; set; } = string.Empty;

        /// <summary>
        /// 无头执行器支持的属性键。
        /// </summary>
        public string Property { get; set; } = string.Empty;

        /// <summary>
        /// 布置阶段要写入的数值。
        /// </summary>
        public float Value { get; set; }

        /// <inheritdoc/>
        public override BattleBlockSection Section => BattleBlockSection.Setup;

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.AddSetupAction(new TestSetupAction
        {
            Action = "set_attr",
            ActorAlias = ActorAlias,
            Property = Property,
            Value = Value,
        });
    }

    /// <summary>
    /// 为已布置角色设置主动技能的初始等级，不执行战斗中的升级操作。
    /// </summary>
    public sealed class SetMobaInitialSkillLevelBlock : BattleAtomicBlock
    {
        /// <summary>
        /// 要设置技能等级的角色别名。
        /// </summary>
        public string ActorAlias { get; set; } = string.Empty;

        /// <summary>
        /// 真实技能输入槽号，从 1 开始，不是负载数组下标。
        /// </summary>
        public int Slot { get; set; } = 1;

        /// <summary>
        /// 正式技能等级表中的等级；没有等级表的技能只允许一级。
        /// </summary>
        public int Level { get; set; } = 1;

        /// <inheritdoc/>
        public override BattleBlockSection Section => BattleBlockSection.Setup;

        /// <inheritdoc/>
        public override void Compile(BattleScenarioBuilder builder) => builder.AddSetupAction(new TestSetupAction
        {
            Action = "set_skill_level",
            ActorAlias = ActorAlias,
            Slot = Slot,
            Level = Level,
        });
    }
}
