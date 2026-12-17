namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 描述首次可发射帧、后续间隔和发射轮数；一轮可以生成多枚弹体，参数本身不注册任务。
    /// </summary>
    public readonly struct ProjectileScheduleParams
    {
        /// <summary>
        /// 首次允许发射的帧；调度在到达或超过该帧的正常步进中处理，不追补已错过的帧。
        /// </summary>
        public readonly int StartFrame;

        /// <summary>
        /// 后续发射的帧间隔，从实际执行帧起算；非正值在安排下一轮时按一帧处理。
        /// </summary>
        public readonly int IntervalFrames;

        /// <summary>
        /// 正值表示执行轮数，负值表示不限制轮数；零值仍会执行一轮后结束。
        /// 动态提供器返回空模式时，本次跳过，不扣轮数也不更新下一执行帧。
        /// </summary>
        public readonly int Count;

        /// <summary>
        /// 原样保存起始帧、间隔和轮数；不在构造时校验或修正参数。
        /// </summary>
        public ProjectileScheduleParams(int startFrame, int intervalFrames, int count)
        {
            StartFrame = startFrame;
            IntervalFrames = intervalFrames;
            Count = count;
        }

        /// <summary>
        /// 创建从指定帧起可执行一次的发射参数。
        /// </summary>
        public static ProjectileScheduleParams Once(int startFrame)
        {
            return new ProjectileScheduleParams(startFrame, intervalFrames: 0, count: 1);
        }

        /// <summary>
        /// 创建使用指定间隔和轮数的发射参数，不强制轮数为正。
        /// </summary>
        public static ProjectileScheduleParams Repeat(int startFrame, int intervalFrames, int count)
        {
            return new ProjectileScheduleParams(startFrame, intervalFrames, count);
        }

        /// <summary>
        /// 使用负一标记不限制执行轮数；可由调用方主动取消任务。
        /// </summary>
        public static ProjectileScheduleParams Infinite(int startFrame, int intervalFrames)
        {
            return new ProjectileScheduleParams(startFrame, intervalFrames, count: -1);
        }
    }
}
