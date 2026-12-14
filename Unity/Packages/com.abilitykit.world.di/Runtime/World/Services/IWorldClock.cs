namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 记录宿主提供的逻辑时间增量，不决定何时推进世界。
    /// </summary>
    public interface IWorldClock
    {
        /// <summary>
        /// 最近一次记录的逻辑时间增量，单位为秒。
        /// </summary>
        float DeltaTime { get; }
        /// <summary>
        /// 累计逻辑时间，单位为秒；不是墙钟或网络帧号。
        /// </summary>
        float Time { get; }
        /// <summary>
        /// 将指定秒数记录为本次增量并累加到逻辑时间。
        /// </summary>
        void Tick(float deltaTime);
    }
}
