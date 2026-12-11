namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 世界创建时安装的可选目标筛选策略。几何命中或直击通过距离检查后调用；不得访问世界或依赖调用顺序。
    /// </summary>
    public interface IBattleTargetFilter
    {
        /// <summary>
        /// 判断来源是否可命中该候选；世界始终排除自身及已死亡角色。安装后替换默认阵营规则。
        /// </summary>
        bool CanHit(uint sourceId, int sourceTeam, int skillId, in BattleActorState candidate);
    }
}
