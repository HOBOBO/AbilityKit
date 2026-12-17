namespace AbilityKit.HFSM.Extension
{
    /// <summary>
    /// 提供一次行为推进的两种时间增量及局部缩放参数。
    /// </summary>
    public readonly struct ActionBehaviourContext
    {
        /// <summary>
        /// 宿主提供的常规时间增量，单位为秒。
        /// </summary>
        public readonly float DeltaTime;
        /// <summary>
        /// 宿主提供的不受其全局时间缩放影响的增量，单位为秒。
        /// </summary>
        public readonly float UnscaledDeltaTime;
        /// <summary>
        /// 应用于所选增量的局部时间缩放系数。
        /// </summary>
        public readonly float TimeScale;
        /// <summary>
        /// 应用于所选增量的行为速度倍率。
        /// </summary>
        public readonly float Speed;

        /// <summary>
        /// 保存宿主提供的增量和倍率，不校验数值范围或推进时钟。
        /// </summary>
        public ActionBehaviourContext(float deltaTime, float unscaledDeltaTime, float timeScale, float speed)
        {
            DeltaTime = deltaTime;
            UnscaledDeltaTime = unscaledDeltaTime;
            TimeScale = timeScale;
            Speed = speed;
        }

        /// <summary>
        /// 选取常规或非缩放增量后乘以局部时间缩放与速度；两种增量均应用相同倍率。
        /// </summary>
        public float GetScaledDelta(bool useUnscaled)
        {
            var dt = useUnscaled ? UnscaledDeltaTime : DeltaTime;
            return dt * TimeScale * Speed;
        }
    }
}
