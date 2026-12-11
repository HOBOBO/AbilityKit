namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 移动指令的同步受理结果；受理时不修改角色坐标。
    /// </summary>
    public enum BattleMoveResult
    {
        /// <summary>
        /// 已设置目的地；提交当前位置会停止已有移动。
        /// </summary>
        Accepted,

        /// <summary>
        /// 角色不存在或已死亡。
        /// </summary>
        ActorUnavailable,

        /// <summary>
        /// 角色没有配置正移动速度。
        /// </summary>
        MovementUnavailable,

        /// <summary>
        /// 目的地含无穷或非数值坐标。
        /// </summary>
        InvalidDestination
    }
}
