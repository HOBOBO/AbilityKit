namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 框架内置的运动来源分组编号，用于仲裁规则及碰撞策略选择。
    /// 编号不是优先级，碰撞优先顺序由管线单独定义。
    /// </summary>
    public static class MotionGroups
    {
        /// <summary>
        /// 常规操控的基础移动组。
        /// </summary>
        public const int Locomotion = 1;
        /// <summary>
        /// 主动技能位移组。
        /// </summary>
        public const int Ability = 2;
        /// <summary>
        /// 控制效果驱动的位移组。
        /// </summary>
        public const int Control = 3;
        /// <summary>
        /// 路径跟随位移组。
        /// </summary>
        public const int Path = 4;
        /// <summary>
        /// 被动位移组，默认抑制规则不把它作为被压制组。
        /// </summary>
        public const int PassiveDisplacement = 5;
    }
}
