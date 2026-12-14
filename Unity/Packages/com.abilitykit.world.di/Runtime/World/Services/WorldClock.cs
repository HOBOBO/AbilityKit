using System;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 由调用方推动的单精度逻辑时钟；初始时间与增量均为零，不自行计时。
    /// </summary>
    public sealed class WorldClock : IWorldClock
    {
        /// <summary>
        /// 最近一次推进或恢复写入的逻辑增量，单位为秒。
        /// </summary>
        public float DeltaTime { get; private set; }
        /// <summary>
        /// 以秒为单位的累计逻辑时间，可由恢复操作改写。
        /// </summary>
        public float Time { get; private set; }

        /// <summary>
        /// 在同步恢复边界原样写入检查点的逻辑时间及增量，不推进世界，也不从帧号推算时间。
        /// 两个值均以秒为单位，且必须是非负有限值；校验失败时保留原状态。
        /// </summary>
        public void RestoreState(float time, float deltaTime)
        {
            if (float.IsNaN(time) || float.IsInfinity(time) || time < 0f)
                throw new ArgumentOutOfRangeException(nameof(time));
            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime < 0f)
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            Time = time;
            DeltaTime = deltaTime;
        }

        /// <summary>
        /// 原样记录并累加传入的秒数；本方法不校验增量，调用方负责提供合法时间。
        /// </summary>
        public void Tick(float deltaTime)
        {
            DeltaTime = deltaTime;
            Time += deltaTime;
        }
    }
}
